using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Threading;
using AnimeStudio.GUI.Avalonia.ViewModels;

namespace AnimeStudio.GUI.Avalonia.Views
{
    public partial class LogView : UserControl
    {
        private bool scrollPending;

        public LogView()
        {
            InitializeComponent();
            DataContextChanged += (_, _) =>
            {
                if (DataContext is LogViewModel vm)
                    vm.Lines.CollectionChanged += OnLinesChanged;
            };
        }

        private void OnLinesChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            if (scrollPending || e.Action != NotifyCollectionChangedAction.Add)
                return;
            scrollPending = true;
            Dispatcher.UIThread.Post(() =>
            {
                scrollPending = false;
                if (DataContext is LogViewModel { AutoScroll: true } vm && vm.Lines.Count > 0)
                    LogList.ScrollIntoView(vm.Lines.Count - 1);
            }, DispatcherPriority.Background);
        }
    }
}
