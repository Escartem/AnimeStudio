using System;
using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using AnimeStudio.GUI.Avalonia.ViewModels;
using AnimeStudio.GUI.Avalonia.Views;

namespace AnimeStudio.GUI.Avalonia
{
    public sealed class ViewLocator : IDataTemplate
    {
        private static readonly Dictionary<Type, Func<Control>> views = new()
        {
            [typeof(SceneHierarchyViewModel)] = () => new SceneHierarchyView(),
            [typeof(AssetListViewModel)] = () => new AssetListView(),
            [typeof(AssetClassesViewModel)] = () => new AssetClassesView(),
            [typeof(PreviewViewModel)] = () => new PreviewView(),
            [typeof(DumpViewModel)] = () => new DumpView(),
            [typeof(LogViewModel)] = () => new LogView(),
            [typeof(AssetBrowserViewModel)] = () => new AssetBrowserView(),
            [typeof(ExportOptionsViewModel)] = () => new ExportOptionsView(),
            [typeof(GameViewModel)] = () => new GameView(),
            [typeof(UnityCNKeysViewModel)] = () => new UnityCNKeysView(),
            [typeof(AboutViewModel)] = () => new AboutView(),
        };

        public Control Build(object data)
        {
            if (data != null && views.TryGetValue(data.GetType(), out var factory))
                return factory();
            return new TextBlock { Text = $"No view for {data?.GetType().Name}" };
        }

        public bool Match(object data) => data is ToolViewModel;
    }
}
