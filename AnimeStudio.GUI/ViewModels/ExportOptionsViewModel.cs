using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using AnimeStudio.GUI.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AnimeStudio.GUI.ViewModels
{
    public partial class ExportOptionsViewModel : ObservableObject
    {
        public StudioSettings Draft { get; }

        public static IReadOnlyList<string> GroupOptions { get; } = new[] { "type name", "container path", "source file name", "do not group" };
        public static IReadOnlyList<string> FbxVersions { get; } = new[] { "6.1", "7.1", "7.2", "7.3", "7.4", "7.5" };
        public static IReadOnlyList<string> FbxFormats { get; } = new[] { "Binary", "Ascii" };
        public static bool LegacyFbxAvailable => ModelExporter.LegacyFbxAvailable;
        public static IReadOnlyList<string> TextureTypes { get; } = new[] { "Diffuse", "NormalMap", "Specular", "Bump", "Ambient", "Emissive", "Reflection", "Displacement" };
        public static IReadOnlyList<string> UvNames { get; } = Enumerable.Range(0, 8).Select(i => $"UV{i}").ToArray();

        [ObservableProperty] private ClassIDType selectedType;
        [ObservableProperty] private string selectedUv = "UV0";
        [ObservableProperty] private string texName = string.Empty;
        [ObservableProperty] private int texType;

        public ObservableCollection<ClassIDType> Types { get; } = new();
        public ObservableCollection<string> TexNames { get; } = new();

        public ExportOptionsViewModel(StudioSettings draft)
        {
            Draft = draft;
            RefreshTypes();
            RefreshTexs();
            draft.PropertyChanged += (_, e) => OnDraftChanged(e.PropertyName);
        }

        private void OnDraftChanged(string name)
        {
            switch (name)
            {
                case nameof(StudioSettings.Types): RefreshTypes(); break;
                case nameof(StudioSettings.Uvs): OnSelectedUvChanged(SelectedUv); break;
                case nameof(StudioSettings.Texs): RefreshTexs(); break;
                case nameof(StudioSettings.AssetGroupOption): OnPropertyChanged(nameof(GroupOption)); break;
                case nameof(StudioSettings.Key): OnPropertyChanged(nameof(Key)); break;
                case nameof(StudioSettings.ConvertType):
                    OnPropertyChanged(nameof(FormatPng));
                    OnPropertyChanged(nameof(FormatJpeg));
                    OnPropertyChanged(nameof(FormatBmp));
                    OnPropertyChanged(nameof(FormatTga));
                    break;
            }
        }

        private void RefreshTypes()
        {
            if (!Types.SequenceEqual(Draft.Types.Keys))
            {
                Types.Clear();
                foreach (var type in Draft.Types.Keys)
                    Types.Add(type);
                SelectedType = Types.FirstOrDefault();
            }
            OnSelectedTypeChanged(SelectedType);
        }

        private void RefreshTexs()
        {
            foreach (var name in TexNames.Except(Draft.Texs.Keys).ToList())
                TexNames.Remove(name);
            foreach (var name in Draft.Texs.Keys.Except(TexNames).ToList())
                TexNames.Add(name);
            OnTexNameChanged(TexName);
        }

        public int GroupOption
        {
            get => (int)Draft.AssetGroupOption;
            set => Draft.AssetGroupOption = (AssetGroupOption)value;
        }

        public bool FormatPng { get => Draft.ConvertType == ImageFormat.Png; set { if (value) Draft.ConvertType = ImageFormat.Png; } }
        public bool FormatJpeg { get => Draft.ConvertType == ImageFormat.Jpeg; set { if (value) Draft.ConvertType = ImageFormat.Jpeg; } }
        public bool FormatBmp { get => Draft.ConvertType == ImageFormat.Bmp; set { if (value) Draft.ConvertType = ImageFormat.Bmp; } }
        public bool FormatTga { get => Draft.ConvertType == ImageFormat.Tga; set { if (value) Draft.ConvertType = ImageFormat.Tga; } }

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
                    Draft.Types = new(Draft.Types) { [SelectedType] = (value, v.Export) };
            }
        }

        public bool TypeExport
        {
            get => Draft.Types.TryGetValue(SelectedType, out var v) && v.Export;
            set
            {
                if (Draft.Types.TryGetValue(SelectedType, out var v))
                    Draft.Types = new(Draft.Types) { [SelectedType] = (v.Parse, value) };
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
                    Draft.Uvs = new(Draft.Uvs) { [SelectedUv] = (value, v.Type) };
            }
        }

        public int UvType
        {
            get => SelectedUv != null && Draft.Uvs.TryGetValue(SelectedUv, out var v) ? v.Type : 0;
            set
            {
                if (SelectedUv != null && Draft.Uvs.TryGetValue(SelectedUv, out var v))
                    Draft.Uvs = new(Draft.Uvs) { [SelectedUv] = (v.Enabled, value) };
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
            if (!string.IsNullOrEmpty(TexName) && Draft.Texs.TryGetValue(TexName, out var type) && type != value)
                Draft.Texs = new(Draft.Texs) { [TexName] = value };
        }

        [RelayCommand]
        private void AddTex()
        {
            if (string.IsNullOrEmpty(TexName) || Draft.Texs.ContainsKey(TexName))
                return;
            Draft.Texs = new(Draft.Texs) { [TexName] = TexType };
        }

        [RelayCommand]
        private void RemoveTex()
        {
            if (string.IsNullOrEmpty(TexName) || !Draft.Texs.ContainsKey(TexName))
                return;
            Draft.Texs = Draft.Texs.Where(x => x.Key != TexName).ToDictionary(x => x.Key, x => x.Value);
            TexName = TexNames.FirstOrDefault() ?? string.Empty;
            if (TexNames.Count == 0)
                TexType = 0;
        }
    }
}
