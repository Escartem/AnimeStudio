using Avalonia;
using Avalonia.Controls;

namespace AnimeStudio.GUI.Avalonia.Views
{
    // the dock can rebuild panels, subscriptions only live while attached
    public abstract class BoundView<TViewModel> : UserControl where TViewModel : class
    {
        private TViewModel attached;
        private bool isAttached;

        protected TViewModel ViewModel => DataContext as TViewModel;

        protected BoundView()
        {
            DataContextChanged += (_, _) => Rebind();
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            isAttached = true;
            Rebind();
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            isAttached = false;
            if (attached != null)
            {
                Detach(attached);
                attached = null;
            }
        }

        private void Rebind()
        {
            if (attached != null)
            {
                Detach(attached);
                attached = null;
            }
            if (isAttached && ViewModel is { } vm)
            {
                attached = vm;
                Attach(vm);
            }
        }

        protected abstract void Attach(TViewModel viewModel);
        protected abstract void Detach(TViewModel viewModel);
    }
}
