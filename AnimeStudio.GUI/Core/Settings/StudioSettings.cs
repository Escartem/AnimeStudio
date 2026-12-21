using System.Collections.Generic;
using AnimeStudio.App;
using CommunityToolkit.Mvvm.ComponentModel;
using Newtonsoft.Json;

namespace AnimeStudio.GUI.Core
{
    public enum CloseSaveMode
    {
        Ask,
        Always,
        Never,
    }

    public sealed record RecentLoad(string Path, string Game);

    public sealed class StudioSettings : ObservableObject
    {
        private const string DefaultTypesJson = """{"Animation":{"Item1":true,"Item2":false},"AnimationClip":{"Item1":true,"Item2":true},"Animator":{"Item1":true,"Item2":true},"AnimatorController":{"Item1":true,"Item2":false},"AnimatorOverrideController":{"Item1":true,"Item2":false},"AssetBundle":{"Item1":true,"Item2":false},"AudioClip":{"Item1":true,"Item2":true},"Avatar":{"Item1":true,"Item2":false},"Font":{"Item1":true,"Item2":true},"GameObject":{"Item1":true,"Item2":false},"IndexObject":{"Item1":true,"Item2":false},"Material":{"Item1":true,"Item2":true},"Mesh":{"Item1":true,"Item2":true},"MeshFilter":{"Item1":true,"Item2":false},"MeshRenderer":{"Item1":true,"Item2":false},"MiHoYoBinData":{"Item1":true,"Item2":true},"MonoBehaviour":{"Item1":true,"Item2":true},"MonoScript":{"Item1":true,"Item2":false},"MovieTexture":{"Item1":true,"Item2":true},"PlayerSettings":{"Item1":true,"Item2":false},"RectTransform":{"Item1":true,"Item2":false},"Shader":{"Item1":true,"Item2":true},"SkinnedMeshRenderer":{"Item1":true,"Item2":false},"Sprite":{"Item1":true,"Item2":true},"SpriteAtlas":{"Item1":true,"Item2":false},"TextAsset":{"Item1":true,"Item2":true},"Texture2D":{"Item1":true,"Item2":true},"Transform":{"Item1":true,"Item2":false},"VideoClip":{"Item1":true,"Item2":true},"ResourceManager":{"Item1":true,"Item2":false},"NapAssetBundleIndexAsset":{"Item1":true,"Item2":true}}""";
        private const string DefaultUvsJson = """{"UV0":{"Item1":true,"Item2":0},"UV1":{"Item1":true,"Item2":1},"UV2":{"Item1":false,"Item2":0},"UV3":{"Item1":false,"Item2":0},"UV4":{"Item1":false,"Item2":0},"UV5":{"Item1":false,"Item2":0},"UV6":{"Item1":false,"Item2":0},"UV7":{"Item1":false,"Item2":0}}""";

        // View
        public bool DisplayAll { get; set => SetProperty(ref field, value); }
        public bool EnablePreview { get; set => SetProperty(ref field, value); } = true;
        public bool DisplayInfo { get; set => SetProperty(ref field, value); } = true;
        public bool EnableModelPreview { get; set => SetProperty(ref field, value); }
        public bool ModelsOnly { get; set => SetProperty(ref field, value); }
        public string Theme { get; set => SetProperty(ref field, value); } = Theming.ThemeManager.SystemId;
        public bool FloatingPanelsOnTop { get; set => SetProperty(ref field, value); } = true;
        public DockLayoutState DockLayout { get; set; }
        public WindowState Window { get; set; } = new();
        public Controls.PreviewBackground PreviewBackdrop { get; set; }
        public double AudioVolume { get; set; } = 8;
        public bool AudioLoop { get; set; }

        // Debug
        public bool EnableConsole { get; set => SetProperty(ref field, value); }
        public bool EnableFileLogging { get; set => SetProperty(ref field, value); } = true;
        public bool ShowErrorMessages { get; set => SetProperty(ref field, value); } = true;
        public LoggerEvent LoggerEvents { get; set => SetProperty(ref field, value); } = LoggerEvent.Debug | LoggerEvent.Info | LoggerEvent.Warning | LoggerEvent.Error;

        // Loading
        public string Game { get; set; } = GameManager.Default.Name;
        // position in the game list, in settings saved before games had IDs
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? SelectedGame
        {
            get => null;
            set
            {
                if (value is { } index && index >= 0 && index < GameManager.Games.Count)
                    Game = GameManager.Games[index].Name;
            }
        }
        public Dictionary<string, string> GameVersions { get; set; } = new();
        public string LastUnityCNKey { get; set; } = string.Empty;
        // empty as long as they are the default ones, updates can add some. The CLI reads them too.
        public List<UnityCNKey> UnityCNKeys { get; set => SetProperty(ref field, value); } = new();
        public List<RecentLoad> RecentLoads { get; set; } = new();
        public bool ResolveDependencies { get; set => SetProperty(ref field, value); } = true;
        public bool SkipContainer { get; set => SetProperty(ref field, value); }
        public bool UseBundleContainerName { get; set => SetProperty(ref field, value); }
        public string AssemblyFolder { get; set; }
        public bool FindGameAssemblies { get; set => SetProperty(ref field, value); } = true;
        public MemoryStrategy MemoryStrategy { get; set => SetProperty(ref field, value); } = MemoryStrategy.Balanced;
        public string CacheFolder { get; set => SetProperty(ref field, value); } = string.Empty;
        public Dictionary<string, string> GameStates { get; set; } = new();
        public string StatesFolder { get; set; }
        public bool RestoreState { get; set => SetProperty(ref field, value); } = true;
        public bool AutoSaveState { get; set => SetProperty(ref field, value); }
        public CloseSaveMode CloseSave { get; set => SetProperty(ref field, value); } = CloseSaveMode.Ask;
        public bool HidePlatformWarning { get; set; }
        public Dictionary<ClassIDType, (bool Parse, bool Export)> Types { get; set => SetProperty(ref field, value); } = DefaultTypes();

