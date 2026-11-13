using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AnimeStudio
{
    // lpak files hold UnityFS chunks, the unity version comes from globalgamemanagers
    public sealed class AFKJourneyGame : GameHooks, IGameModule
    {
        public void Register(GameRegistry registry) => registry.Add(new Game(GameType.AFKJourney, "AFK Journey") { Hooks = this });

        // globalgamemanagers, data.unity3d, then by size
        public override string[] OrderFiles(string[] files) => OrderFilesForLoading(files);

        private static string[] OrderFilesForLoading(IEnumerable<string> files)
        {
            return files
                .OrderBy(file => GetLoadPriority(Path.GetFileName(file)))
                .ThenBy(file => new FileInfo(file).Length)
                .ThenBy(file => file, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private static int GetLoadPriority(string fileName)
        {
            return fileName.ToLowerInvariant() switch
            {
                "globalgamemanagers" => 0,
                "data.unity3d" => 1,
                _ => 2,
            };
        }

        public override bool LoadFile(AssetsManager manager, string path) => AFKJourneyUtils.IsLpakPath(path) && LoadAfkJourneyLpakFile(manager, path);

        private static bool LoadAfkJourneyLpakFile(AssetsManager manager, string fullName)
        {
            var chunks = AFKJourneyUtils.ScanLpakUnityFsChunks(fullName);
            if (chunks.Count == 0)
            {
                Logger.Warning($"AFK Journey lpak {fullName} did not contain valid UnityFS chunks. Falling back to normal loading.");
                return false;
            }

            Logger.Info($"Loading AFK Journey lpak {fullName} ({chunks.Count} UnityFS chunks)");
            try
            {
                using var stream = File.Open(fullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                Progress.Reset();
                for (var i = 0; i < chunks.Count; i++)
                {
                    var chunk = chunks[i];
                    var chunkPath = AFKJourneyUtils.GetLpakChunkVirtualPath(fullName, chunk);
                    Logger.Verbose($"Loading AFK Journey lpak chunk {i + 1}/{chunks.Count} at 0x{chunk.Offset:X8}, size 0x{chunk.Size:X8}");
                    var chunkStream = new BoundedStream(stream, chunk.Offset, chunk.Size, leaveOpen: true);
                    var reader = new FileReader(chunkPath, chunkStream);
                    manager.LoadGameBlockFile(reader, fullName, chunk.Offset, false);
                    Progress.Report(i + 1, chunks.Count);
                }
            }
            catch (Exception e)
            {
                Logger.Error($"Error while reading AFK Journey lpak {fullName}", e);
            }

            return true;
        }

        public override string ResolveUnityVersion(AssetsManager manager, string originalPath)
        {
            try
            {
                var directory = Path.GetDirectoryName(Path.GetFullPath(originalPath));
                while (!string.IsNullOrEmpty(directory))
                {
                    var globalGameManagersPath = Path.Combine(directory, "globalgamemanagers");
                    if (File.Exists(globalGameManagersPath))
                    {
                        using var versionReader = new FileReader(globalGameManagersPath);
                        var versionFile = new SerializedFile(versionReader, manager);
                        if (!string.IsNullOrEmpty(versionFile.unityVersion) && versionFile.unityVersion != "0.0.0")
                        {
                            Logger.Verbose($"Resolved AFK Journey Unity version {versionFile.unityVersion} from {globalGameManagersPath}");
                            return versionFile.unityVersion;
                        }
                    }

                    directory = Path.GetDirectoryName(directory);
                }
            }
            catch (Exception ex)
            {
                Logger.Verbose($"Failed to resolve AFK Journey Unity version from install root: {ex.Message}");
            }

            return null;
        }

        public override bool PinsUnityVersion => true;

        public override int? ExtractFile(string path, string outputDirectory) =>
            AFKJourneyUtils.IsSupportedSpecialFile(path) ? AFKJourneyUtils.TryExtractSpecialFile(path, outputDirectory) : null;

        public override bool HasLooseAssets => true;

        public override LooseAssetKind GetLooseAssetKind(string path)
        {
            if (!AFKJourneyUtils.IsPreviewableSpecialFile(path))
            {
                return LooseAssetKind.None;
            }
            return Path.GetExtension(path).Equals(".jsone", StringComparison.OrdinalIgnoreCase) ? LooseAssetKind.Text : LooseAssetKind.Texture;
        }

        public override string ReadLooseText(string path) => AFKJourneyUtils.DecryptJsoneToText(File.ReadAllBytes(path));

        public override (byte[] Pixels, int Width, int Height, string Format) ReadLooseTexture(string path) => AFKJourneyUtils.DecodeDxtToBitmapData(path);

        public override string ExportLooseTexture(string path, string outputPath) => AFKJourneyUtils.DecodeDxtFile(path, outputPath);
    }
}
