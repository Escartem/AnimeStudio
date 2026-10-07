using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AnimeStudio.App;
using AnimeStudio.GUI.Avalonia.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AnimeStudio.GUI.Avalonia.ViewModels
{
    public enum ExportScope
    {
        All,
        Selected,
        Filtered
    }


    public partial class MainWindowViewModel
    {
        [ObservableProperty] private bool modelsIncludeAnimationClips;
        [ObservableProperty] private bool modelsMerge;

        private IReadOnlyList<AssetRow> GetAssets(ExportScope scope) => scope switch
        {
            ExportScope.Selected => AssetList.SelectedRows.ToList(),
            ExportScope.Filtered => AssetList.VisibleRows.ToList(),
            _ => Session.Catalog.Rows,
        };

        private IReadOnlyList<AssetRow> SelectedClips(bool include)
        {
            if (!include)
                return null;
            var clips = AssetList.SelectedRows.Where(x => x.Type == ClassIDType.AnimationClip).ToList();
            return clips.Count > 0 ? clips : null;
        }

        // "Selected|Raw", "All|List"...
        [RelayCommand]
        private async Task Export(string spec)
        {
            var parts = spec.Split('|');
            var scope = Enum.Parse<ExportScope>(parts[0]);
            ExportType? type = parts[1] == "List" ? null : Enum.Parse<ExportType>(parts[1]);
            if (Session.Catalog.Rows.Count == 0)
            {
                Session.Status.SetStatus("No exportable assets loaded");
                return;
            }
            var folder = await PickSaveFolderAsync();
            if (folder == null)
                return;
            var assets = GetAssets(scope);
            if (type is { } exportType)
                await Session.Exports.ExportAssetsAsync(folder, assets, exportType, Session.BeginOperation());
            else
                await Session.Exports.ExportAssetListAsync(folder, assets, Session.BeginOperation());
        }

        [RelayCommand]
        private Task ExportSelectedConvert() => Export("Selected|Convert");

        [RelayCommand]
        private async Task ExportAnimator()
        {
            var selected = AssetList.SelectedRows;
            var animator = selected.LastOrDefault(x => x.Type == ClassIDType.Animator);
            if (animator == null)
                return;
            var folder = await PickSaveFolderAsync();
            if (folder == null)
                return;
            var clips = selected.Where(x => x.Type == ClassIDType.AnimationClip).ToList();
            await Session.Exports.ExportAnimatorAsync(animator, clips, Path.Combine(folder, "Animator") + Path.DirectorySeparatorChar, Session.BeginOperation());
        }

        [RelayCommand]
        private async Task ExportAllObjects()
        {
            var scene = Session.Catalog.Scene;
            if (scene.Roots.Count == 0)
            {
                Session.Status.SetStatus("No Objects available for export");
                return;
            }
            var folder = await PickSaveFolderAsync();
            if (folder != null)
                await Session.Exports.ExportSplitObjectsAsync(folder + Path.DirectorySeparatorChar, scene, Session.BeginOperation());
        }

        [RelayCommand]
        private async Task ExportSelectedObjects()
        {
            var scene = Session.Catalog.Scene;
            if (scene.Roots.Count == 0)
            {
                Session.Status.SetStatus("No Objects available for export");
                return;
            }
            var clips = SelectedClips(ModelsIncludeAnimationClips);
            var gameObjects = scene.CollectCheckedGameObjects();

            if (!ModelsMerge)
            {
                var folder = await PickSaveFolderAsync();
                if (folder != null)
                    await Session.Exports.ExportObjectsAsync(Path.Combine(folder, "GameObject") + Path.DirectorySeparatorChar, gameObjects, clips, Session.BeginOperation());
                return;
            }

            if (gameObjects.Count == 0)
            {
                Session.Status.SetStatus("No Object selected for export.");
                return;
            }
            var file = await Dialogs.PickSaveFileAsync("Export merged FBX", gameObjects[0].m_Name + " (merge).fbx", saveDirectory, new FileFilter("Fbx file", "*.fbx"));
            if (file == null)
                return;
            saveDirectory = Path.GetDirectoryName(file);
            await Session.Exports.ExportMergedAsync(file, gameObjects, clips, Session.BeginOperation());
        }

        [RelayCommand]
        private async Task ExportSelectedNodes()
        {
            var scene = Session.Catalog.Scene;
            if (scene.Roots.Count == 0)
                return;
            var folder = await PickSaveFolderAsync();
            if (folder == null)
                return;
            var roots = scene.Roots.Where(scene.IsChecked).ToList();
            if (roots.Count == 0)
            {
                Logger.Info("No root nodes found selected.");
                return;
            }
            await Session.Exports.ExportNodesAsync(Path.Combine(folder, "GameObject") + Path.DirectorySeparatorChar, scene, roots, SelectedClips(ModelsIncludeAnimationClips), Session.BeginOperation());
        }

        [RelayCommand]
        private async Task ExportSceneHierarchy()
        {
            var file = await Dialogs.PickSaveFileAsync("Scene hierarchy", "scene.json", saveDirectory, new FileFilter("Scene Hierarchy dump", "*.json"));
            if (file != null)
                await Session.Exports.ExportSceneHierarchyAsync(file, Session.Catalog.Scene);
        }

        [RelayCommand]
        private async Task ExportClassStructures()
        {
            if (Session.Catalog.Classes.Count == 0)
                return;
            var folder = await PickSaveFolderAsync();
            if (folder != null)
                await Session.Exports.ExportClassStructuresAsync(folder, Session.Catalog.Classes, Session.BeginOperation());
        }
    }
}
