using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using AnimeStudio.App;
using AnimeStudio.GUI.Collections;
using AnimeStudio.GUI.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AnimeStudio.GUI.ViewModels
{
    public sealed partial class SceneNodeItem : ObservableObject
    {
        private readonly ISceneTree scene;
        private readonly SceneHierarchyViewModel owner;

        public int Id { get; }
        public int Depth { get; }
        public string Name => scene.GetName(Id);
        public bool HasChildren => scene.GetChildCount(Id) > 0;
        public bool HasModel => scene.HasModel(Id);
        public global::Avalonia.Thickness Indent => new(Depth * 16, 0, 0, 0);

        [ObservableProperty] private bool isExpanded;

        public SceneNodeItem(ISceneTree scene, SceneHierarchyViewModel owner, int id, int depth)
        {
            this.scene = scene;
            this.owner = owner;
            Id = id;
            Depth = depth;
        }

        public bool IsChecked
        {
            get => scene.IsChecked(Id);
            set
            {
                if (value == scene.IsChecked(Id))
                    return;
                scene.SetChecked(Id, value);
                owner.RefreshChecks(this);
            }
        }

        public void RaiseChecked() => OnPropertyChanged(nameof(IsChecked));

        partial void OnIsExpandedChanged(bool value) => owner.SetExpanded(this, value);
    }

    public partial class SceneHierarchyViewModel : ToolViewModel
    {
        private readonly StudioSession session;
        private readonly Func<AssetCatalog, ISceneTree> tree;
        private List<int> searchResults = new();
        private int nextResult;

        // opening the parents of each match is slow with thousands of them
        private const int MaxRevealed = 200;

        public RangeCollection<SceneNodeItem> Items { get; } = new();

        [ObservableProperty] private string searchText = string.Empty;
        [ObservableProperty] private SceneNodeItem selectedItem;
        [ObservableProperty] private string searchStatus;
        [ObservableProperty] private bool searchFailed;

        public SceneHierarchyViewModel(StudioSession session, string id, string title, Func<AssetCatalog, ISceneTree> tree) : base(id, title)
        {
            this.session = session;
            this.tree = tree;
        }

        private ISceneTree Scene => tree(session.Catalog);

        public void OnCatalogChanged()
        {
            ResetSearch();
            ShowRoots();
        }

        private void ResetSearch()
        {
            searchResults.Clear();
            nextResult = 0;
            SearchStatus = null;
            SearchFailed = false;
        }

        [RelayCommand]
        private void CollapseAll() => ShowRoots();

        private void ShowRoots()
        {
            var scene = Scene;
            var roots = new List<SceneNodeItem>(scene.Roots.Count);
            foreach (var root in scene.Roots)
                roots.Add(new SceneNodeItem(scene, this, root, 0));
            Items.Reset(roots);
        }

        partial void OnSearchTextChanged(string value) => ResetSearch();

        internal void SetExpanded(SceneNodeItem item, bool expanded)
        {
            var index = Items.IndexOf(item);
            if (index < 0)
                return;
            if (expanded)
            {
                var children = new List<SceneNodeItem>(Scene.GetChildCount(item.Id));
                foreach (var child in Scene.GetChildren(item.Id))
                    children.Add(new SceneNodeItem(Scene, this, child, item.Depth + 1));
                Items.InsertRange(index + 1, children);
            }
            else
            {
                var end = index + 1;
                while (end < Items.Count && Items[end].Depth > item.Depth)
                    end++;
                Items.RemoveRange(index + 1, end - index - 1);
            }
        }

        public event Action ChecksChanged;

        internal void RefreshChecks(SceneNodeItem item)
        {
            var index = Items.IndexOf(item);
            item.RaiseChecked();
            for (var i = index + 1; i >= 1 && i < Items.Count && Items[i].Depth > item.Depth; i++)
                Items[i].RaiseChecked();
            ChecksChanged?.Invoke();
        }

        public void RefreshAllChecks()
        {
            foreach (var item in Items)
                item.RaiseChecked();
        }

        [RelayCommand]
        private void UncheckAll()
        {
            Scene.ClearChecks();
            RefreshAllChecks();
            ChecksChanged?.Invoke();
        }

        public SceneNodeItem Reveal(int id)
        {
            var path = new Stack<int>();
            for (var p = id; p != -1; p = Scene.GetParent(p))
                path.Push(p);

            SceneNodeItem current = null;
            var start = 0;
            while (path.Count > 0)
            {
                var target = path.Pop();
                current = null;
                for (var i = start; i < Items.Count; i++)
                {
                    if (Items[i].Id == target)
                    {
                        current = Items[i];
                        start = i + 1;
                        break;
                    }
                }
                if (current == null)
                    return null;
                if (path.Count > 0 && !current.IsExpanded)
                    current.IsExpanded = true;
            }
            return current;
        }

        public void Select(int id)
        {
            var item = Reveal(id);
            if (item != null)
                SelectedItem = item;
        }

        // Enter: next match, Shift: all matches, Alt: act on the root of the match, Ctrl: check instead of uncheck
        public async Task SearchAsync(bool all, bool root, bool check)
        {
            if (string.IsNullOrEmpty(SearchText))
                return;
            if (searchResults.Count == 0)
            {
                Regex regex;
                try
                {
                    regex = new Regex(SearchText, RegexOptions.IgnoreCase);
                }
                catch (ArgumentException ex)
                {
                    SearchStatus = ex.Message;
                    SearchFailed = true;
                    return;
                }
                var scene = Scene;
                var results = await Task.Run(() => scene.Search(regex));
                if (scene != Scene)
                    return;
                searchResults = results;
                nextResult = 0;
            }
            SearchFailed = searchResults.Count == 0;
            if (SearchFailed)
            {
                SearchStatus = "no match";
                return;
            }

            if (all)
            {
                foreach (var id in searchResults)
                    Scene.SetChecked(root ? Scene.GetRoot(id) : id, check);
                foreach (var id in searchResults.Take(MaxRevealed))
                    Reveal(root ? Scene.GetRoot(id) : id);
                RefreshAllChecks();
                ChecksChanged?.Invoke();
                Select(searchResults[0]);
                SearchStatus = searchResults.Count == 1 ? "1 match" : $"{searchResults.Count:N0} matches";
            }
            else
            {
                if (nextResult >= searchResults.Count)
                    nextResult = 0;
                var id = searchResults[nextResult++];
                Mark(id, root, check);
                Select(id);
                SearchStatus = $"{nextResult:N0} of {searchResults.Count:N0}";
            }
        }

        private void Mark(int id, bool root, bool check)
        {
            var target = Reveal(root ? Scene.GetRoot(id) : id);
            if (target != null)
                target.IsChecked = check;
        }
    }
}
