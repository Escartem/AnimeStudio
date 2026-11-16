using System.Collections.Generic;
using System.Linq;
using Avalonia.Threading;
using AnimeStudio.GUI.ViewModels;
using AnimeStudio.GUI.Core;
using Dock.Model.Controls;
using Dock.Model.Core;
using Dock.Model.Mvvm;

namespace AnimeStudio.GUI.Docking
{
    public sealed class DockFactory : Factory
    {
        private readonly Dictionary<string, ToolViewModel> tools;
        private readonly List<(IToolDock Dock, IDockable Tool)> activeTools = new();
        private IRootDock root;
        private bool emptyWindowCheckQueued;

        public DockFactory(IEnumerable<ToolViewModel> tools)
        {
            this.tools = tools.ToDictionary(x => x.Id);
            HideToolsOnClose = true;
            // without this a floated panel has no window and disappears
            DefaultHostWindowLocator = () => new FloatingWindow();
        }

        public static DockLayoutState DefaultLayout() => new()
        {
            IsSplit = true,
            Vertical = true,
            Children =
            {
                new DockLayoutState
                {
                    IsSplit = true,
                    Proportion = 0.8,
                    Children =
                    {
                        new DockLayoutState { Proportion = 0.55, Tools = { ToolIds.SceneHierarchy, ToolIds.NameHierarchy, ToolIds.AssetList }, ActiveTool = ToolIds.AssetList },
                        new DockLayoutState { Proportion = 0.45, Tools = { ToolIds.Preview, ToolIds.Dump }, ActiveTool = ToolIds.Preview },
                    },
                },
                new DockLayoutState { Proportion = 0.2, Tools = { ToolIds.Log }, ActiveTool = ToolIds.Log },
            },
        };

        public override IRootDock CreateLayout() => Build(DefaultLayout());

        public override void InitLayout(IDockable layout)
        {
            base.InitLayout(layout);
            foreach (var (dock, tool) in activeTools)
                dock.ActiveDockable = tool;
            activeTools.Clear();
        }

        public IRootDock Build(DockLayoutState state)
        {
            activeTools.Clear();
            var main = BuildNode(state) ?? BuildNode(DefaultLayout());
            root = CreateRootDock();
            root.Id = "Root";
            root.VisibleDockables = CreateList<IDockable>(main);
            root.ActiveDockable = main;
            root.DefaultDockable = main;
            return root;
        }

        private IDockable BuildNode(DockLayoutState state)
        {
            if (state == null)
                return null;

            if (state.IsSplit)
            {
                var children = state.Children.Select(BuildNode).Where(x => x != null).ToList();
                if (children.Count == 0)
                    return null;
                if (children.Count == 1)
                    return children[0];

                var split = CreateProportionalDock();
                split.Orientation = state.Vertical ? Orientation.Vertical : Orientation.Horizontal;
                split.Proportion = state.Proportion;
                var items = CreateList<IDockable>();
                for (var i = 0; i < children.Count; i++)
                {
                    if (i > 0)
                        items.Add(CreateProportionalDockSplitter());
                    items.Add(children[i]);
                }
                split.VisibleDockables = items;
                split.ActiveDockable = children[0];
                return split;
            }

            var dockTools = state.Tools.Select(id => tools.GetValueOrDefault(id)).Where(x => x != null).Cast<IDockable>().ToList();
            if (dockTools.Count == 0)
                return null;
            var dock = CreateToolDock();
            dock.Proportion = state.Proportion;
            dock.Alignment = Alignment.Unset;
            dock.GripMode = GripMode.Hidden;
            dock.VisibleDockables = CreateList(dockTools.ToArray());
            dock.ActiveDockable = dockTools.FirstOrDefault(x => x.Id == state.ActiveTool) ?? dockTools[0];
            activeTools.Add((dock, dock.ActiveDockable));
            return dock;
        }

