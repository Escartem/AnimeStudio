using Dock.Model.Mvvm.Controls;

namespace AnimeStudio.GUI.Avalonia.ViewModels
{
    public static class ToolIds
    {
        public const string SceneHierarchy = "SceneHierarchy";
        public const string AssetList = "AssetList";
        public const string AssetClasses = "AssetClasses";
        public const string Preview = "Preview";
        public const string Dump = "Dump";
        public const string Log = "Log";
        public const string AssetBrowser = "AssetBrowser";
        public const string ExportOptions = "ExportOptions";
        public const string Game = "Game";
        public const string About = "About";
    }

    public abstract class ToolViewModel : Tool
    {
        public MainWindowViewModel Shell { get; set; }

        protected ToolViewModel(string id, string title)
        {
            Id = id;
            Title = title;
            CanClose = true;
            CanFloat = true;
            CanPin = true;
        }
    }
}
