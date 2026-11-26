using System;
using System.Collections.Generic;
using System.IO;
using AnimeStudio.App;
using AnimeStudio.GUI.Core;
using CommunityToolkit.Mvvm.Input;

namespace AnimeStudio.GUI.ViewModels
{
    public sealed record Credit(string Project, string Author, string Url);

    public partial class AboutViewModel : ToolViewModel
    {
        // Same as the release names, like win-x64.
        private static readonly string architecture =
            (OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : OperatingSystem.IsLinux() ? "linux" : "unknown")
            + "-" + System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        // v2.0.0 (abc1234), win-x64, built on 2026-01-31
        public string Build { get; } = $"v{AppInfo.DisplayVersion}, {architecture}" + (AppInfo.BuildDate.Length > 0 ? $", built on {AppInfo.BuildDate}" : string.Empty);
        public string License { get; } = ReadText("LICENSE") ?? "MIT License";
        public string Notices { get; } = ReadText("NOTICE.md") ?? "See NOTICE.md on the project page.";

        private IReadOnlyList<Contributor> contributors;
        public IReadOnlyList<Contributor> Contributors => contributors ??= Core.Contributors.Load();

        public IReadOnlyList<Credit> Credits { get; } = new[]
        {
            new Credit("Yarik Studio", "yarik0chka", "https://github.com/yarik0chka/YarikStudio"),
            new Credit("ZZZ Studio", "Hashblen", "https://github.com/hashblen/ZZZ_Studio"),
            new Credit("Asset Studio", "Razmoth", "https://github.com/RazTools/Studio"),
            new Credit("Original Studio", "Perfare", "https://github.com/Perfare/AssetStudio"),
            new Credit("Asset Studio Mod", "aelurum", "https://github.com/aelurum/AssetStudio"),
            new Credit("HoyoToon", "hrothgar", "https://discord.gg/hoyotoon"),
        };

        public AboutViewModel(StudioSession session) : base(ToolIds.About, "About")
        {
        }

        private static string ReadText(string name)
        {
            var path = Path.Combine(AppContext.BaseDirectory, name);
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }

        [RelayCommand]
        private void Open(string url) => AnimeStudio.App.Shell.OpenUrl(url);
    }
}
