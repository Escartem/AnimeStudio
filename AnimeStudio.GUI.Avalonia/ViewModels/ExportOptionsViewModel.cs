using AnimeStudio.GUI.Core;

namespace AnimeStudio.GUI.Avalonia.ViewModels
{
    public partial class ExportOptionsViewModel : ToolViewModel
    {
        private readonly StudioSession session;

        public ExportOptionsViewModel(StudioSession session) : base(ToolIds.ExportOptions, "Export Options")
        {
            this.session = session;
        }
    }
}
