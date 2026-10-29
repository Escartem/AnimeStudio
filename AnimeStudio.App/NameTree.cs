using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace AnimeStudio.App
{
    // Avatar_Girl_Catalyst_Feiyan goes under Avatar > Girl > Catalyst
    public sealed class NameTree : ISceneTree
    {
        private sealed class Folder
        {
            public string Name;
            public int Parent;
            public List<int> Children = new();
        }

        private readonly SceneGraph scene;
        private readonly List<Folder> folders = new();
        private readonly List<int> roots = new();
        private readonly Dictionary<int, int> grouped = new();
        private BitArray checkedFolders;

        public NameTree(SceneGraph scene)
        {
            this.scene = scene;
            var gameObjects = new List<int>();
            for (var id = 0; id < scene.Count; id++)
            {
                // under a file node or without a parent
                var parent = scene.GetParent(id);
                if (scene.IsGameObject(id) && (parent == -1 || !scene.IsGameObject(parent)))
                    gameObjects.Add(id);
            }
            gameObjects.Sort((a, b) => string.Compare(scene.GetName(a), scene.GetName(b), StringComparison.OrdinalIgnoreCase));

            var byName = new Dictionary<(int Parent, string Name), int>();
            var leaves = new List<(int Parent, int Id)>();
            foreach (var id in gameObjects)
            {
                var parts = (scene.GetName(id) ?? string.Empty).Split('_', StringSplitOptions.RemoveEmptyEntries);
                var parent = -1;
                for (var i = 0; i < parts.Length - 1; i++)
                {
                    if (!byName.TryGetValue((parent, parts[i]), out var folder))
                    {
                        folders.Add(new Folder { Name = parts[i], Parent = parent });
                        folder = scene.Count + folders.Count - 1;
                        byName.Add((parent, parts[i]), folder);
                    }
                    parent = folder;
                }
                leaves.Add((parent, id));
            }

            var folderIds = new List<int>(folders.Count);
            for (var i = 0; i < folders.Count; i++)
                folderIds.Add(scene.Count + i);
            folderIds.Sort((a, b) => string.Compare(GetName(a), GetName(b), StringComparison.OrdinalIgnoreCase));
            foreach (var id in folderIds)
                ChildrenOf(FolderOf(id).Parent).Add(id);
            foreach (var (parent, id) in leaves)
            {
                ChildrenOf(parent).Add(id);
                if (parent != -1)
                    grouped.Add(id, parent);
            }
            checkedFolders = new BitArray(folders.Count);
        }

        public int Count => scene.Count + folders.Count;
        public IReadOnlyList<int> Roots => roots;

        private bool IsFolder(int id) => id >= scene.Count;
        private Folder FolderOf(int id) => folders[id - scene.Count];
        private List<int> ChildrenOf(int parent) => parent == -1 ? roots : FolderOf(parent).Children;

        public string GetName(int id) => IsFolder(id) ? FolderOf(id).Name : scene.GetName(id);
        public bool HasModel(int id) => !IsFolder(id) && scene.HasModel(id);

        public int GetParent(int id)
        {
            if (IsFolder(id))
                return FolderOf(id).Parent;
            if (grouped.TryGetValue(id, out var folder))
                return folder;
            var parent = scene.GetParent(id);
            return parent != -1 && scene.IsGameObject(parent) ? parent : -1;
        }

        public int GetChildCount(int id) => IsFolder(id) ? FolderOf(id).Children.Count : scene.GetChildCount(id);
        public IEnumerable<int> GetChildren(int id) => IsFolder(id) ? FolderOf(id).Children : scene.GetChildren(id);

        public int GetRoot(int id)
        {
            for (var parent = GetParent(id); parent != -1; parent = GetParent(id))
                id = parent;
            return id;
        }

        public bool IsChecked(int id) => IsFolder(id) ? checkedFolders[id - scene.Count] : scene.IsChecked(id);

        public void SetChecked(int id, bool value)
        {
            if (!IsFolder(id))
            {
                scene.SetChecked(id, value);
                return;
            }
            var stack = new Stack<int>();
            stack.Push(id);
            while (stack.Count > 0)
            {
                var node = stack.Pop();
                if (!IsFolder(node))
                {
                    scene.SetChecked(node, value);
                    continue;
                }
                checkedFolders[node - scene.Count] = value;
                foreach (var child in FolderOf(node).Children)
                    stack.Push(child);
            }
        }

        public void ClearChecks()
        {
            checkedFolders.SetAll(false);
            scene.ClearChecks();
        }

        public List<int> Search(Regex regex)
        {
            var results = new List<int>();
            var stack = new Stack<int>();
            for (var i = roots.Count - 1; i >= 0; i--)
                stack.Push(roots[i]);
            var children = new List<int>();
            while (stack.Count > 0)
            {
                var node = stack.Pop();
                if (regex.IsMatch(GetName(node)))
                    results.Add(node);
                children.Clear();
                children.AddRange(GetChildren(node));
                for (var i = children.Count - 1; i >= 0; i--)
                    stack.Push(children[i]);
            }
            return results;
        }
    }
}