        // Export
        public bool OpenAfterExport { get; set => SetProperty(ref field, value); } = true;
        public AssetGroupOption AssetGroupOption { get; set => SetProperty(ref field, value); } = AssetGroupOption.ByType;
        public bool RestoreExtensionName { get; set => SetProperty(ref field, value); } = true;
        public bool AllowDuplicates { get; set => SetProperty(ref field, value); }
        public bool ConvertTexture { get; set => SetProperty(ref field, value); } = true;
        public bool EnableHDR { get; set => SetProperty(ref field, value); }
        public ImageFormat ConvertType { get; set => SetProperty(ref field, value); } = ImageFormat.Png;
        public bool ConvertAudio { get; set => SetProperty(ref field, value); } = true;
        public bool Encrypted { get; set => SetProperty(ref field, value); } = true;
        public byte Key { get; set => SetProperty(ref field, value); } = 147;

        // FBX
        public bool EulerFilter { get; set => SetProperty(ref field, value); } = true;
        public decimal FilterPrecision { get; set => SetProperty(ref field, value); } = 0.25m;
        public bool ExportAllNodes { get; set => SetProperty(ref field, value); } = true;
        public bool ExportSkins { get; set => SetProperty(ref field, value); } = true;
        public bool ExportAnimations { get; set => SetProperty(ref field, value); } = true;
        public bool ExportBlendShape { get; set => SetProperty(ref field, value); } = true;
        public bool SplitInBetweenShapes { get; set => SetProperty(ref field, value); } = true;
        public bool CastToBone { get; set => SetProperty(ref field, value); }
        public decimal BoneSize { get; set => SetProperty(ref field, value); } = 10;
        public decimal ScaleFactor { get; set => SetProperty(ref field, value); } = 1;
        public int FbxVersion { get; set => SetProperty(ref field, value); } = 3;
        public int FbxFormat { get; set => SetProperty(ref field, value); }
        public bool LegacyFbxExporter { get; set => SetProperty(ref field, value); }
        public bool CollectAnimations { get; set => SetProperty(ref field, value); } = true;
        public bool ExportMaterials { get; set => SetProperty(ref field, value); }
        public Dictionary<string, (bool Enabled, int Type)> Uvs { get; set => SetProperty(ref field, value); } = DefaultUvs();
        public Dictionary<string, int> Texs { get; set => SetProperty(ref field, value); } = new();

        // Maps
        public bool BuildCabMap { get; set; } = true;
        public ExportListType AssetMapType { get; set; } = ExportListType.MessagePack;
        public bool MinimalAssetMap { get; set => SetProperty(ref field, value); } = true;
        // name in the Maps folder, or a full path
        public string SelectedCABMap { get; set; } = string.Empty;
        public List<string> RecentCABMaps { get; set; } = new();

        public static Dictionary<ClassIDType, (bool, bool)> DefaultTypes() => JsonConvert.DeserializeObject<Dictionary<ClassIDType, (bool, bool)>>(DefaultTypesJson);
        public static Dictionary<string, (bool, int)> DefaultUvs() => JsonConvert.DeserializeObject<Dictionary<string, (bool, int)>>(DefaultUvsJson);

        public ExportConfig ToExportConfig() => new()
        {
            GroupOption = AssetGroupOption,
            OpenAfterExport = OpenAfterExport,
            ConvertTexture = ConvertTexture,
            EnableHDR = EnableHDR,
            ImageFormat = ConvertType,
            ConvertAudio = ConvertAudio,
            RestoreExtensionName = RestoreExtensionName,
            AllowDuplicates = AllowDuplicates,
            CollectAnimations = CollectAnimations,
            ExportMaterials = ExportMaterials,
            Uvs = new Dictionary<string, (bool, int)>(Uvs),
            Texs = new Dictionary<string, int>(Texs),
            EulerFilter = EulerFilter,
            FilterPrecision = FilterPrecision,
            ExportAllNodes = ExportAllNodes,
            ExportSkins = ExportSkins,
            ExportAnimations = ExportAnimations,
            ExportBlendShape = ExportBlendShape,
            SplitInBetweenShapes = SplitInBetweenShapes,
            CastToBone = CastToBone,
            BoneSize = BoneSize,
            ScaleFactor = ScaleFactor,
            FbxVersion = FbxVersion,
            FbxFormat = FbxFormat,
            LegacyFbxExporter = LegacyFbxExporter,
        };

        public CatalogOptions ToCatalogOptions() => new()
        {
            DisplayAll = DisplayAll,
            SkipContainer = SkipContainer,
            UseBundleContainerName = UseBundleContainerName,
        };

        public void ApplyToCore()
        {
            TypeFlags.SetTypes(Types);
            MiHoYoBinData.Encrypted = Encrypted;
            MiHoYoBinData.Key = Key;
        }
    }
}
