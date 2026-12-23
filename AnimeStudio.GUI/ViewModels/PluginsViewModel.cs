using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AnimeStudio.App;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AnimeStudio.GUI.ViewModels
{
    public sealed partial class PluginItem : ObservableObject
    {
        private readonly PluginInfo plugin;

        public PluginItem(PluginInfo plugin)
        {
            this.plugin = plugin;
            isEnabled = WasEnabled = plugin.IsEnabled && !plugin.IsBlocked;
        }

        public string Name => plugin.Name;
        public string Version => plugin.Version;
        public string Description => plugin.Description;
        public string FileName => plugin.FileName;
        public string Source => plugin.IsBuiltIn ? "Built in" : plugin.FileName;
        public bool IsBuiltIn => plugin.IsBuiltIn;
        public bool CanChange => !plugin.IsBlocked;
        public string Adds => plugin.Error == null ? plugin.Adds : null;
        public string Error => plugin.Error == null ? null : $"Not loaded: {plugin.Error}";

        public bool WasEnabled { get; set; }
        [ObservableProperty] private bool isEnabled;
        public bool NeedsRestart => CanChange && IsEnabled != plugin.IsEnabled;
    }

    public partial class PluginsViewModel : ToolViewModel
    {
        public IReadOnlyList<PluginItem> Plugins { get; }
        public bool HasNone => Plugins.All(x => x.IsBuiltIn);
        // they were loaded from there by older versions
        public string OldFolder { get; } = AppPaths.HasPluginsNextToExe ? Path.Combine(AppPaths.BaseDirectory, "plugins") : null;
        [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SaveCommand))] private bool isChanged;

        public PluginsViewModel() : base(ToolIds.Plugins, "Plugins")
        {
            Plugins = PluginManager.Plugins.Select(x => new PluginItem(x)).ToList();
            foreach (var plugin in Plugins)
                plugin.PropertyChanged += (_, _) => RefreshChanges();
        }

        private void RefreshChanges() => IsChanged = Plugins.Any(x => x.IsEnabled != x.WasEnabled);

        [RelayCommand(CanExecute = nameof(IsChanged))]
        private async Task Save()
        {
            if (!SaveChanges())
            {
                await Shell.Dialogs.ShowMessageAsync("Plugins", "The changes can't be saved, see the Log.");
                return;
            }
            if (!Plugins.Any(x => x.NeedsRestart))
                ShowNotice("Plugins saved, they are the ones that run now");
            else if (await Shell.Dialogs.ChooseAsync("Restart needed", "The changes are saved, AnimeStudio has to restart to use them.", "Restart now", "Later") == "Restart now")
                Shell.Restart();
            else
                ShowNotice("The plugins change at the next start");
        }

        internal bool SaveChanges()
        {
            try
            {
                PluginManager.SaveEnabled(Plugins.Where(x => x.IsEnabled && x.CanChange).Select(x => x.FileName).ToList());
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Logger.Error("Unable to save the list of disabled plugins", e);
                return false;
            }
            foreach (var plugin in Plugins)
                plugin.WasEnabled = plugin.IsEnabled;
            RefreshChanges();
            return true;
        }

        [RelayCommand]
        private void OpenOldFolder()
        {
            OpenFolder();
            AnimeStudio.App.Shell.OpenFolder(OldFolder);
        }

        [RelayCommand]
        private void OpenFolder()
        {
            Directory.CreateDirectory(PluginManager.Directory);
            AnimeStudio.App.Shell.OpenFolder(PluginManager.Directory);
        }
    }
}
