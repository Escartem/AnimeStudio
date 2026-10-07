using System.Collections.Specialized;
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
    }
}
