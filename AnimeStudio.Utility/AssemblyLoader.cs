using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;

namespace AnimeStudio
{
    public sealed class AssemblyLoader
    {
        private readonly object gate = new object();
        private readonly Dictionary<string, ModuleDefinition> modules = new Dictionary<string, ModuleDefinition>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<(string Script, string Version), TypeTree> trees = new Dictionary<(string, string), TypeTree>();
        private MyAssemblyResolver resolver;

        public string Folder { get; private set; }
        public int Count => modules.Count;

        public bool Load(string folder)
        {
            lock (gate)
            {
                Unload();
                var files = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.dll") : Array.Empty<string>();
                resolver = new MyAssemblyResolver();
                resolver.AddSearchDirectory(folder);
                // in memory, so the files can be replaced while they are loaded
                var parameters = new ReaderParameters { AssemblyResolver = resolver, InMemory = true };
                foreach (var file in files)
                {
                    try
                    {
                        var assembly = AssemblyDefinition.ReadAssembly(file, parameters);
                        if (modules.TryAdd(assembly.MainModule.Name, assembly.MainModule))
                            resolver.Register(assembly);
                        else
                            assembly.Dispose();
                    }
                    catch (Exception e)
                    {
                        Logger.Verbose($"{Path.GetFileName(file)} is not a .NET DLL: {e.Message}");
                    }
                }
                if (modules.Count == 0)
                {
                    Unload();
                    Logger.Warning($"No .NET DLL in {folder}");
                    return false;
                }
                Folder = folder;
                Logger.Info($"Loaded {modules.Count} DLLs from {folder}");
                return true;
            }
        }

        public void Unload()
        {
            lock (gate)
            {
                foreach (var module in modules.Values)
                    module.Dispose();
                modules.Clear();
                trees.Clear();
                resolver?.Dispose();
                resolver = null;
                Folder = null;
            }
        }

        public static string FindGameFolder(string path)
        {
            try
            {
                var start = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
                if (string.IsNullOrEmpty(start))
                    return null;
                foreach (var data in Directory.EnumerateDirectories(start, "*_Data"))
                {
                    if (HasDlls(Path.Combine(data, "Managed")))
                        return Path.Combine(data, "Managed");
                }
                for (var folder = Path.GetFullPath(start); folder != null; folder = Path.GetDirectoryName(folder))
                {
                    if (HasDlls(Path.Combine(folder, "Managed")))
                        return Path.Combine(folder, "Managed");
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Logger.Verbose($"Unable to look for the DLLs of {path}: {e.Message}");
            }
            return null;
        }

        private static bool HasDlls(string folder) => Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*.dll").Any();

        // only the fields every script has when its class isn't in the DLLs
        public TypeTree TreeOf(MonoBehaviour m_MonoBehaviour)
        {
            lock (gate)
            {
                m_MonoBehaviour.m_Script.TryGet(out var script);
                return TreeOf(script, m_MonoBehaviour.version);
            }
        }

        public TypeTree TreeOf(MonoScript script)
        {
            lock (gate)
                return TreeOf(script, script.version);
        }

        private TypeTree TreeOf(MonoScript script, int[] version)
        {
            var key = (script == null ? string.Empty : $"{script.m_AssemblyName}:{NameOf(script)}", string.Join('.', version));
            if (!trees.TryGetValue(key, out var tree))
                trees[key] = tree = new ScriptTree(this) { m_Nodes = MonoBehaviourConverter.ToNodes(version, script == null ? null : Find(script)) };
            return tree;
        }

        private sealed class ScriptTree(AssemblyLoader loader) : TypeTree
        {
            public override TypeTree FindReference(SerializedFile file, string name, string ns, string assembly) => loader.ReferenceOf(file.version, name, ns, assembly);
        }

        private TypeTree ReferenceOf(int[] version, string name, string ns, string assembly)
        {
            lock (gate)
            {
                var fullName = ns.Length == 0 ? name : $"{ns}.{name}";
                var key = ($"reference {assembly}:{fullName}", string.Join('.', version));
                if (!trees.TryGetValue(key, out var tree))
                    trees[key] = tree = Find(assembly, fullName) is { } type ? new ScriptTree(this) { m_Nodes = MonoBehaviourConverter.ToReferenceNodes(version, type) } : null;
                return tree;
            }
        }

        public bool Knows(MonoBehaviour m_MonoBehaviour)
        {
            lock (gate)
                return m_MonoBehaviour.m_Script.TryGet(out var script) && Find(script) != null;
        }

        private static string NameOf(MonoScript script) => string.IsNullOrEmpty(script.m_Namespace) ? script.m_ClassName : $"{script.m_Namespace}.{script.m_ClassName}";

        private TypeDefinition Find(MonoScript script) => Find(script.m_AssemblyName, NameOf(script));

        private TypeDefinition Find(string assembly, string name)
        {
            // some versions leave the extension out
            if (modules.TryGetValue(assembly, out var module) || modules.TryGetValue(assembly + ".dll", out module))
            {
                if (module.GetType(name) is { } type)
                    return type;
            }
            // its classes moved to the UnityEngine.*Module DLLs
            return assembly.StartsWith("UnityEngine", StringComparison.Ordinal)
                ? modules.Values.Select(x => x.GetType(name)).FirstOrDefault(x => x != null)
                : null;
        }
    }
}
