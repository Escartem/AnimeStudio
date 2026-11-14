using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using AnimeStudio.GUI.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AnimeStudio.GUI.ViewModels
{
    public partial class UnityCNKeyItem : ObservableObject
    {
        [ObservableProperty] private string id;
        [ObservableProperty] private string name;
        [ObservableProperty] private string key;
    }

    public partial class UnityCNKeysViewModel : ToolViewModel
    {
        private static readonly Regex keyFormat = new("^[0-9A-Fa-f]{32}$");

        private readonly StudioSession session;

        public ObservableCollection<UnityCNKeyItem> Keys { get; } = new();

        public UnityCNKeysViewModel(StudioSession session) : base(ToolIds.UnityCNKeys, "UnityCN Keys")
        {
            this.session = session;
            Load(UnityCNManager.GetKeys());
        }

        public static bool IsValidKey(string key) => keyFormat.IsMatch(key ?? string.Empty);

        private void Load(List<List<string>> keys)
        {
            Keys.Clear();
            foreach (var key in keys)
                Keys.Add(new UnityCNKeyItem { Id = key[0], Name = key[1], Key = key[2] });
        }

        [RelayCommand]
        private void Add() => Keys.Add(new UnityCNKeyItem { Id = string.Empty, Name = string.Empty, Key = string.Empty });

        [RelayCommand]
        private void Remove(UnityCNKeyItem item) => Keys.Remove(item);

        [RelayCommand]
        private void Revert()
        {
            Load(UnityCNManager.GetKeys());
            ShowNotice("Changes discarded");
        }

        [RelayCommand]
        private void Reset()
        {
            Load(UnityCNManager.GetDefaultKeys());
            ShowNotice("Default keys loaded, Save to keep them");
        }

        [RelayCommand]
        private void Save()
        {
            var invalid = Keys.Select((x, i) => (x, i)).FirstOrDefault(r => string.IsNullOrWhiteSpace(r.x.Id) || !IsValidKey(r.x.Key));
            if (invalid.x != null)
            {
                ShowNotice($"Row {invalid.i + 1}: needs an ID and a key of 32 hexadecimal characters, nothing was saved");
                return;
            }
            try
            {
                UnityCNManager.SetKeys(Keys.Select(x => new List<string> { x.Id.Trim(), x.Name ?? "", x.Key }).ToList());
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Logger.Error("[UnityCN] Unable to save the keys", e);
                ShowNotice($"Unable to save the keys: {e.Message}");
                return;
            }
            session.ReloadGames();
            Shell.Game.Refresh();
            Logger.Info("[UnityCN] Saved keys !!");
            ShowNotice($"Saved {Keys.Count} UnityCN keys");
            Close();
        }
    }
}
