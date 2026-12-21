using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;

namespace AnimeStudio.App
{
    public interface ISceneTree
    {
        IReadOnlyList<int> Roots { get; }
        string GetName(int id);
        bool HasModel(int id);
        int GetParent(int id);
        int GetChildCount(int id);
        IEnumerable<int> GetChildren(int id);
        bool IsChecked(int id);
        void SetChecked(int id, bool value);
        void ClearChecks();
        int GetRoot(int id);
        List<int> Search(Regex regex);
    }

    // ids are indices into the arrays, children are linked lists
    public sealed class SceneGraph : ISceneTree
    {
        private struct Node
        {
            public string Name;
            // null for file nodes
            public SerializedFile File;
            public long PathID;
            public int Parent;
            public int FirstChild;
            public int LastChild;
            public int NextSibling;
            public int ChildCount;
            public bool HasModel;
        }

        private readonly List<Node> nodes = new();
        private readonly List<int> roots = new();
        private BitArray checkedNodes = new(0);

        public int Count => nodes.Count;
        public IReadOnlyList<int> Roots => roots;

        public string GetName(int id) => nodes[id].Name;
        public GameObject GetGameObject(int id) => nodes[id].File != null && nodes[id].File.TryGetObject(nodes[id].PathID, out var obj) ? obj as GameObject : null;
        public bool IsGameObject(int id) => nodes[id].File != null;
        public bool HasModel(int id) => nodes[id].HasModel;
        public int GetParent(int id) => nodes[id].Parent;
        public int GetChildCount(int id) => nodes[id].ChildCount;
        public bool IsChecked(int id) => checkedNodes[id];

        public IEnumerable<int> GetChildren(int id)
        {
            for (var child = nodes[id].FirstChild; child != -1; child = nodes[child].NextSibling)
                yield return child;
        }

        public int GetDepth(int id)
        {
            var depth = 0;
            for (var p = nodes[id].Parent; p != -1; p = nodes[p].Parent)
                depth++;
            return depth;
        }

        public int GetRoot(int id)
        {
            while (nodes[id].Parent != -1)
                id = nodes[id].Parent;
            return id;
        }

        internal bool IsInside(int id, int ancestor)
        {
            if (id == ancestor)
                return true;
            if (nodes[ancestor].ChildCount == 0)
                return false;
            while (id != -1 && id != ancestor)
                id = nodes[id].Parent;
            return id == ancestor;
        }

        internal Dictionary<(SerializedFile, long), int> GameObjectNodes()
        {
            var result = new Dictionary<(SerializedFile, long), int>(nodes.Count);
            for (var i = 0; i < nodes.Count; i++)
            {
                if (nodes[i].File != null)
                    result.TryAdd((nodes[i].File, nodes[i].PathID), i);
            }
            return result;
        }

        internal int AddNode(string name, SerializedFile file = null, long pathID = 0, bool hasModel = false)
        {
            nodes.Add(new Node
            {
                Name = name,
                File = file,
                PathID = pathID,
                Parent = -1,
                FirstChild = -1,
                LastChild = -1,
                NextSibling = -1,
                HasModel = hasModel,
            });
            return nodes.Count - 1;
        }

        internal void AddChild(int parent, int child)
        {
            var span = CollectionsMarshal.AsSpan(nodes);
            ref var p = ref span[parent];
            span[child].Parent = parent;
            if (p.LastChild == -1)
                p.FirstChild = child;
            else
                span[p.LastChild].NextSibling = child;
            p.LastChild = child;
            p.ChildCount++;
        }

        internal void AddRoot(int id) => roots.Add(id);

        internal void Seal()
        {
            nodes.TrimExcess();
            checkedNodes = new BitArray(nodes.Count);
        }

        internal void Write(BinaryWriter writer, Func<SerializedFile, int> fileIndex, Action onNode)
        {
            writer.Write(nodes.Count);
            foreach (var node in nodes)
            {
                onNode();
                writer.Write(node.Name ?? string.Empty);
                writer.Write(node.File != null ? fileIndex(node.File) : -1);
                writer.Write(node.PathID);
                writer.Write(node.Parent);
                writer.Write(node.FirstChild);
                writer.Write(node.LastChild);
                writer.Write(node.NextSibling);
                writer.Write(node.ChildCount);
                writer.Write(node.HasModel);
            }
            writer.Write(roots.Count);
            foreach (var root in roots)
                writer.Write(root);
        }