        public DockLayoutState Capture()
        {
            var main = root?.VisibleDockables?.FirstOrDefault(x => x is IDock);
            var state = main != null ? CaptureNode(main) : null;

            // floating and pinned panels come back docked in one group
            var loose = (root?.Windows ?? Enumerable.Empty<IDockWindow>()).SelectMany(w => CollectTools(w.Layout))
                .Concat(PinnedTools(root))
                .Where(id => state == null || !ContainsTool(state, id))
                .Distinct()
                .ToList();
            if (loose.Count > 0)
            {
                var group = new DockLayoutState { Tools = loose, ActiveTool = loose[0] };
                state = state == null ? group : state.IsSplit ? AddChild(state, group) : new DockLayoutState { IsSplit = true, Children = { state, group } };
            }
            return state;
        }

        private static DockLayoutState AddChild(DockLayoutState split, DockLayoutState child)
        {
            split.Children.Add(child);
            return split;
        }

        private static IEnumerable<string> PinnedTools(IRootDock dock)
        {
            if (dock == null)
                return Enumerable.Empty<string>();
            return new[] { dock.LeftPinnedDockables, dock.RightPinnedDockables, dock.TopPinnedDockables, dock.BottomPinnedDockables }
                .Where(x => x != null)
                .SelectMany(x => x)
                .SelectMany(CollectTools);
        }

        private static IEnumerable<string> CollectTools(IDockable dockable)
        {
            switch (dockable)
            {
                case ToolViewModel tool:
                    yield return tool.Id;
                    break;
                case IDock dock when dock.VisibleDockables != null:
                    foreach (var child in dock.VisibleDockables)
                        foreach (var id in CollectTools(child))
                            yield return id;
                    break;
            }
        }

        private static bool ContainsTool(DockLayoutState state, string id)
            => state.Tools.Contains(id) || state.Children.Any(x => ContainsTool(x, id));

        private static DockLayoutState CaptureNode(IDockable dockable)
        {
            if (dockable is not IDock dock || dock.VisibleDockables == null)
                return null;

            var children = dock.VisibleDockables.Where(x => x is not ISplitter).ToList();
            var tools = children.OfType<ToolViewModel>().Select(x => x.Id).ToList();
            var nested = children.OfType<IDock>().Select(CaptureNode).Where(x => x != null).ToList();

            if (nested.Count == 0)
            {
                return tools.Count == 0 ? null : new DockLayoutState
                {
                    Proportion = dock.Proportion,
                    Tools = tools,
                    ActiveTool = dock.ActiveDockable is ToolViewModel active ? active.Id : tools[0],
                };
            }

            if (tools.Count > 0)
                nested.Insert(0, new DockLayoutState { Tools = tools, ActiveTool = tools[0] });
            if (nested.Count == 1)
            {
                nested[0].Proportion = dock.Proportion;
                return nested[0];
            }
            return new DockLayoutState
            {
                IsSplit = true,
                Vertical = dock is IProportionalDock { Orientation: Orientation.Vertical },
                Proportion = dock.Proportion,
                Children = nested,
            };
        }

        public void Hide(string id)
        {
            if (tools.TryGetValue(id, out var tool) && tool.Owner != null)
                CloseDockable(tool);
        }

        public void Show(string id)
        {
            if (!tools.TryGetValue(id, out var tool) || root == null)
                return;

            // closed panels stay hidden in the root of their window, when it's gone they dock in the main one
            if (tool.Owner is IRootDock hiddenIn && hiddenIn.HiddenDockables?.Contains(tool) == true)
            {
                if (hiddenIn == root || root.Windows?.Any(w => w.Layout == hiddenIn) == true)
                    RestoreDockable(tool);
                else
                {
                    hiddenIn.HiddenDockables.Remove(tool);
                    tool.OriginalOwner = null;
                    tool.Owner = null;
                }
            }
            else if (IsDockablePinned(tool))
                UnpinDockable(tool);

            if (tool.Owner is IDock owner && owner.VisibleDockables?.Contains(tool) == true)
            {
                SetActiveDockable(tool);
                SetFocusedDockable(owner, tool);
                if (FloatingWindowOf(tool)?.Host is global::Avalonia.Controls.Window window)
                {
                    if (window.WindowState == global::Avalonia.Controls.WindowState.Minimized)
                        window.WindowState = global::Avalonia.Controls.WindowState.Normal;
                    window.Activate();
                }
                return;
            }

            var target = (id == ToolIds.NameHierarchy ? FindToolDock(root, tools[ToolIds.SceneHierarchy]) : null)
                ?? FindToolDock(root, tools[ToolIds.Preview]) ?? FindToolDock(root, null);
            if (target == null)
                return;
            AddDockable(target, tool);
            SetActiveDockable(tool);
            SetFocusedDockable(target, tool);
        }

