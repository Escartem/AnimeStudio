using System;
using System.IO;
using AnimeStudio.App;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace AnimeStudio.GUI.Core
{
    public static class SettingsStore
    {
        private static readonly JsonSerializerSettings jsonSettings = new()
        {
            Formatting = Formatting.Indented,
            ObjectCreationHandling = ObjectCreationHandling.Replace,
            Converters = { new StringEnumConverter() },
        };

        public static StudioSettings Load()
        {
            var path = AppPaths.SettingsFile;
            if (File.Exists(path))
            {
                try
                {
                    return JsonConvert.DeserializeObject<StudioSettings>(File.ReadAllText(path), jsonSettings) ?? new StudioSettings();
                }
                catch (Exception e)
                {
                    Logger.Warning($"Settings file is invalid, using defaults. A copy is kept as {path}.bak : {e.Message}");
                    KeepCopy(path);
                    return new StudioSettings();
                }
            }

            var imported = LegacySettingsImporter.TryImport();
            if (imported != null)
            {
                Save(imported);
                return imported;
            }
            return new StudioSettings();
        }

        private static void KeepCopy(string path)
        {
            try
            {
                File.Copy(path, path + ".bak", true);
            }
            catch (Exception e)
            {
                Logger.Warning($"Unable to copy the settings file : {e.Message}");
            }
        }

        public static bool Save(StudioSettings settings)
        {
            try
            {
                var path = AppPaths.SettingsFile;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var temp = path + ".tmp";
                File.WriteAllText(temp, JsonConvert.SerializeObject(settings, jsonSettings));
                File.Move(temp, path, true);
                return true;
            }
            catch (Exception e)
            {
                Logger.Warning($"Unable to save settings : {e.Message}");
                return false;
            }
        }

        public static StudioSettings Clone(StudioSettings settings)
            => JsonConvert.DeserializeObject<StudioSettings>(JsonConvert.SerializeObject(settings, jsonSettings), jsonSettings);
    }
}
