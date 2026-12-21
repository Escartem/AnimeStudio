using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Platform.Storage;

namespace AnimeStudio.GUI.Services
{
    public sealed record FileFilter(string Name, params string[] Patterns);

    public static class DialogExtensions
    {
        public static void CloseOnEscape(this Window window) => window.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape)
                return;
            e.Handled = true;
            window.Close();
        };
    }

    public sealed class DialogService
    {
        private readonly Window owner;

        public DialogService(Window owner) => this.owner = owner;

        private IStorageProvider Storage => owner.StorageProvider;

        private async Task<IStorageFolder> FolderOrNull(string path)
            => !string.IsNullOrEmpty(path) && Directory.Exists(path) ? await Storage.TryGetFolderFromPathAsync(path) : null;

        private static List<FilePickerFileType> Types(FileFilter[] filters)
            => filters.Length == 0 ? null : filters.Select(x => new FilePickerFileType(x.Name) { Patterns = x.Patterns }).ToList();

        public async Task<string> PickFolderAsync(string title = "Select folder", string initial = null)
        {
            var result = await Storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = title,
                SuggestedStartLocation = await FolderOrNull(initial),
            });
            return result.Count > 0 ? result[0].TryGetLocalPath() : null;
        }

        public async Task<string[]> PickFilesAsync(string title, bool multiple, string initial = null, params FileFilter[] filters)
        {
            var result = await Storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = multiple,
                SuggestedStartLocation = await FolderOrNull(initial),
                FileTypeFilter = Types(filters),
            });
            var paths = result.Select(x => x.TryGetLocalPath()).Where(x => x != null).ToArray();
            return paths.Length > 0 ? paths : null;
        }

        public async Task<string> PickSaveFileAsync(string title, string suggestedName, string initial, bool askToReplace, params FileFilter[] filters)
        {
            var result = await Storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = title,
                SuggestedFileName = suggestedName,
                SuggestedStartLocation = await FolderOrNull(initial),
                FileTypeChoices = Types(filters),
                // a typed name gets it before the dialog looks for a file to replace
                DefaultExtension = filters is [{ Patterns: [var pattern] }] ? Path.GetExtension(pattern).TrimStart('.') : null,
                ShowOverwritePrompt = askToReplace,
            });
            return result?.TryGetLocalPath();
        }

        public Task ShowMessageAsync(string title, string message) => ShowAsync(title, message, "OK");

        public async Task<bool> ConfirmAsync(string title, string message) => await ShowAsync(title, message, "Yes", "No") == "Yes";

        // Enter answers No
        public async Task<bool> ConfirmDeleteAsync(string title, string message) => await ShowAsync(title, message, 1, "Yes", "No") == "Yes";

        public Task<string> ChooseAsync(string title, string message, params string[] buttons) => ShowAsync(title, message, buttons);

        private Task<string> ShowAsync(string title, string message, params string[] buttons) => ShowAsync(title, message, 0, buttons);

        private async Task<string> ShowAsync(string title, string message, int defaultButton, params string[] buttons)
        {
            string result = null;
            var dialog = new Window
            {
                Title = title,
                SizeToContent = SizeToContent.WidthAndHeight,
                MaxWidth = 700,
                CanResize = false,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
            };
            var panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
            foreach (var text in buttons)
            {
                var button = new Button { Content = text, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = panel.Children.Count == defaultButton };
                button.Click += (_, _) => { result = text; dialog.Close(); };
                panel.Children.Add(button);
            }
            dialog.Content = new StackPanel
            {
                Margin = new global::Avalonia.Thickness(16),
                Spacing = 16,
                Children =
                {
                    new SelectableTextBlock { Text = message, TextWrapping = global::Avalonia.Media.TextWrapping.Wrap, MaxHeight = 500 },
                    panel,
                },
            };
            dialog.CloseOnEscape();
            dialog.Opened += (_, _) => panel.Children[defaultButton].Focus(NavigationMethod.Tab);
            await dialog.ShowDialog(owner);
            return result;
        }
    }
}
