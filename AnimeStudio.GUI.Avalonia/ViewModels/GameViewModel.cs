using AnimeStudio.GUI.Core;

namespace AnimeStudio.GUI.Avalonia.ViewModels
{
    public partial class GameViewModel : ToolViewModel
    {
        private readonly StudioSession session;

        public GameViewModel(StudioSession session) : base(ToolIds.Game, "Game")
        {
            this.session = session;
        }
    }
}
