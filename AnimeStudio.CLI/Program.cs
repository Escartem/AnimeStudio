using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using AnimeStudio.App;
using AnimeStudio.CLI.Properties;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    [Flags]
    public enum MapOpType
    {
        None,
        Load,
        CABMap,
        AssetMap = 4,
        Both = 8,
        All = Both | Load,
    }

    public class Program
    {
        public static void Main(string[] args)
        {
            NativeProbing.Install();
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            AppPaths.Apply();
            PluginManager.Load(typeof(Program).Assembly);
            LoadSettings();
            CommandLine.Init(args);
        }

        private static void LoadSettings()
        {
            if (!File.Exists(AppPaths.SettingsFile))
                return;
            try
            {
                var settings = JObject.Parse(File.ReadAllText(AppPaths.SettingsFile));
                UnityCNManager.SetKeys(settings["UnityCNKeys"]?.ToObject<List<UnityCNKey>>());
                AppPaths.SetCacheDirectory(settings["CacheFolder"]?.ToObject<string>());
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or ArgumentException)
            {
                Console.Error.WriteLine($"Using the default UnityCN keys and cache folder, {AppPaths.SettingsFile} can't be read: {e.Message}");
            }
        }

        public static void Run(Options o)
        {
            ProcessedList processedList = null;
            try
            {
                Logger.Default = new ConsoleLogger();
                var game = GameManager.GetGame(o.GameName);
                var context = new StudioContext(new AssetsManager { ResolveDependencies = true });

                if (game == null)
                {
                    Console.WriteLine("Invalid Game !!");
                    Console.WriteLine(GameManager.SupportedGames());
                    Environment.ExitCode = 1;
                    return;
                }

                if (game is UnityCNGame unityCNGame)
                {
                    UnityCN.SetKey(unityCNGame.Key);
                    Logger.Info($"[UnityCN] Selected Key is {unityCNGame.Key.Name} - {unityCNGame.Key.Key}");
                }

                if (!File.Exists(o.Input.FullName) && !Directory.Exists(o.Input.FullName))
                {
                    Logger.Error($"Input not found: {o.Input.FullName}");
                    Environment.ExitCode = 1;
                    return;
                }

                if (o.ProcessedList != null)
                    processedList = new ProcessedList(o.ProcessedList.FullName);

                context.Game = game;
                Logger.Flags = o.LoggerFlags.Aggregate((e, x) => e |= x);
                Logger.FileLogging = Settings.Default.enableFileLogging;
                AppPaths.LogResults();
                PluginManager.LogResults();

                TypeFlags.SetTypes(JsonConvert.DeserializeObject<Dictionary<ClassIDType, (bool, bool)>>(Settings.Default.types));

                var classTypeFilter = ParseTypeFilter(o);

                if (o.GroupAssetsType == AssetGroupOption.ByContainer)
                {
                    TypeFlags.SetType(ClassIDType.AssetBundle, true, false);
                }

                var assetsManager = context.AssetsManager;
                assetsManager.Silent = o.Silent;
                assetsManager.Game = game;
                assetsManager.SpecifyUnityVersion = o.UnityVersion;
                o.Output.Create();

                if (o.Key != default)
                {
                    MiHoYoBinData.Encrypted = true;
                    MiHoYoBinData.Key = o.Key;
                }

                if (o.AIFile != null)
                {
                    if (!ContainerNames.Any)
                    {
                        Logger.Error("--ai_file is read by the Asset Index plugin, which is turned off or was not loaded");
                        Environment.ExitCode = 1;
                        return;
                    }
                    if (ContainerNames.For(game) is { } names)
                        names.Load(o.AIFile.FullName);
                    else
                        Logger.Warning($"--ai_file isn't used for {game.Name}");
                }

                if ((o.DummyDllFolder?.FullName ?? AssemblyLoader.FindGameFolder(o.Input.FullName)) is { } dllFolder)
                {
                    context.AssemblyLoader.Load(dllFolder);
                }

                Logger.Info("Scanning for files...");
                var files = o.Input.Attributes.HasFlag(FileAttributes.Directory) ? FileSearch.All(o.Input.FullName).OrderBy(x => x.Length).ToArray() : new string[] { o.Input.FullName };
                Logger.Info($"Found {files.Length} files");

                MapBuildRequest MapRequest(bool cabMap, bool assetMap) => new MapBuildRequest
                {
                    Files = files,
                    BaseFolder = o.Input.FullName,
                    Game = game,
                    UnityVersion = o.UnityVersion,
                    OnlyExportable = Settings.Default.minimalAssetMap,
                    CabMapPath = cabMap ? CabMap.ResolvePath(o.MapName) : null,
                    BuildAssetMap = assetMap,
                    AssetMapDirectory = o.Output.FullName,
                    AssetMapName = o.MapName,
                    AssetMapTypes = o.MapType,
                    TypeFilters = classTypeFilter,
                    NameFilters = o.NameFilter,
                    ContainerFilters = o.ContainerFilter,
                    ProcessedList = processedList,
                };

                var exports = o.MapOp is MapOpType.None or MapOpType.CABMap || o.MapOp.HasFlag(MapOpType.Load);
                if (processedList != null)
                    processedList.Deferred = exports;

                // Load + CABMap builds the CABMap, CABMap alone uses the one that exists, existing scripts rely on it
                if (o.MapOp.HasFlag(MapOpType.CABMap))
                {
                    if (o.MapOp.HasFlag(MapOpType.Load))
                    {
                        BuildMaps(MapRequest(cabMap: true, assetMap: false));
                    }
                    else if (!CabMap.Load(o.MapName))
                    {
                        Environment.ExitCode = 1;
                        return;
                    }
                }
                if (o.MapOp.HasFlag(MapOpType.AssetMap))
                {
                    if (o.MapOp.HasFlag(MapOpType.Load))
                    {
                        files = AssetMapReader.FindSources(o.MapName, o.MapType, classTypeFilter, o.NameFilter, o.ContainerFilter);
                    }
                    else
                    {
                        BuildMaps(MapRequest(cabMap: false, assetMap: true));
                    }
                }
                if (o.MapOp.HasFlag(MapOpType.Both))
                {
                    BuildMaps(MapRequest(cabMap: true, assetMap: true));
                }
                if (exports)
                {
                    if (processedList != null)
                        processedList.Deferred = false;
                    ExportFiles(context, o, files, classTypeFilter, processedList);
                }
                processedList?.Complete();
            }
            catch (Exception e)
            {
                Logger.Error("Stopped by an error", e);
                Environment.ExitCode = 1;
            }
            finally
            {
                processedList?.Dispose();
            }
        }

        private static void BuildMaps(MapBuildRequest request)
        {
            if (!MapBuilder.Build(request))
                Environment.ExitCode = 1;
        }

        private static void ExportFiles(StudioContext context, Options o, string[] files, ClassIDType[] classTypeFilter, ProcessedList processedList)
        {
            var config = Settings.Default.ToExportConfig(o.GroupAssetsType);
            var scraper = config.ScrapeMonos ? new MonoStringScraper() : null;
            var exportService = new ExportService(context, () => config) { ContainerFallbackToType = true, Scraper = scraper };
            var catalogOptions = new CatalogOptions { IncludeExportableTypes = true, IncludeModelGameObjects = true, BuildScene = false };
            var index = 0;
            var exported = 0;

            foreach (var file in SplitFile.Join(files))
            {
                context.AssetsManager.Report = processedList?.ReportFor(file);
                bool hasAssets;
                try
                {
                    context.AssetsManager.LoadFiles(file);
                    hasAssets = context.AssetsManager.assetsFileList.Count > 0;
                    if (hasAssets)
                    {
                        var catalog = new CatalogBuilder(context, catalogOptions).Build(default, index);
                        // nameless assets are named after it, the numbers can't start over in each file
                        index = catalog.Rows.Select(x => x.Index + 1).Append(index).Max();
                        var rows = catalog.Rows.Where(x => (CabMap.IsLoaded || IsFrom(x, file))
                            && (o.NameFilter.IsNullOrEmpty() || o.NameFilter.Any(y => y.IsMatch(x.Name)))
                            && (classTypeFilter.IsNullOrEmpty() || classTypeFilter.Contains(x.Type))
                            && (o.ContainerFilter.IsNullOrEmpty() || o.ContainerFilter.Any(y => y.IsMatch(x.Container)))).ToList();
                        exported += exportService.ExportAssets(o.Output.FullName, rows, o.AssetExportType, openAfterExport: false);
                    }
                }
                catch (Exception e)
                {
                    processedList?.Fail(file, e);
                    throw;
                }
                processedList?.Done(file, hasAssets);
                context.AssetsManager.Clear();
            }

            exportService.WarnAboutScripts();
            Logger.Info($"Exported {exported} assets from {files.Length} files" + (exportService.Errors > 0 ? $", {exportService.Errors} failed" : string.Empty));
            scraper?.Save(CabMap.MapsDirectory);
        }

        // the files next to it that it depends on are loaded too, they are exported on their turn
        private static bool IsFrom(AssetRow row, string file) =>
            row.SourceFile == null || string.Equals(row.SourceFile.SourcePath, file, StringComparison.OrdinalIgnoreCase);

        private static ClassIDType[] ParseTypeFilter(Options o)
        {
            if (o.TypeFilter.IsNullOrEmpty())
                return Array.Empty<ClassIDType>();

            var exportTexture2D = false;
            var exportMaterial = false;
            var classTypeFilterList = new List<ClassIDType>();
            foreach (var entry in o.TypeFilter.SelectMany(x => x.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
            {
                var typeStr = entry;
                try
                {
                    var flag = TypeFlag.Both;
                    if (typeStr.Contains(':'))
                    {
                        var param = typeStr.Split(':');
                        flag = (TypeFlag)Enum.Parse(typeof(TypeFlag), param[1], true);
                        typeStr = param[0];
                    }

                    var type = (ClassIDType)Enum.Parse(typeof(ClassIDType), typeStr, true);
                    if (type == ClassIDType.Texture2D)
                        exportTexture2D = flag.HasFlag(TypeFlag.Export);
                    else if (type == ClassIDType.Material)
                        exportMaterial = flag.HasFlag(TypeFlag.Export);

                    TypeFlags.SetType(type, flag.HasFlag(TypeFlag.Parse), flag.HasFlag(TypeFlag.Export));
                    classTypeFilterList.Add(type);
                }
                catch (Exception)
                {
                    Logger.Error($"{typeStr} has invalid format, skipping...");
                }
            }

            if (ClassIDType.GameObject.CanExport() || ClassIDType.Animator.CanExport())
            {
                TypeFlags.SetType(ClassIDType.Texture2D, true, exportTexture2D);
                if (Settings.Default.exportMaterials)
                {
                    TypeFlags.SetType(ClassIDType.Material, true, exportMaterial);
                }
                if (ClassIDType.GameObject.CanExport())
                {
                    TypeFlags.SetType(ClassIDType.Animator, true, false);
                }
                else if (ClassIDType.Animator.CanExport())
                {
                    TypeFlags.SetType(ClassIDType.GameObject, true, false);
                }
            }

            return classTypeFilterList.ToArray();
        }
    }
}
