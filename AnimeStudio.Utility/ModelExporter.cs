using System;
using System.Runtime.InteropServices;

namespace AnimeStudio
{
    public static class ModelExporter
    {
        // the FBX SDK writer only ships with win-x64
        public static bool LegacyFbxAvailable { get; } = OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture == Architecture.X64;

        public static void ExportFbx(string path, IImported imported, Fbx.ExportOptions exportOptions)
        {
            if (exportOptions.legacyExporter && LegacyFbxAvailable)
            {
                Fbx.Exporter.Export(path, imported, exportOptions);
                return;
            }
            FbxExport.FbxExporter.Export(path, imported, new FbxExport.FbxExportOptions
            {
                EulerFilter = exportOptions.eulerFilter,
                FilterPrecision = exportOptions.filterPrecision,
                ExportAllNodes = exportOptions.exportAllNodes,
                ExportSkins = exportOptions.exportSkins,
                ExportAnimations = exportOptions.exportAnimations,
                ExportBlendShape = exportOptions.exportBlendShape,
                CastToBone = exportOptions.castToBone,
                BoneSize = exportOptions.boneSize,
                ScaleFactor = exportOptions.scaleFactor,
                FbxVersion = exportOptions.fbxVersion,
                FbxFormat = exportOptions.fbxFormat,
            });
        }
    }
}
