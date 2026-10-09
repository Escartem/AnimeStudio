using System.Collections.Generic;
using System.Linq;
using AnimeStudio.GUI.Avalonia.ViewModels;
using AnimeStudio.GUI.Core;
using Dock.Model.Controls;
using Dock.Model.Core;
using Dock.Model.Mvvm;

namespace AnimeStudio.GUI.Avalonia.Docking
{
    public sealed class DockFactory : Factory
    {
        private readonly Dictionary<string, ToolViewModel> tools;
        private readonly List<(IToolDock Dock, IDockable Tool)> activeTools = new();
        private IRootDock root;

        public DockFactory(IEnumerable<ToolViewModel> tools)
        {
            this.tools = tools.ToDictionary(x => x.Id);
            HideToolsOnClose = true;
        }

        // Same arrangement as the WinForms window: hierarchy/list/classes on the left, preview/dump on the right.
        public static DockLayoutState DefaultLayout() => new()
        {
            IsSplit = true,
            Children =
            {
                new DockLayoutState { Proportion = 0.4, Tools = { ToolIds.SceneHierarchy, ToolIds.AssetList, ToolIds.AssetClasses }, ActiveTool = ToolIds.AssetList },
                new DockLayoutState { Proportion = 0.6, Tools = { ToolIds.Preview, ToolIds.Dump }, ActiveTool = ToolIds.Preview },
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
            var main = root?.VisibleDockables?.FirstOrDefault();
            return main != null ? CaptureNode(main) : null;
        }

        private static DockLayoutState CaptureNode(IDockable dockable)
        {
            switch (dockable)
            {
                case IProportionalDock split:
                    var state = new DockLayoutState
                    {
                        IsSplit = true,
                        Vertical = split.Orientation == Orientation.Vertical,
                        Proportion = split.Proportion,
                    };
                    foreach (var child in split.VisibleDockables ?? Enumerable.Empty<IDockable>())
                    {
                        if (child is not IProportionalDockSplitter && CaptureNode(child) is { } node)
                            state.Children.Add(node);
                    }
                    return state.Children.Count > 0 ? state : null;
                case IToolDock toolDock:
                    var ids = (toolDock.VisibleDockables ?? Enumerable.Empty<IDockable>()).OfType<ToolViewModel>().Select(x => x.Id).ToList();
                    return ids.Count == 0 ? null : new DockLayoutState
                    {
                        Proportion = toolDock.Proportion,
                        Tools = ids,
                        ActiveTool = toolDock.ActiveDockable?.Id,
                    };
                default:
                    return null;
            }
        }

        public void Show(string id)
        {
            if (!tools.TryGetValue(id, out var tool) || root == null)
                return;

            if (root.HiddenDockables?.Contains(tool) == true)
                RestoreDockable(tool);
            else if (IsDockablePinned(tool))
                UnpinDockable(tool);

            if (tool.Owner is IDock owner && owner.VisibleDockables?.Contains(tool) == true)
            {
                SetActiveDockable(tool);
                SetFocusedDockable(owner, tool);
                return;
            }

            var target = FindToolDock(root, tools[ToolIds.Preview]) ?? FindToolDock(root, null);
            if (target == null)
                return;
            AddDockable(target, tool);
            SetActiveDockable(tool);
            SetFocusedDockable(target, tool);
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
