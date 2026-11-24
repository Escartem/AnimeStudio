using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnimeStudio.App;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AnimeStudio.GUI.ViewModels
{
    public sealed partial class PluginItem : ObservableObject
    {
        private readonly PluginInfo plugin;
        private readonly Action changed;

        public PluginItem(PluginInfo plugin, Action changed)
        {
            this.plugin = plugin;
            this.changed = changed;
            isEnabled = plugin.IsEnabled;
        }

        public string Name => plugin.Name;
        public string Version => plugin.Version;
        public string Description => plugin.Description;
        public string FileName => plugin.FileName;
        public string Adds => plugin.Error == null ? plugin.Adds : null;
        public string Error => plugin.Error == null ? null : $"Not loaded: {plugin.Error}";

        [ObservableProperty] private bool isEnabled;

        partial void OnIsEnabledChanged(bool value)
        {
            try
            {
                PluginManager.SetEnabled(plugin, value);
                changed();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Logger.Error("Unable to save the list of disabled plugins", e);
            }
        }
    }

    public partial class PluginsViewModel : ToolViewModel
    {
        public IReadOnlyList<PluginItem> Plugins { get; }
        public bool HasNone => Plugins.Count == 0;
        [ObservableProperty] private bool needsRestart;

        public PluginsViewModel() : base(ToolIds.Plugins, "Plugins")
        {
            Plugins = PluginManager.Plugins.Select(x => new PluginItem(x, () => NeedsRestart = true)).ToList();
        }

        [RelayCommand]
        private void OpenFolder()
        {
            Directory.CreateDirectory(PluginManager.Directory);
            AnimeStudio.App.Shell.OpenFolder(PluginManager.Directory);
        }
    }
}
