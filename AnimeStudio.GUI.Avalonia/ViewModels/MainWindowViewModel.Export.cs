using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AnimeStudio.App;
using AnimeStudio.GUI.Avalonia.Services;
using AnimeStudio.GUI.Core.Tasks;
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

        private static string Plural(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";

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
                await RunTaskAsync(TaskKind.Export, $"Exporting {Plural(assets.Count, "asset")} ({exportType})", task => Session.Exports.ExportAssetsAsync(folder, assets, exportType, task.Token));
            else
                await RunTaskAsync(TaskKind.Export, $"Exporting the list of {Plural(assets.Count, "asset")}", task => Session.Exports.ExportAssetListAsync(folder, assets, task.Token));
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
            await RunTaskAsync(TaskKind.Export, $"Exporting animator {animator.Name}",
                task => Session.Exports.ExportAnimatorAsync(animator, clips, Path.Combine(folder, "Animator") + Path.DirectorySeparatorChar, task.Token));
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
                await RunTaskAsync(TaskKind.Export, "Exporting all objects (split)", task => Session.Exports.ExportSplitObjectsAsync(folder + Path.DirectorySeparatorChar, scene, task.Token));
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
                    await RunTaskAsync(TaskKind.Export, $"Exporting {Plural(gameObjects.Count, "object")}",
                        task => Session.Exports.ExportObjectsAsync(Path.Combine(folder, "GameObject") + Path.DirectorySeparatorChar, gameObjects, clips, task.Token));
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
            await RunTaskAsync(TaskKind.Export, $"Exporting {Plural(gameObjects.Count, "object")} merged", task => Session.Exports.ExportMergedAsync(file, gameObjects, clips, task.Token));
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
            var nodeClips = SelectedClips(ModelsIncludeAnimationClips);
            await RunTaskAsync(TaskKind.Export, $"Exporting {Plural(roots.Count, "node")}",
                task => Session.Exports.ExportNodesAsync(Path.Combine(folder, "GameObject") + Path.DirectorySeparatorChar, scene, roots, nodeClips, task.Token));
        }

        [RelayCommand]
        private async Task ExportSceneHierarchy()
        {
            var file = await Dialogs.PickSaveFileAsync("Scene hierarchy", "scene.json", saveDirectory, new FileFilter("Scene Hierarchy dump", "*.json"));
            if (file != null)
            {
                var scene = Session.Catalog.Scene;
                await RunTaskAsync(TaskKind.Export, "Exporting the scene hierarchy", _ => Session.Exports.ExportSceneHierarchyAsync(file, scene));
            }
        }

        [RelayCommand]
        private async Task ExportClassStructures()
        {
            if (Session.Catalog.Classes.Count == 0)
                return;
            var folder = await PickSaveFolderAsync();
            if (folder != null)
            {
                var classes = Session.Catalog.Classes;
                await RunTaskAsync(TaskKind.Export, "Exporting class structures", task => Session.Exports.ExportClassStructuresAsync(folder, classes, task.Token));
            }
        }
    }
}
