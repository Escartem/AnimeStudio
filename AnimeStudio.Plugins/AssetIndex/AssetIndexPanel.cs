using System;
using System.Linq;
using System.Threading.Tasks;
using AnimeStudio;
using AnimeStudio.App;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace AssetIndex
{
    // The controls get the theme of the app. The classes (note, failed, accent) are in AnimeStudio.GUI/Styles.
    public sealed class AssetIndexPanel : UserControl
    {
        private readonly IPluginHost host;
        private readonly IndexManager manager;

        private readonly TextBlock status = new() { Classes = { "note" }, Margin = new Thickness(0), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock otherGame = new() { Classes = { "failed" }, TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock loaded = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock empty = new() { Classes = { "hint" } };
        private readonly DataGrid grid = new()
        {
            AutoGenerateColumns = false,
            IsReadOnly = true,
            CanUserSortColumns = false,
            SelectionMode = DataGridSelectionMode.Single,
        };
        private readonly Button check, loadFile, update, delete, main;
        private IndexItem lastLoaded;

        public AssetIndexPanel(IPluginHost host, IndexManager manager)
        {
            this.host = host;
            this.manager = manager;

            // fixed widths, with others the columns move when a text or the scroll bar changes
            AddColumn("Version", nameof(IndexItem.Name), 95);
            AddColumn("Known paths", nameof(IndexItem.Coverage), 95);
            AddColumn("On GitHub", nameof(IndexItem.RemoteSize), 85);
            AddColumn("On disk", nameof(IndexItem.LocalSize), 75);
            AddColumn("State", nameof(IndexItem.State), 170);
            grid.ItemsSource = manager.Items;
            grid.SelectionChanged += (_, _) => ShowButtons();
            grid.DoubleTapped += OnDoubleTapped;

            check = CreateButton("Check for updates", () => manager.CheckAsync(true));
            loadFile = CreateButton("Load from file...", manager.LoadFileAsync);
            update = CreateButton("Update", () => manager.DownloadAsync(Selected));
            delete = CreateButton("Delete", () => manager.DeleteAsync(Selected));
            main = CreateButton("Download", RunMain);
            main.Classes.Add("accent");
            main.MinWidth = 85;

            var source = new DockPanel { HorizontalSpacing = 8, Children = { check, status } };
            DockPanel.SetDock(check, Dock.Right);
            var about = new StackPanel
            {
                Margin = new Thickness(8),
                Spacing = 6,
                Children =
                {
                    new TextBlock
                    {
                        Text = "Genshin Impact files only have the hashes of the asset paths. An asset index from " + Repository.Name + " gives the Container column the paths of one version of the game.",
                        TextWrapping = TextWrapping.Wrap,
                    },
                    source,
                    otherGame,
                },
            };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { update, loadFile, delete, main } };
            var bar = new DockPanel { Margin = new Thickness(8), Children = { buttons, loaded } };
            DockPanel.SetDock(buttons, Dock.Right);
            DockPanel.SetDock(about, Dock.Top);
            DockPanel.SetDock(bar, Dock.Bottom);
            Content = new DockPanel { Children = { about, bar, new Panel { Children = { grid, empty } } } };
        }

        private IndexItem Selected => grid.SelectedItem as IndexItem;

        private void AddColumn(string title, string property, double width) =>
            grid.Columns.Add(new DataGridTextColumn { Header = title, Binding = new Binding(property), Width = new DataGridLength(width) });

        private static Button CreateButton(string text, Func<Task> click)
        {
            var button = new Button { Content = text, HorizontalContentAlignment = HorizontalAlignment.Center };
            button.Click += async (_, _) =>
            {
                try
                {
                    await click();
                }
                catch (Exception e)
                {
                    Logger.Error($"{text} failed", e);
                }
            };
            return button;
        }

        // only while it is shown, or the old view would stay in memory after a move
        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            manager.Changed += Show;
            host.GameChanged += Show;
            Show();
            _ = manager.CheckAsync(false);
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            manager.Changed -= Show;
            host.GameChanged -= Show;
        }

        private void Show()
        {
            // the loaded one when it changes, else the version of the game or the newest
            if (manager.Loaded != null && manager.Loaded != lastLoaded)
                grid.SelectedItem = manager.Loaded;
            lastLoaded = manager.Loaded;
            grid.SelectedItem ??= manager.Items.FirstOrDefault(x => host.GameVersion is { } version && x.Name.StartsWith(version + ".") && !x.Name.Contains('-'))
                ?? manager.Items.FirstOrDefault();
            status.Text = manager.Status;
            otherGame.IsVisible = !manager.Supports(host.Game);
            otherGame.Text = $"It is only used for Genshin Impact, the selected game is {host.Game.DisplayName}.";
            loaded.Text = manager.Loaded != null ? $"Loaded: {manager.Loaded.Name}" : "No asset index is loaded";
            empty.Text = manager.Items.Count > 0 ? null : manager.Status;
            check.IsEnabled = !manager.IsChecking;
            ShowButtons();
        }

        private void ShowButtons()
        {
            main.Content = Selected switch
            {
                { IsDownloading: true } => "Cancel",
                { IsDownloaded: true, IsLoaded: true } => "Unload",
                { IsDownloaded: true } => "Load",
                _ => "Download",
            };
            main.IsEnabled = Selected is { } item && (item.IsDownloaded || item.Remote != null);
            delete.IsEnabled = Selected is { DiskSize: not null, IsDownloading: false };
            update.IsVisible = Selected is { HasUpdate: true, IsDownloading: false };
        }

        private Task RunMain()
        {
            switch (Selected)
            {
                case { IsDownloading: true }:
                    Selected.Download.Cancel();
                    return Task.CompletedTask;
                case { IsLoaded: true, IsDownloaded: true }:
                    return manager.UnloadAsync();
                default:
                    return OpenAsync();
            }
        }

        private Task OpenAsync() => Selected switch
        {
            null or { IsDownloading: true } => Task.CompletedTask,
            { IsDownloaded: true } => manager.LoadAsync(Selected),
            _ => manager.DownloadAsync(Selected),
        };

        private async void OnDoubleTapped(object sender, TappedEventArgs e)
        {
            if ((e.Source as Visual)?.FindAncestorOfType<DataGridRow>(true) != null)
                await OpenAsync();
        }
    }
}
