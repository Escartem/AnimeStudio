using System.Collections.Generic;

namespace AnimeStudio.GUI.Core
{
    // a split of other nodes or a tab group
    public sealed class DockLayoutState
    {
        public bool IsSplit { get; set; }
        public bool Vertical { get; set; }
        public double Proportion { get; set; } = double.NaN;
        public List<DockLayoutState> Children { get; set; } = new();
        public List<string> Tools { get; set; } = new();
        public string ActiveTool { get; set; }
    }

    public sealed class WindowState
    {
        public double Width { get; set; } = 1280;
        public double Height { get; set; } = 800;
        public bool Maximized { get; set; }
    }
}
