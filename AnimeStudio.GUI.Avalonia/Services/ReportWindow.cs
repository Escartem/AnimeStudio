using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace AnimeStudio.GUI.Avalonia.Services
{
    public sealed class ReportWindow : Window
    {
        public ReportWindow(string title, string header, string text, string path = null, bool quit = false)
        {
            Title = title;
            Width = 900;
            Height = 600;
            MinWidth = 400;
            MinHeight = 250;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var body = new TextBox
            {
                Text = text,
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.NoWrap,
                FontFamily = new FontFamily("Cascadia Mono,Consolas,Menlo,monospace"),
                FontSize = 12,
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(body, global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
            ScrollViewer.SetVerticalScrollBarVisibility(body, global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            buttons.Children.Add(Button("Copy", async () =>
            {
                if (Clipboard is { } clipboard)
                    await clipboard.SetTextAsync(text);
            }));
            if (path != null)
            {
                buttons.Children.Add(Button("Open folder", async () =>
                {
                    if (Path.GetDirectoryName(path) is { } directory)
                        await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(directory));
                }));
            }
            var closing = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
            if (quit)
            {
                closing.Children.Add(Button("Continue", Close));
                closing.Children.Add(Button("Quit", () =>
                {
                    ((Logger.File as FileLogger))?.Dispose();
                    Environment.Exit(1);
                }));
            }
            else
            {
                closing.Children.Add(Button("Close", Close));
            }

            var footer = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            DockPanel.SetDock(buttons, global::Avalonia.Controls.Dock.Left);
            footer.Children.Add(buttons);
            footer.Children.Add(closing);

            var top = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 0, 10) };
            if (!string.IsNullOrEmpty(header))
                top.Children.Add(new SelectableTextBlock { Text = header, TextWrapping = TextWrapping.Wrap });
            if (path != null)
                top.Children.Add(new SelectableTextBlock { Text = $"Saved to {path}", TextWrapping = TextWrapping.Wrap, Opacity = 0.7 });

            var root = new DockPanel { Margin = new Thickness(12) };
            DockPanel.SetDock(top, global::Avalonia.Controls.Dock.Top);
            DockPanel.SetDock(footer, global::Avalonia.Controls.Dock.Bottom);
            root.Children.Add(top);
            root.Children.Add(footer);
            root.Children.Add(body);
            Content = root;
        }

        private static Button Button(string text, Action click)
        {
            var button = new Button { Content = text, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
            button.Click += (_, _) => click();
            return button;
        }
    }
}
