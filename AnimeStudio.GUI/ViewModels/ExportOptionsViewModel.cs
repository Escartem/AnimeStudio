using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using AnimeStudio.GUI.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AnimeStudio.GUI.ViewModels
{
    // edits a copy of the settings until Apply
    public partial class ExportOptionsViewModel : ToolViewModel
    {
        private readonly StudioSession session;

        public static IReadOnlyList<string> GroupOptions { get; } = new[] { "type name", "container path", "source file name", "do not group" };
        public static IReadOnlyList<string> FbxVersions { get; } = new[] { "6.1", "7.1", "7.2", "7.3", "7.4", "7.5" };
        public static IReadOnlyList<string> FbxFormats { get; } = new[] { "Binary", "Ascii" };
        public static bool LegacyFbxAvailable => ModelExporter.LegacyFbxAvailable;
        public static IReadOnlyList<string> TextureTypes { get; } = new[] { "Diffuse", "NormalMap", "Specular", "Bump", "Ambient", "Emissive", "Reflection", "Displacement" };
        public static IReadOnlyList<string> UvNames { get; } = Enumerable.Range(0, 8).Select(i => $"UV{i}").ToArray();

        [ObservableProperty] private StudioSettings draft;
        [ObservableProperty] private ClassIDType selectedType;
        [ObservableProperty] private string selectedUv = "UV0";
        [ObservableProperty] private string texName = string.Empty;
        [ObservableProperty] private int texType;

        public IReadOnlyList<ClassIDType> Types { get; private set; }
        public ObservableCollection<string> TexNames { get; } = new();

        public ExportOptionsViewModel(StudioSession session) : base(ToolIds.ExportOptions, "Export Options")
        {
            this.session = session;
            Load();
        }

        partial void OnDraftChanged(StudioSettings value)
        {
            Types = value.Types.Keys.ToList();
            OnPropertyChanged(nameof(Types));
            TexNames.Clear();
            foreach (var name in value.Texs.Keys)
                TexNames.Add(name);
            SelectedType = Types.Count > 0 ? Types[0] : default;
            OnSelectedTypeChanged(SelectedType);
            OnSelectedUvChanged(SelectedUv);
            OnPropertyChanged(nameof(FormatPng));
            OnPropertyChanged(nameof(FormatJpeg));
            OnPropertyChanged(nameof(FormatBmp));
            OnPropertyChanged(nameof(FormatTga));
            OnPropertyChanged(nameof(GroupOption));
            OnPropertyChanged(nameof(Key));
        }

        public int GroupOption
        {
            get => (int)Draft.AssetGroupOption;
            set => Draft.AssetGroupOption = (AssetGroupOption)value;
        }

        public bool FormatPng { get => Draft.ConvertType == ImageFormat.Png; set { if (value) SetFormat(ImageFormat.Png); } }
        public bool FormatJpeg { get => Draft.ConvertType == ImageFormat.Jpeg; set { if (value) SetFormat(ImageFormat.Jpeg); } }
        public bool FormatBmp { get => Draft.ConvertType == ImageFormat.Bmp; set { if (value) SetFormat(ImageFormat.Bmp); } }
        public bool FormatTga { get => Draft.ConvertType == ImageFormat.Tga; set { if (value) SetFormat(ImageFormat.Tga); } }

        private void SetFormat(ImageFormat format) => Draft.ConvertType = format;

        public decimal Key
        {
            get => Draft.Key;
            set => Draft.Key = (byte)Math.Clamp(value, 0, 255);
        }

        public bool TypeParse
        {
            get => Draft.Types.TryGetValue(SelectedType, out var v) && v.Parse;
            set
            {
                if (Draft.Types.TryGetValue(SelectedType, out var v))
                    Draft.Types[SelectedType] = (value, v.Export);
            }
        }

        public bool TypeExport
        {
            get => Draft.Types.TryGetValue(SelectedType, out var v) && v.Export;
            set
            {
                if (Draft.Types.TryGetValue(SelectedType, out var v))
                    Draft.Types[SelectedType] = (v.Parse, value);
            }
        }

        partial void OnSelectedTypeChanged(ClassIDType value)
        {
            OnPropertyChanged(nameof(TypeParse));
            OnPropertyChanged(nameof(TypeExport));
        }

        public bool UvEnabled
        {
            get => SelectedUv != null && Draft.Uvs.TryGetValue(SelectedUv, out var v) && v.Enabled;
            set
            {
                if (SelectedUv != null && Draft.Uvs.TryGetValue(SelectedUv, out var v))
                    Draft.Uvs[SelectedUv] = (value, v.Type);
            }
        }

        public int UvType
        {
            get => SelectedUv != null && Draft.Uvs.TryGetValue(SelectedUv, out var v) ? v.Type : 0;
            set
            {
                if (SelectedUv != null && Draft.Uvs.TryGetValue(SelectedUv, out var v))
                    Draft.Uvs[SelectedUv] = (v.Enabled, value);
            }
        }

        partial void OnSelectedUvChanged(string value)
        {
            OnPropertyChanged(nameof(UvEnabled));
            OnPropertyChanged(nameof(UvType));
        }

        partial void OnTexNameChanged(string value)
        {
            if (value != null && Draft.Texs.TryGetValue(value, out var type))
                TexType = type;
        }

        partial void OnTexTypeChanged(int value)
        {
            if (!string.IsNullOrEmpty(TexName) && Draft.Texs.ContainsKey(TexName))
                Draft.Texs[TexName] = value;
        }

        [RelayCommand]
        private void AddTex()
        {
            if (string.IsNullOrEmpty(TexName) || Draft.Texs.ContainsKey(TexName))
                return;
            Draft.Texs[TexName] = TexType;
            TexNames.Add(TexName);
        }

        [RelayCommand]
        private void RemoveTex()
        {
            if (string.IsNullOrEmpty(TexName) || !Draft.Texs.Remove(TexName))
                return;
            TexNames.Remove(TexName);
            TexName = TexNames.FirstOrDefault() ?? string.Empty;
            if (TexNames.Count == 0)
                TexType = 0;
        }

        [RelayCommand]
        private void Apply()
        {
            Save(Draft);
            ShowNotice("Export options saved");
            Close();
        }

        [RelayCommand]
        private void Revert()
        {
            Load();
            ShowNotice("Changes discarded");
        }

        [RelayCommand]
        private void Reset()
        {
            Save(new StudioSettings());
            ShowNotice("Export options reset to defaults");
        }

        private void Load() => Draft = SettingsStore.Clone(session.Settings);

        private void Save(StudioSettings source)
        {
            var typesChanged = session.Settings.Types.Count != source.Types.Count || session.Settings.Types.Except(source.Types).Any();
            session.Settings.CopyExportOptionsFrom(source);
            session.SaveSettings();
            session.ApplySettings();
            Load();
            if (typesChanged)
                Shell.RefreshAssetListAsync().Forget();
        }
    }
}
