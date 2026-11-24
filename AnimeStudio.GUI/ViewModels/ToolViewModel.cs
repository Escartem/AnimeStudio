using System;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Dock.Model.Mvvm.Controls;

namespace AnimeStudio.GUI.ViewModels
{
    public static class ToolIds
    {
        public const string SceneHierarchy = "SceneHierarchy";
        public const string NameHierarchy = "NameHierarchy";
        public const string AssetList = "AssetList";
        public const string AssetClasses = "AssetClasses";
        public const string Preview = "Preview";
        public const string Dump = "Dump";
        public const string Log = "Log";
        public const string AssetBrowser = "AssetBrowser";
        public const string ExportOptions = "ExportOptions";
        public const string Game = "Game";
        public const string UnityCNKeys = "UnityCNKeys";
        public const string Plugins = "Plugins";
        public const string About = "About";
    }

    public abstract partial class ToolViewModel : Tool
    {
        public MainWindowViewModel Shell { get; set; }

        [ObservableProperty] private string notice;

        private DispatcherTimer noticeTimer;

        protected void Close() => Shell?.Factory.Hide(Id);

        protected void ShowNotice(string text)
        {
            Notice = text;
            Shell?.Session.Status.SetStatus(text);
            noticeTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(4), DispatcherPriority.Background, (_, _) =>
            {
                noticeTimer.Stop();
                Notice = null;
            });
            noticeTimer.Stop();
            noticeTimer.Start();
        }

        protected ToolViewModel(string id, string title)
        {
            Id = id;
            Title = title;
            CanClose = true;
            CanFloat = true;
            CanDockAsDocument = false;
            CanPin = true;
        }
    }
}
