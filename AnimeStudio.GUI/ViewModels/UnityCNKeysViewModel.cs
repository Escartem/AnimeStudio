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

        [ObservableProperty] private UnityCNKeyItem selectedKey;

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
        private void Add()
        {
            var item = new UnityCNKeyItem { Id = string.Empty, Name = string.Empty, Key = string.Empty };
            Keys.Add(item);
            SelectedKey = item;
        }

        [RelayCommand]
        private void Remove()
        {
            var index = Keys.IndexOf(SelectedKey);
            if (index < 0)
                return;
            Keys.RemoveAt(index);
            SelectedKey = Keys.Count > 0 ? Keys[Math.Min(index, Keys.Count - 1)] : null;
        }

        // null when every row can be saved
        private string FindProblem()
        {
            var ids = new Dictionary<string, int>();
            for (var i = 0; i < Keys.Count; i++)
            {
                var item = Keys[i];
                var id = item.Id?.Trim();
                string problem = null;
                if (string.IsNullOrEmpty(id) || !IsValidKey(item.Key?.Trim()))
                    problem = "needs an ID and a key of 32 hexadecimal characters";
                else if (!ids.TryAdd(id, i))
                    problem = $"has the same ID as row {ids[id] + 1}";
                else if (GameManager.GetGame(id) is { } game && game is not UnityCNGame { AsksForKey: false })
                    problem = $"{id} is already the ID of {game.DisplayName}";
                if (problem == null)
                    continue;
                SelectedKey = item;
                return $"Row {i + 1}: {problem}, nothing was saved";
            }
            return null;
        }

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
            if (FindProblem() is { } problem)
            {
                ShowNotice(problem);
                return;
            }
            try
            {
                UnityCNManager.SetKeys(Keys.Select(x => new List<string> { x.Id.Trim(), x.Name ?? "", x.Key.Trim() }).ToList());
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
