using System;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;
using AnimeStudio.GUI.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AnimeStudio.GUI.ViewModels
{
    public partial class GameViewModel : ToolViewModel
    {
        private static readonly (string Name, string[] Versions)[] hoyoFamilies = GameManager.Games
            .Where(x => x.Category == GameCategory.Hoyo)
            .GroupBy(x => x.Family)
            .Select(x => (x.Key, x.Select(game => game.Name).ToArray()))
            .ToArray();
        private static readonly string[][] hoyoGames = hoyoFamilies.Select(x => x.Versions).ToArray();
        private static readonly string[] hoyoNames = hoyoFamilies.Select(x => x.Name).ToArray();

        private readonly StudioSession session;
        private Game[] games = Array.Empty<Game>();

        public static IReadOnlyList<string> GameTypes { get; } = new[] { "Hoyo game", "Encrypted game (pick if unsure)", "Other" };

        [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ConfirmCommand))] private int gameKind = -1;
        [ObservableProperty] private IReadOnlyList<string> gameNames = new List<string>();
        [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ConfirmCommand))] private int gameIndex = -1;
        [ObservableProperty] private IReadOnlyList<string> versionNames = new List<string>();
        [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ConfirmCommand))] private int versionIndex = -1;
        [ObservableProperty] private bool isHoyo;
        [ObservableProperty] private bool isCustomKey;
        [ObservableProperty] private string customKey = string.Empty;
        [ObservableProperty] private string currentGame;
        [ObservableProperty] private string shortName;

        public GameViewModel(StudioSession session) : base(ToolIds.Game, "Game")
        {
            this.session = session;
        }

        public void Refresh()
        {
            var game = session.Game;
            ShortName = Describe(game);
            CurrentGame = $"Current: {ShortName}";
            if (game == null)
                return;
            for (var i = 0; i < hoyoGames.Length; i++)
            {
                var version = Array.IndexOf(hoyoGames[i], game.Name);
                if (version < 0)
                    continue;
                SetKind(0);
                GameIndex = i;
                VersionIndex = version;
                return;
            }
            SetKind(game.Category == GameCategory.Unity ? 2 : 1);
            GameIndex = Array.FindIndex(games, x => x.Name == game.Name);
        }

        // versions are only called "Live", "CBT 1"...
        private static string Describe(Game game)
        {
            if (game == null)
                return "none";
            var i = Array.FindIndex(hoyoGames, x => x.Contains(game.Name));
            return i >= 0 ? $"{hoyoNames[i]} ({game.DisplayName})" : game.DisplayName;
        }

        private void SetKind(int kind)
        {
            if (GameKind == kind)
                OnGameKindChanged(kind);
            else
                GameKind = kind;
        }

        private Game Selected => GameKind switch
        {
            0 when GameIndex >= 0 && VersionIndex >= 0 => GameManager.GetGame(hoyoGames[GameIndex][VersionIndex]),
            1 or 2 when GameIndex >= 0 && GameIndex < games.Length => games[GameIndex],
            _ => null,
        };

        partial void OnGameKindChanged(int value)
        {
            IsHoyo = value == 0;
            IsCustomKey = false;
            CustomKey = string.Empty;
            VersionNames = new List<string>();
            games = value switch
            {
                1 => GameManager.Games.Where(x => x.Category == GameCategory.Other).OrderBy(g => g.DisplayName).ToArray(),
                2 => GameManager.Games.Where(x => x.Category == GameCategory.Unity).ToArray(),
                _ => Array.Empty<Game>(),
            };
            GameNames = value == 0 ? hoyoNames : games.Select(x => x.DisplayName).ToList();
            GameIndex = -1;
        }

        partial void OnGameIndexChanged(int value)
        {
            IsCustomKey = false;
            CustomKey = string.Empty;
            if (value < 0)
                return;
            if (GameKind == 0)
            {
                VersionNames = hoyoGames[value].Select(x => GameManager.GetGame(x).DisplayName).ToList();
                VersionIndex = 0;
            }
            else if (Selected is UnityCNGame { AsksForKey: true })
            {
                IsCustomKey = true;
                CustomKey = session.Settings.LastUnityCNKey;
            }
        }

        private bool CanConfirm() => Selected != null;

        [RelayCommand(CanExecute = nameof(CanConfirm))]
        private async Task Confirm()
        {
            var game = Selected;
            if (game == null)
                return;
            if (game == session.Game && !IsCustomKey && session.AssetsManager.assetsFileList.Count > 0)
            {
                ShowNotice($"{Describe(game)} is already selected");
                Close();
                return;
            }
            if (IsCustomKey && game is UnityCNGame unityCNGame)
            {
                if (!UnityCNKeysViewModel.IsValidKey(CustomKey))
                {
                    ShowNotice("The custom key must be 32 hexadecimal characters");
                    return;
                }
                unityCNGame.Key.Key = CustomKey;
                session.Settings.LastUnityCNKey = CustomKey;
            }
            if (!await Shell.ChangeGameAsync(game))
                return;
            Refresh();
            ShowNotice($"Game set to {Describe(game)}");
            Close();
        }
    }
}
