using System;
using System.Threading;
using AnimeStudio.App;
using AnimeStudio.GUI.Core;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AnimeStudio.GUI.ViewModels
{
    public partial class DumpViewModel : ToolViewModel
    {
        private readonly StudioSession session;
        private AssetRow pending;
        private AssetRow shown;
        private CancellationTokenSource cts;

        [ObservableProperty] private string text = string.Empty;

        public DumpViewModel(StudioSession session) : base(ToolIds.Dump, "Dump")
        {
            this.session = session;
        }

        public bool IsShown { get; set; }

        public void Show(AssetRow row)
        {
            pending = row;
            if (IsShown)
                Refresh();
        }

        public void Clear()
        {
            cts?.Cancel();
            pending = shown = null;
            Text = string.Empty;
        }

        public void Reload()
        {
            shown = null;
            if (IsShown)
                Refresh();
        }

        public async void Refresh()
        {
            var row = pending;
            if (row == null || row == shown)
                return;
            shown = row;
            cts?.Cancel();
            var token = (cts = new CancellationTokenSource()).Token;
            Text = string.Empty;
            try
            {
                var dump = await session.Previews.GetDumpAsync(row, token);
                if (!token.IsCancellationRequested && shown == row)
                    Text = dump ?? string.Empty;
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e)
            {
                Logger.Error($"Dump {row.Type}:{row.Name} error\r\n{e.Message}");
            }
        }
    }
}
