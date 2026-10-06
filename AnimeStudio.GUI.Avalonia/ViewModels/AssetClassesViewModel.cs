using System.Collections.Generic;
using AnimeStudio.App;
using AnimeStudio.GUI.Core;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AnimeStudio.GUI.Avalonia.ViewModels
{
    public partial class AssetClassesViewModel : ToolViewModel
    {
        private readonly StudioSession session;

        [ObservableProperty] private IReadOnlyList<ClassStructureGroup> groups = new List<ClassStructureGroup>();
        [ObservableProperty] private object selectedItem;

        public AssetClassesViewModel(StudioSession session) : base(ToolIds.AssetClasses, "Asset Classes")
        {
            this.session = session;
        }

        public void OnCatalogChanged() => Groups = session.Catalog.Classes;

        partial void OnSelectedItemChanged(object value)
        {
            if (value is ClassStructure item)
                Shell.Preview.ShowText(item.Dump());
        }
    }
}
