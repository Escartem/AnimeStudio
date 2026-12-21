using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Xml;
using AnimeStudio.App;

namespace AnimeStudio.CLI.Properties {
    // the defaults are in the exe, a file with the same name in the settings folder can change some
    public static class AppSettings
    {
        private const string FileName = "AnimeStudioConsole.config";

        private static readonly Dictionary<string, string> defaults = Read(typeof(AppSettings).Assembly.GetManifestResourceStream($"AnimeStudio.CLI.{FileName}"));
        private static readonly Dictionary<string, string> changed = ReadFile(Path.Combine(AppPaths.ConfigDirectory, FileName));

        public static TValue Get<TValue>(string key)
        {
            var defaultValue = defaults[key];
            var value = changed.GetValueOrDefault(key);
            if (string.IsNullOrEmpty(value))
                return Parse<TValue>(defaultValue);

            try
            {
                return Parse<TValue>(value);
            }
            catch (Exception)
            {
                Console.WriteLine($"Invalid value at \"{key}\", switching to default value [{defaultValue}] !!");
                return Parse<TValue>(defaultValue);
            }
        }

        private static TValue Parse<TValue>(string value) => (TValue)TypeDescriptor.GetConverter(typeof(TValue)).ConvertFromInvariantString(value);

        private static Dictionary<string, string> ReadFile(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    var values = Read(File.OpenRead(path));
                    foreach (var key in values.Keys)
                    {
                        if (!defaults.ContainsKey(key))
                            Console.WriteLine($"Unknown option \"{key}\" in {path}");
                    }
                    return values;
                }
            }
            catch (Exception e) when (e is XmlException or IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"Using the default options, {path} can't be read: {e.Message}");
            }
            return new();
        }

        private static Dictionary<string, string> Read(Stream stream)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { CloseInput = true, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            if (!reader.ReadToFollowing("appSettings"))
                return values;
            using var options = reader.ReadSubtree();
            while (options.ReadToFollowing("add"))
            {
                if (options.GetAttribute("key") is { } key)
                    values[key] = options.GetAttribute("value");
            }
            return values;
        }
    }

    public class Settings
    {
        private static Settings defaultInstance = new Settings();

        public static Settings Default => defaultInstance;

        public bool convertTexture => AppSettings.Get<bool>("convertTexture");
        public bool convertAudio => AppSettings.Get<bool>("convertAudio");
        public ImageFormat convertType => AppSettings.Get<ImageFormat>("convertType");
        public bool enableHDR => AppSettings.Get<bool>("enableHDR");
        public bool eulerFilter => AppSettings.Get<bool>("eulerFilter");
        public decimal filterPrecision => AppSettings.Get<decimal>("filterPrecision");
        public bool exportAllNodes => AppSettings.Get<bool>("exportAllNodes");
        public bool exportSkins => AppSettings.Get<bool>("exportSkins");
        public bool exportMaterials => AppSettings.Get<bool>("exportMaterials");
        public bool collectAnimations => AppSettings.Get<bool>("collectAnimations");
        public bool exportAnimations => AppSettings.Get<bool>("exportAnimations");
        public decimal boneSize => AppSettings.Get<decimal>("boneSize");
        public int fbxVersion => AppSettings.Get<int>("fbxVersion");
        public int fbxFormat => AppSettings.Get<int>("fbxFormat");
        public decimal scaleFactor => AppSettings.Get<decimal>("scaleFactor");
        public bool exportBlendShape => AppSettings.Get<bool>("exportBlendShape");
        public bool splitInBetweenShapes => AppSettings.Get<bool>("splitInBetweenShapes");
        public bool castToBone => AppSettings.Get<bool>("castToBone");
        public bool restoreExtensionName => AppSettings.Get<bool>("restoreExtensionName");
        public bool enableFileLogging => AppSettings.Get<bool>("enableFileLogging");
        public bool minimalAssetMap => AppSettings.Get<bool>("minimalAssetMap");
        public bool allowDuplicates => AppSettings.Get<bool>("allowDuplicates");
        public bool scrapeMonos => AppSettings.Get<bool>("scrapeMonos");
        public string types => AppSettings.Get<string>("types");
        public string texs => AppSettings.Get<string>("texs");
        public string uvs => AppSettings.Get<string>("uvs");

        public App.ExportConfig ToExportConfig(AssetGroupOption groupOption) => new()
        {
            GroupOption = groupOption,
            ConvertTexture = convertTexture,
            ConvertAudio = convertAudio,
            ImageFormat = convertType,
            EnableHDR = enableHDR,
            RestoreExtensionName = restoreExtensionName,
            AllowDuplicates = allowDuplicates,
            ScrapeMonos = scrapeMonos,
            CollectAnimations = collectAnimations,
            ExportMaterials = exportMaterials,
            Uvs = Newtonsoft.Json.JsonConvert.DeserializeObject<System.Collections.Generic.Dictionary<string, (bool, int)>>(uvs),
            Texs = Newtonsoft.Json.JsonConvert.DeserializeObject<System.Collections.Generic.Dictionary<string, int>>(texs),
            EulerFilter = eulerFilter,
            FilterPrecision = filterPrecision,
            ExportAllNodes = exportAllNodes,
            ExportSkins = exportSkins,
            ExportAnimations = exportAnimations,
            ExportBlendShape = exportBlendShape,
            SplitInBetweenShapes = splitInBetweenShapes,
            CastToBone = castToBone,
            BoneSize = boneSize,
            ScaleFactor = scaleFactor,
            FbxVersion = fbxVersion,
            FbxFormat = fbxFormat,
        };

    }
}
