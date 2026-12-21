using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using AnimeStudio.App;
using AnimeStudio.GUI.Core;
using AnimeStudio.GUI.Core.Theming;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.GUI.ViewModels
{
    // in the order of the tabs
    public enum SettingsTab
    {
        Export,
        Loading,
        Sessions,
        Interface,
        UnityCNKeys,
        Debug,
    }

    public partial class LoggerEventOption : ObservableObject
    {
        public LoggerEvent Event { get; init; }
        public string Name => Event.ToString();
        [ObservableProperty] private bool isChecked;
    }

    public sealed record ThemeEntry(string Id, string Name);

    // every tab edits the draft, Apply copies it to the settings
    public partial class SettingsViewModel : ToolViewModel
    {
        private static readonly Dictionary<SettingsTab, string[]> edited = new()
        {
            [SettingsTab.Export] = new[]
            {
                nameof(StudioSettings.Types), nameof(StudioSettings.OpenAfterExport), nameof(StudioSettings.AssetGroupOption), nameof(StudioSettings.RestoreExtensionName),
                nameof(StudioSettings.AllowDuplicates), nameof(StudioSettings.ConvertTexture), nameof(StudioSettings.EnableHDR), nameof(StudioSettings.ConvertType),
                nameof(StudioSettings.ConvertAudio), nameof(StudioSettings.Encrypted), nameof(StudioSettings.Key), nameof(StudioSettings.MinimalAssetMap),
                nameof(StudioSettings.EulerFilter), nameof(StudioSettings.FilterPrecision), nameof(StudioSettings.ExportAllNodes), nameof(StudioSettings.ExportSkins),
                nameof(StudioSettings.ExportAnimations), nameof(StudioSettings.ExportBlendShape), nameof(StudioSettings.SplitInBetweenShapes), nameof(StudioSettings.CastToBone),
                nameof(StudioSettings.BoneSize), nameof(StudioSettings.ScaleFactor), nameof(StudioSettings.FbxVersion), nameof(StudioSettings.FbxFormat),
                nameof(StudioSettings.LegacyFbxExporter), nameof(StudioSettings.CollectAnimations), nameof(StudioSettings.ExportMaterials), nameof(StudioSettings.Uvs),
                nameof(StudioSettings.Texs),
            },
            [SettingsTab.Loading] = new[]
            {
                nameof(StudioSettings.ResolveDependencies), nameof(StudioSettings.FindGameAssemblies), nameof(StudioSettings.UseBundleContainerName), nameof(StudioSettings.SkipContainer),
                nameof(StudioSettings.MemoryStrategy), nameof(StudioSettings.CacheFolder),
            },
            [SettingsTab.Sessions] = new[]
            {
                nameof(StudioSettings.RestoreState), nameof(StudioSettings.AutoSaveState), nameof(StudioSettings.CloseSave),
            },
            [SettingsTab.Interface] = new[]
            {
                nameof(StudioSettings.Theme), nameof(StudioSettings.FloatingPanelsOnTop), nameof(StudioSettings.ShowErrorMessages), nameof(StudioSettings.EnablePreview),
                nameof(StudioSettings.EnableModelPreview), nameof(StudioSettings.DisplayInfo), nameof(StudioSettings.DisplayAll), nameof(StudioSettings.ModelsOnly),
            },
            [SettingsTab.UnityCNKeys] = new[]
            {
                nameof(StudioSettings.UnityCNKeys),
            },
            [SettingsTab.Debug] = new[]
            {
                nameof(StudioSettings.EnableFileLogging), nameof(StudioSettings.EnableConsole), nameof(StudioSettings.LoggerEvents),
            },
        };

        private readonly StudioSession session;

        public StudioSettings Draft { get; }
        public ExportOptionsViewModel Export { get; }
        public UnityCNKeysViewModel UnityCNKeys { get; }
        public ObservableCollection<LoggerEventOption> LoggerEvents { get; } = new();
        public ObservableCollection<ThemeEntry> Themes { get; } = new();
        public bool IsWindows => OperatingSystem.IsWindows();

        [ObservableProperty] private int selectedTab;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Message))]
        [NotifyCanExecuteChangedFor(nameof(ApplyCommand)), NotifyCanExecuteChangedFor(nameof(RevertCommand))]
        private bool isChanged;

        private string pending;

        public string Message => Notice ?? pending;

        public SettingsViewModel(StudioSession session) : base(ToolIds.Settings, "Settings")
        {
            this.session = session;
            Draft = SettingsStore.Clone(session.Settings);
            foreach (var loggerEvent in Enum.GetValues<LoggerEvent>()[1..^1])
            {
                var option = new LoggerEventOption { Event = loggerEvent, IsChecked = Draft.LoggerEvents.HasFlag(loggerEvent) };
                option.PropertyChanged += (_, _) => Draft.LoggerEvents = option.IsChecked ? Draft.LoggerEvents | option.Event : Draft.LoggerEvents & ~option.Event;
                LoggerEvents.Add(option);
            }
            RefreshThemes();
            Export = new ExportOptionsViewModel(Draft);
            UnityCNKeys = new UnityCNKeysViewModel(session, Draft);
            Draft.PropertyChanged += (_, e) => OnDraftChanged(e.PropertyName);
            PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(Notice))
                    OnPropertyChanged(nameof(Message));
            };
        }

        private static object Value(StudioSettings settings, string name) => typeof(StudioSettings).GetProperty(name).GetValue(settings);

        private static bool AreSame(object a, object b)
            => Equals(a, b) || a is IEnumerable and not string && JToken.DeepEquals(JToken.FromObject(a), JToken.FromObject(b));

        private IEnumerable<string> ChangesOf(SettingsTab tab) => edited[tab].Where(x => !AreSame(Value(Draft, x), Value(session.Settings, x)));

        private static void Copy(StudioSettings from, StudioSettings to, IEnumerable<string> names)
        {
            var copy = SettingsStore.Clone(from);
            foreach (var name in names.ToList())
                typeof(StudioSettings).GetProperty(name).SetValue(to, Value(copy, name));
        }

        private void OnDraftChanged(string name)
        {
            switch (name)
            {
                case nameof(StudioSettings.MemoryStrategy):
                    OnPropertyChanged(nameof(MemoryRam));
                    OnPropertyChanged(nameof(MemoryBalanced));
                    OnPropertyChanged(nameof(MemoryDisk));
                    break;
                case nameof(StudioSettings.CacheFolder):
                    OnPropertyChanged(nameof(CacheFolder));
                    UseDefaultCacheFolderCommand.NotifyCanExecuteChanged();
                    break;
                case nameof(StudioSettings.CloseSave):
                    OnPropertyChanged(nameof(CloseSaveAsk));
                    OnPropertyChanged(nameof(CloseSaveAlways));
                    OnPropertyChanged(nameof(CloseSaveNever));
                    break;
                case nameof(StudioSettings.LoggerEvents):
                    foreach (var option in LoggerEvents)
                        option.IsChecked = Draft.LoggerEvents.HasFlag(option.Event);
                    break;
                case nameof(StudioSettings.Theme):
                    OnPropertyChanged(nameof(SelectedTheme));
                    break;
            }
            RefreshChanges();
        }

        private void RefreshChanges()
        {
            var tabs = edited.Keys.Where(x => ChangesOf(x).Any()).Select(TabName).ToList();
            pending = tabs.Count == 0 ? null : $"Not applied yet: {string.Join(", ", tabs)}";
            if (tabs.Count > 0)
                Notice = null;
            IsChanged = tabs.Count > 0;
            OnPropertyChanged(nameof(Message));
        }

        private static string TabName(SettingsTab tab) => tab == SettingsTab.UnityCNKeys ? "UnityCN Keys" : tab.ToString();

        internal void Sync(string name)
        {
            if (edited.Values.Any(x => x.Contains(name)))
                Copy(session.Settings, Draft, new[] { name });
        }

        [RelayCommand(CanExecute = nameof(IsChanged))]
        internal void Apply()
        {
            var changes = edited.Keys.SelectMany(ChangesOf).ToList();
            Copy(Draft, session.Settings, changes);
            var saved = Shell.OnSettingsChanged(changes);
            RefreshChanges();
            ShowNotice(saved ? "Settings applied" : "Settings applied, but they can't be saved, see the Log");
        }

        [RelayCommand(CanExecute = nameof(IsChanged))]
        internal void Revert()
        {
            Copy(session.Settings, Draft, edited.Keys.SelectMany(ChangesOf));
            UnityCNKeys.Load();
            ShowNotice("Changes discarded");
        }

        [RelayCommand]
        private void Reset()
        {
            var tab = (SettingsTab)SelectedTab;
            var defaults = new StudioSettings();
            var wasDefault = edited[tab].All(x => AreSame(Value(Draft, x), Value(defaults, x)));
            Copy(defaults, Draft, edited[tab]);
            if (tab == SettingsTab.UnityCNKeys)
                UnityCNKeys.Load();
            if (wasDefault)
                ShowNotice($"{TabName(tab)} already has its default values");
            else if (!IsChanged)
                ShowNotice("Default values restored");
        }

        public bool MemoryRam { get => Draft.MemoryStrategy == MemoryStrategy.Ram; set { if (value) Draft.MemoryStrategy = MemoryStrategy.Ram; } }
        public bool MemoryBalanced { get => Draft.MemoryStrategy == MemoryStrategy.Balanced; set { if (value) Draft.MemoryStrategy = MemoryStrategy.Balanced; } }
        public bool MemoryDisk { get => Draft.MemoryStrategy == MemoryStrategy.Disk; set { if (value) Draft.MemoryStrategy = MemoryStrategy.Disk; } }

        public bool CloseSaveAsk { get => Draft.CloseSave == CloseSaveMode.Ask; set { if (value) Draft.CloseSave = CloseSaveMode.Ask; } }
        public bool CloseSaveAlways { get => Draft.CloseSave == CloseSaveMode.Always; set { if (value) Draft.CloseSave = CloseSaveMode.Always; } }
        public bool CloseSaveNever { get => Draft.CloseSave == CloseSaveMode.Never; set { if (value) Draft.CloseSave = CloseSaveMode.Never; } }

        private bool HasCacheFolder => !string.IsNullOrEmpty(Draft.CacheFolder);
        public string CacheFolder => HasCacheFolder ? Draft.CacheFolder : AppPaths.CacheDirectory;

        [RelayCommand]
        private async Task ChangeCacheFolder()
        {
            if (await Shell.Dialogs.PickFolderAsync("Select the cache folder", CacheFolder) is not { } folder)
                return;
            if (AppPaths.CanWrite(folder))
                Draft.CacheFolder = folder;
            else
                await Shell.Dialogs.ShowMessageAsync("Cache folder", $"Nothing can be written to {folder}");
        }

        [RelayCommand(CanExecute = nameof(HasCacheFolder))]
        private void UseDefaultCacheFolder() => Draft.CacheFolder = string.Empty;

        [RelayCommand]
        private void OpenCacheFolder() => StudioSession.OpenCacheDirectory();

        public string DataFolder => AppPaths.ConfigDirectory;

        [RelayCommand]
        private void OpenDataFolder() => AnimeStudio.App.Shell.OpenFolder(DataFolder);

        [RelayCommand]
        private void ClearConsole()
        {
            if (session.Settings.EnableConsole)
                Console.Clear();
        }

        public ThemeEntry SelectedTheme
        {
            get => Themes.FirstOrDefault(x => string.Equals(x.Id, ThemeManager.Find(Draft.Theme)?.Id, StringComparison.OrdinalIgnoreCase)) ?? Themes[0];
            set
            {
                // null while the list is filled again
                if (value != null && value != SelectedTheme)
                    Draft.Theme = value.Id;
            }
        }

        [RelayCommand]
        private void OpenThemesFolder()
        {
            try
            {
                ThemeManager.WriteExamples();
                AnimeStudio.App.Shell.OpenFolder(ThemeManager.ThemesDirectory);
            }
            catch (Exception e)
            {
                Logger.Error($"Unable to open the themes folder {ThemeManager.ThemesDirectory}: {e.Message}");
            }
        }

        [RelayCommand]
        private void ReloadThemes()
        {
            ThemeManager.Load();
            ThemeManager.Apply(session.Settings.Theme);
            RefreshThemes();
            ShowNotice($"{ThemeManager.Themes.Count} themes loaded");
        }

        private void RefreshThemes()
        {
            Themes.Clear();
            Themes.Add(new ThemeEntry(ThemeManager.SystemId, "System"));
            // the name of the file when a copy still has the name of the original
            foreach (var theme in ThemeManager.Themes)
                Themes.Add(new ThemeEntry(theme.Id, !theme.BuiltIn && ThemeManager.Themes.Any(x => x != theme && x.Name == theme.Name) ? theme.Id : theme.Name));
            OnPropertyChanged(nameof(SelectedTheme));
        }
    }
}
