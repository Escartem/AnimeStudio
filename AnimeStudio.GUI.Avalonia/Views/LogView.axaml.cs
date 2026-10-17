using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using AnimeStudio.GUI.Avalonia.ViewModels;

namespace AnimeStudio.GUI.Avalonia.Views
{
    public partial class LogView : BoundView<LogViewModel>
    {
        private bool scrollPending;

        public LogView()
        {
            InitializeComponent();
            LogList.AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Tunnel);
        }

        protected override void Attach(LogViewModel vm) => vm.Lines.CollectionChanged += OnLinesChanged;
        protected override void Detach(LogViewModel vm) => vm.Lines.CollectionChanged -= OnLinesChanged;

        private void OnLinesChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            if (scrollPending || e.Action != NotifyCollectionChangedAction.Add)
                return;
            scrollPending = true;
            Dispatcher.UIThread.Post(() =>
            {
                scrollPending = false;
                if (ViewModel is { AutoScroll: true } vm && vm.Lines.Count > 0)
                    LogList.ScrollIntoView(vm.Lines.Count - 1);
            }, DispatcherPriority.Background);
        }

        private void OnListKeyDown(object sender, KeyEventArgs e)
        {
            var command = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
            if (command && e.Key == Key.C)
            {
                CopySelected();
                e.Handled = true;
            }
            else if (command && e.Key == Key.A)
            {
                LogList.SelectAll();
                e.Handled = true;
            }
        }

        private void OnCopy(object sender, RoutedEventArgs e) => CopySelected();

        private void OnCopyAll(object sender, RoutedEventArgs e)
        {
            if (ViewModel is { } vm)
                Copy(vm.Lines);
        }

        private void OnSelectAll(object sender, RoutedEventArgs e) => LogList.SelectAll();

        // the selection is in click order
        private void CopySelected()
        {
            if (ViewModel is not { } vm || LogList.SelectedItems is not { Count: > 0 } selected)
                return;
            var set = selected.OfType<LogLine>().ToHashSet();
            Copy(vm.Lines.Where(set.Contains));
        }

        private async void Copy(IEnumerable<LogLine> lines)
        {
            var text = string.Join(System.Environment.NewLine, lines.Select(x => $"{x.Time} [{x.Level}] {x.Message}"));
            if (text.Length > 0 && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
                await clipboard.SetTextAsync(text);
        }
    }
}