        private IDockWindow FloatingWindowOf(IDockable tool)
            => root.Windows?.FirstOrDefault(w => w.Layout != null && CollectTools(w.Layout).Contains(tool.Id));

        public void DockFloating()
        {
            if (root?.Windows == null)
                return;
            foreach (var window in root.Windows.ToList())
            {
                var ids = window.Layout != null ? CollectTools(window.Layout).ToList() : new List<string>();
                foreach (var id in ids)
                {
                    if (tools.TryGetValue(id, out var tool))
                    {
                        RemoveDockable(tool, true);
                        Show(id);
                    }
                }
                if (root.Windows.Contains(window))
                    RemoveWindow(window);
            }
        }

        public void SetFloatingOnTop(bool onTop)
        {
            FloatingWindow.KeepOnTop = onTop;
            Dock.Settings.DockSettings.UseOwnerForFloatingWindows = onTop;
            foreach (var window in HostWindows.OfType<FloatingWindow>())
            {
                window.ApplyKeepOnTop();
                if (onTop)
                    window.BringToFront();
            }
        }

        public void SetFloatingEnabled(bool enabled)
        {
            foreach (var window in HostWindows.OfType<FloatingWindow>())
                window.IsEnabled = enabled;
        }

        // dock keeps the window open without panels
        public override void OnDockableClosed(IDockable dockable)
        {
            base.OnDockableClosed(dockable);
            QueueEmptyWindowCheck();
        }

        public override void OnDockableHidden(IDockable dockable)
        {
            base.OnDockableHidden(dockable);
            QueueEmptyWindowCheck();
        }

        public override void OnDockableRemoved(IDockable dockable)
        {
            base.OnDockableRemoved(dockable);
            QueueEmptyWindowCheck();
        }

        public override void OnDockableMoved(IDockable dockable)
        {
            base.OnDockableMoved(dockable);
            QueueEmptyWindowCheck();
        }

        // after the current operation, it can still add a panel to the window
        private void QueueEmptyWindowCheck()
        {
            if (emptyWindowCheckQueued)
                return;
            emptyWindowCheckQueued = true;
            Dispatcher.UIThread.Post(CloseEmptyWindows, DispatcherPriority.Background);
        }

        private void CloseEmptyWindows()
        {
            emptyWindowCheckQueued = false;
            if (root?.Windows == null)
                return;
            foreach (var window in root.Windows.ToList())
            {
                if (window.Layout is not IRootDock layout || CollectTools(layout).Any())
                    continue;
                // panels closed in this window would come back into it
                if (layout.HiddenDockables != null)
                {
                    foreach (var hidden in layout.HiddenDockables.ToList())
                    {
                        layout.HiddenDockables.Remove(hidden);
                        hidden.OriginalOwner = null;
                        hidden.Owner = null;
                    }
                }
                if (root.Windows.Contains(window))
                    RemoveWindow(window);
            }
        }

        private static IToolDock FindToolDock(IDockable node, IDockable containing)
        {
            switch (node)
            {
                case IToolDock toolDock when containing == null || toolDock.VisibleDockables?.Contains(containing) == true:
                    return toolDock;
                case IDock dock when dock.VisibleDockables != null:
                    foreach (var child in dock.VisibleDockables)
                    {
                        if (FindToolDock(child, containing) is { } found)
                            return found;
                    }
                    return null;
                default:
                    return null;
            }
        }
    }
}
