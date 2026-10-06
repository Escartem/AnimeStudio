using AnimeStudio.GUI.Core;

namespace AnimeStudio.GUI.Avalonia.ViewModels
{
    public partial class AssetBrowserViewModel : ToolViewModel
    {
        private readonly StudioSession session;

        public AssetBrowserViewModel(StudioSession session) : base(ToolIds.AssetBrowser, "Asset Browser")
        {
            this.session = session;
        }

        public void Clear() { }
    }
}
