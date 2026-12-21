using AnimeStudio.GUI.ViewModels;

namespace AnimeStudio.GUI.Views
{
    public partial class AssetIndexView : BoundView<AssetIndexViewModel>
    {
        public AssetIndexView()
        {
            InitializeComponent();
            VersionGrid.DoubleTapped += (_, _) => ViewModel?.LoadCommand.Execute(null);
        }

        protected override void Attach(AssetIndexViewModel viewModel) => viewModel.OnOpened();

        protected override void Detach(AssetIndexViewModel viewModel) { }
    }
}
