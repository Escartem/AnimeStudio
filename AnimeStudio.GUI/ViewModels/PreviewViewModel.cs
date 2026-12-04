using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using AnimeStudio.App;
using AnimeStudio.GUI.Controls;
using AnimeStudio.GUI.Services;
using AnimeStudio.GUI.Core;
using AnimeStudio.GUI.Core.Preview;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AnimeStudio.GUI.ViewModels
{
    using MeshRenderer = AnimeStudio.GUI.Core.Preview.MeshRenderer;

    public enum PreviewKind
    {
        None,
        Texture,
        Text,
        Font,
        Audio,
        Mesh
    }

    public partial class PreviewViewModel : ToolViewModel, IDisposable
    {
        private readonly StudioSession session;
        private readonly TextureChannels channels = new();
        private CancellationTokenSource cts;
        private AssetRow current;
        private TexturePreview texture;
        private string baseInfo;

        [ObservableProperty] private PreviewKind kind;
        [ObservableProperty] private string infoText;
        [ObservableProperty] private bool showInfo;
        [ObservableProperty] private WriteableBitmap image;
        [ObservableProperty] private bool showChannelToggles;
        [ObservableProperty] private bool channelR = true;
        [ObservableProperty] private bool channelG = true;
        [ObservableProperty] private bool channelB = true;
        [ObservableProperty] private bool channelA = true;
        [ObservableProperty] private PreviewBackground backdrop;
        [ObservableProperty] private string text = string.Empty;
        [ObservableProperty] private MeshData mesh;
        [ObservableProperty] private bool missesFields;

        public AudioViewModel Audio { get; } = new();
        public IReadOnlyList<PreviewBackground> Backdrops { get; } = Enum.GetValues<PreviewBackground>();
        public event Action<Action<MeshRenderer>> MeshCommand;

        public PreviewViewModel(StudioSession session) : base(ToolIds.Preview, "Preview")
        {
            this.session = session;
            Audio.Error += message => session.Status.SetStatus(message);
            backdrop = Settings.PreviewBackdrop;
            Audio.Volume = Settings.AudioVolume;
            Audio.Loop = Settings.AudioLoop;
            Audio.PropertyChanged += (_, _) => (Settings.AudioVolume, Settings.AudioLoop) = (Audio.Volume, Audio.Loop);
        }

        private StudioSettings Settings => session.Settings;

        public async void Show(AssetRow row)
        {
            current = row;
            cts?.Cancel();
            if (!Settings.EnablePreview)
            {
                Clear();
                return;
            }
            var token = (cts = new CancellationTokenSource()).Token;
            session.Status.SetStatus(string.Empty);

            var task = session.Previews.GetPreviewAsync(row, token);
            if (await Task.WhenAny(task, Task.Delay(200)) != task && !token.IsCancellationRequested)
                session.Status.SetStatus($"Loading preview of {row.Name}...");

            PreviewResult result;
            try
            {
                result = await task;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            if (token.IsCancellationRequested || current != row)
                return;
            Display(result);
        }

        public void Refresh()
        {
            if (current != null)
                Show(current);
            else
                Clear();
        }

        public string Language { get; private set; }

        public void ShowText(string value)
        {
            current = null;
            Clear();
            Language = null;
            Text = value;
            Kind = PreviewKind.Text;
        }

        public void Clear()
        {
            Kind = PreviewKind.None;
            texture = null;
            baseInfo = null;
            ShowChannelToggles = false;
            var old = Image;
            Image = null;
            old?.Dispose();
            Text = string.Empty;
            Mesh = null;
            MissesFields = false;
            Audio.Unload();
            UpdateInfo();
        }

        private void Display(PreviewResult result)
        {
            Clear();
            baseInfo = result.InfoText;
            MissesFields = result.MissesFields;
            session.Status.SetStatus(result.Status ?? string.Empty);
            switch (result)
            {
                case TexturePreview preview:
                    texture = preview;
                    ShowChannelToggles = preview.ShowChannels;
                    Image = CreateBitmap(preview);
                    Kind = PreviewKind.Texture;
                    break;
                case TextPreview preview:
                    Language = preview.Language;
                    Text = preview.Text ?? string.Empty;
                    Kind = PreviewKind.Text;
                    break;
                case FontPreview preview:
                    var dark = global::Avalonia.Application.Current?.ActualThemeVariant == ThemeVariant.Dark;
                    Image = FontRenderer.Render(preview.Data, dark);
                    if (Image == null)
                        session.Status.SetStatus("Unsupported font for preview. Try to export.");
                    else
                        Kind = PreviewKind.Font;
                    break;
                case AudioPreview preview:
                    if (Audio.Load(preview))
                        Kind = PreviewKind.Audio;
                    break;
                case MeshPreview preview:
                    Mesh = preview.Mesh;
                    Kind = PreviewKind.Mesh;
                    break;
            }
            UpdateInfo();
        }

        public void OnGlVersion(string version)
        {
            if (Kind == PreviewKind.Mesh)
                session.Status.SetStatus($"Using OpenGL Version: {version}\n{session.Status.Status}");
        }

        public void UpdateInfo()
        {
            var info = baseInfo;
            if (texture is { ShowChannels: true })
                info += "\n" + channels.Describe();
            InfoText = info;
            ShowInfo = Settings.DisplayInfo && !string.IsNullOrEmpty(info);
        }

        private WriteableBitmap CreateBitmap(TexturePreview preview)
        {
            var bitmap = new WriteableBitmap(new PixelSize(preview.Width, preview.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
            WritePixels(bitmap, preview);
            return bitmap;
        }

        private void WritePixels(WriteableBitmap bitmap, TexturePreview preview)
        {
            using var buffer = bitmap.Lock();
            var stride = preview.Width * 4;
            unsafe
            {
                for (var y = 0; y < preview.Height; y++)
                {
                    var source = new ReadOnlySpan<byte>(preview.Pixels, y * stride, stride);
                    var target = new Span<byte>((byte*)buffer.Address + (long)y * buffer.RowBytes, stride);
                    if (preview.ShowChannels)
                        channels.Apply(source, target);
                    else
                        source.CopyTo(target);
                }
            }
        }

        partial void OnBackdropChanged(PreviewBackground value) => Settings.PreviewBackdrop = value;

        private void OnChannelChanged(int channel, bool value)
        {
            channels[channel] = value;
            if (texture == null || Image == null)
                return;
            WritePixels(Image, texture);
            var bitmap = Image;
            Image = null;
            Image = bitmap;
            UpdateInfo();
        }

        partial void OnChannelBChanged(bool value) => OnChannelChanged(0, value);
        partial void OnChannelGChanged(bool value) => OnChannelChanged(1, value);
        partial void OnChannelRChanged(bool value) => OnChannelChanged(2, value);
        partial void OnChannelAChanged(bool value) => OnChannelChanged(3, value);

        // Ctrl+R/G/B/A toggles channels, Ctrl+W/S/N drives the model view
        public bool HandleKey(Key key, KeyModifiers modifiers)
        {
            if (!modifiers.HasFlag(KeyModifiers.Control))
                return false;
            if (Kind == PreviewKind.Mesh)
            {
                Action<MeshRenderer> command = key switch
                {
                    Key.W => r => r.CycleWireframe(),
                    Key.S => r => r.ToggleShade(),
                    Key.N => r => r.ToggleNormals(),
                    _ => null,
                };
                if (command == null)
                    return false;
                MeshCommand?.Invoke(command);
                return true;
            }
            if (Kind == PreviewKind.Texture && ShowChannelToggles)
            {
                switch (key)
                {
                    case Key.B: ChannelB = !ChannelB; return true;
                    case Key.G: ChannelG = !ChannelG; return true;
                    case Key.R: ChannelR = !ChannelR; return true;
                    case Key.A: ChannelA = !ChannelA; return true;
                }
            }
            return false;
        }

        public void Dispose() => Audio.Dispose();
    }
}