        internal static SceneGraph Read(BinaryReader reader, IReadOnlyList<SerializedFile> files, Func<string, string> intern)
        {
            var scene = new SceneGraph();
            var count = reader.ReadInt32();
            scene.nodes.Capacity = count;
            for (var i = 0; i < count; i++)
            {
                var name = intern(reader.ReadString());
                var file = reader.ReadInt32();
                scene.nodes.Add(new Node
                {
                    Name = name,
                    File = file >= 0 ? files[file] : null,
                    PathID = reader.ReadInt64(),
                    Parent = reader.ReadInt32(),
                    FirstChild = reader.ReadInt32(),
                    LastChild = reader.ReadInt32(),
                    NextSibling = reader.ReadInt32(),
                    ChildCount = reader.ReadInt32(),
                    HasModel = reader.ReadBoolean(),
                });
            }
            count = reader.ReadInt32();
            for (var i = 0; i < count; i++)
                scene.roots.Add(reader.ReadInt32());
            scene.Seal();
            return scene;
        }

        public void SetChecked(int id, bool value)
        {
            var stack = new Stack<int>();
            stack.Push(id);
            while (stack.Count > 0)
            {
                var node = stack.Pop();
                checkedNodes[node] = value;
                foreach (var child in GetChildren(node))
                    stack.Push(child);
            }
        }

        public void ClearChecks() => checkedNodes.SetAll(false);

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
                if (regex.IsMatch(nodes[node].Name))
                    results.Add(node);
                children.Clear();
                children.AddRange(GetChildren(node));
                for (var i = children.Count - 1; i >= 0; i--)
                    stack.Push(children[i]);
            }
            return results;
        }

        // a checked GameObject hides its checked descendants
        public List<GameObject> CollectCheckedGameObjects(IEnumerable<int> from)
        {
            var result = new List<GameObject>();
            foreach (var id in from)
            {
                foreach (var node in PreOrder(id, x => !(nodes[x].File != null && checkedNodes[x])))
                {
                    if (nodes[node].File != null && checkedNodes[node] && GetGameObject(node) is { } gameObject)
                        result.Add(gameObject);
                }
            }
            return result;
        }

        public List<GameObject> CollectCheckedGameObjects() => CollectCheckedGameObjects(roots);

        public void CollectSubtree(int id, List<GameObject> gameObjects)
        {
            foreach (var node in PreOrder(id, _ => true))
            {
                if (GetGameObject(node) is { } gameObject)
                    gameObjects.Add(gameObject);
            }
        }

        private IEnumerable<int> PreOrder(int id, Func<int, bool> descend)
        {
            var stack = new Stack<int>();
            stack.Push(id);
            var children = new List<int>();
            while (stack.Count > 0)
            {
                var node = stack.Pop();
                yield return node;
                if (!descend(node))
                    continue;
                children.Clear();
                children.AddRange(GetChildren(node));
                for (var i = children.Count - 1; i >= 0; i--)
                    stack.Push(children[i]);
            }
        }

        public Dictionary<string, object> BuildHierarchyDump(CancellationToken token = default)
        {
            var result = new Dictionary<string, object>();
            foreach (var root in roots)
                result.TryAdd(nodes[root].Name, DumpNode(root, token));
            return result;
        }

        private object DumpNode(int id, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var dict = new Dictionary<string, object>();
            foreach (var child in GetChildren(id))
            {
                if (HasAnimatedGameObject(child))
                    dict.TryAdd(nodes[child].Name, DumpNode(child, token));
            }
            return dict.Count == 0 ? string.Empty : dict;
        }

        private bool HasAnimatedGameObject(int id)
        {
            for (; id != -1; id = nodes[id].FirstChild)
            {
                var gameObject = GetGameObject(id);
                if (gameObject?.m_Transform != null && !gameObject.m_Transform.m_Father.IsNull)
                    return gameObject.m_Animator != null;
            }
            return false;
        }
    }
}
