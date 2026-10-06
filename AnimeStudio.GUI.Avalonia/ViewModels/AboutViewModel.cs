using AnimeStudio.GUI.Core;

namespace AnimeStudio.GUI.Avalonia.ViewModels
{
    public partial class AboutViewModel : ToolViewModel
    {
        private readonly StudioSession session;

        public AboutViewModel(StudioSession session) : base(ToolIds.About, "About")
        {
            this.session = session;
        }
    }
}
