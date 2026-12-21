using System;
using System.Collections.ObjectModel;
using System.Linq;
using AnimeStudio.GUI.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AnimeStudio.GUI.ViewModels
{
    public partial class UnityCNKeyItem : ObservableObject
    {
        [ObservableProperty] private string id = string.Empty;
        [ObservableProperty] private string name = string.Empty;
        [ObservableProperty] private string key = string.Empty;

        // the ID of its game, stays when the row is edited and can't be used anymore
        public string GameId { get; set; }

        public UnityCNKey Value => new(Id?.Trim() ?? "", Name?.Trim() ?? "", Key?.Trim() ?? "");
    }

    public partial class UnityCNKeysViewModel : ObservableObject
    {
        private readonly StudioSession session;
        private readonly StudioSettings draft;

        [ObservableProperty] private ObservableCollection<UnityCNKeyItem> keys = new();
        [ObservableProperty] private UnityCNKeyItem selectedKey;
        [ObservableProperty] private string problem;

        public UnityCNKeysViewModel(StudioSession session, StudioSettings draft)
        {
            this.session = session;
            this.draft = draft;
            Load();
        }

        internal void Load()
        {
            // a grid doesn't scroll to new rows any more after its list was cleared
            Keys = new();
            foreach (var key in draft.UnityCNKeys.Count > 0 ? draft.UnityCNKeys : UnityCNManager.DefaultKeys)
                Append(new UnityCNKeyItem { Id = key.Id, Name = key.Name, Key = key.Key, GameId = key.Id });
            Problem = FindProblem();
        }

        private void Append(UnityCNKeyItem item)
        {
            item.PropertyChanged += (_, _) => Update();
            Keys.Add(item);
        }

        [RelayCommand]
        private void Add()
        {
            var item = new UnityCNKeyItem();
            Append(item);
            SelectedKey = item;
        }

        [RelayCommand]
        private void Remove()
        {
            var index = Keys.IndexOf(SelectedKey);
            if (index < 0)
                return;
            Keys.RemoveAt(index);
            Update();
            if (Keys.Count == 0)
                Load();
            SelectedKey = Keys[Math.Min(index, Keys.Count - 1)];
        }

        private void Update()
        {
            var keys = Keys.Select(x => x.Value).Where(x => x != new UnityCNKey("", "", "")).ToList();
            draft.UnityCNKeys = keys.SequenceEqual(UnityCNManager.DefaultKeys) ? new() : keys;
            Problem = FindProblem();
        }

        internal void Apply()
        {
            var game = session.Game.Name;
            if (Keys.FirstOrDefault(x => x.GameId == game) is { } current && ProblemOf(current) == null)
                game = current.Value.Id;
            session.SetUnityCNKeys(game);
            foreach (var item in Keys)
            {
                if (ProblemOf(item) == null)
                    item.GameId = item.Value.Id;
            }
            Problem = FindProblem();
        }

        private string FindProblem()
        {
            for (var i = 0; i < Keys.Count; i++)
            {
                if (ProblemOf(Keys[i]) is { } text)
                    return $"Row {i + 1} can't be used, {text}";
            }
            return null;
        }

        private string ProblemOf(UnityCNKeyItem item)
        {
            var key = item.Value;
            if (key.Id.Length == 0)
                return "it needs an ID";
            if (!UnityCNKey.IsKey(key.Key))
                return "its key must be 32 hexadecimal characters";
            var first = Keys.First(x => x.Value.Id == key.Id);
            if (first != item)
                return $"it has the same ID as row {Keys.IndexOf(first) + 1}";
            if (GameManager.GetGame(key.Id) is { } game && game is not UnityCNGame { AsksForKey: false })
                return $"{key.Id} is already the ID of {game.DisplayName}";
            return null;
        }
    }
}
