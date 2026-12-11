using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AnimeStudio.App;
using Newtonsoft.Json.Converters;

namespace AnimeStudio.GUI.Core.Preview
{
    public sealed class PreviewService
    {
        private const string ModelHelp = "'Mouse Left'=Rotate | 'Mouse Right'=Move | 'Mouse Wheel'=Zoom \n'Ctrl W'=Wireframe | 'Ctrl S'=Shade | 'Ctrl N'=ReNormal ";

        private readonly StudioContext context;
        private readonly Func<StudioSettings> settings;
        private readonly PreviewCache cache = new PreviewCache(256L * 1024 * 1024);

        public PreviewService(StudioContext context, Func<StudioSettings> settings)
        {
            this.context = context;
            this.settings = settings;
        }

        public void ClearCache() => cache.Clear();

        public async Task<PreviewResult> GetPreviewAsync(AssetRow row, CancellationToken token)
        {
            if (cache.TryGet(row, out var cached))
                return cached;

            var result = await AssetIo.ForAsync(row.Type, () =>
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    return CreateFromPlugin(row) ?? (row.IsVirtual ? CreateVirtual(row) : Create(row));
                }
                catch (Exception e)
                {
                    Logger.Error($"Preview {row.Type}:{row.Name} error, file {row.SourceFile?.originalPath ?? row.SourceFile?.fullName ?? row.ExternalPath}, PathID {row.PathID}", e);
                    return new NoPreview();
                }
            }, token).ConfigureAwait(false);

            if (result is not NoPreview && result is not AudioPreview)
                cache.Add(row, result);
            return result;
        }

        private PreviewResult CreateFromPlugin(AssetRow row) =>
            PluginManager.PreviewFor(row)?.Read(row, row.Asset, context) switch
            {
                PluginText text => new TextPreview(Cut(text.Text), text.Language) { InfoText = text.Info },
                PluginImage image when image.Pixels?.Length >= image.Width * (long)image.Height * 4 => new TexturePreview(image.Pixels, image.Width, image.Height, true) { InfoText = image.Info },
                PluginAudio audio => new AudioPreview(audio.Data, row.Name) { InfoText = audio.Info },
                PluginImage => throw new InvalidDataException("The plugin returned less pixels than the size of the image"),
                _ => null,
            };

        public Task<string> GetDumpAsync(AssetRow row, CancellationToken token)
        {
            if (row.IsVirtual)
                return Task.FromResult(Cut(row.VirtualContent ?? row.InfoText ?? row.ExternalPath));
            return AssetIo.ForAsync(row.Type, () => row.Asset is { } asset ? Dump(asset) : Unreadable, token);
        }

        private const string Unreadable = "Unable to read this asset, see the log for the error.";

        // the editor gets slow with more, and some shaders make gigabytes of text
        private const int MaxText = 2_000_000;
        private const string TextIsCut = "\r\n(cut here, export the asset to get all of it)";

        private static string Cut(string text) => text?.Length > MaxText ? text[..MaxText] + TextIsCut : text;

        private static TextPreview TextOf(string name, string text) => new(Cut(text), CodeLanguage.Detect(name, text));

        private string Dump(Object obj)
        {
            if (obj is MiHoYoBinData data)
                return Cut(data.AsString);
            if (obj is NapAssetBundleIndexAsset)
                return Json(obj);
            if (context.TextTreeOf(obj) is not { } tree)
                return $"No type tree or layout describes {obj.type} of Unity {obj.assetsFile.unityVersion}. It can still be exported raw.";
            using var text = new StringWriter();
            try
            {
                if (!TypeTreeHelper.WriteText(tree, obj.OpenReader(), text, MaxText))
                    text.Write(TextIsCut);
            }
            catch (EndOfStreamException e)
            {
                text.Write($"\r\n(the rest doesn't fit its type tree: {e.Message})");
            }
            return text.ToString();
        }

        private static string Json(object obj)
        {
            using var text = new StringWriter();
            AssetExporter.WriteJson(text, obj, new StringEnumConverter());
            return Cut(text.ToString());
        }

        private PreviewResult Create(AssetRow row)
        {
            var enableModelPreview = settings().EnableModelPreview;
            var asset = row.Asset;
            switch (asset)
            {
                case null:
                    return new NoPreview { Status = Unreadable };
                case GameObject m_GameObject when enableModelPreview:
                    return Model(new ModelConverter(m_GameObject, ModelOptions(), Array.Empty<AnimationClip>()));
                case Animator m_Animator when enableModelPreview:
                    return Model(new ModelConverter(m_Animator, ModelOptions(), Array.Empty<AnimationClip>()));
                case Texture2D m_Texture2D:
                    return Texture(m_Texture2D);
                case AudioClip m_AudioClip:
                    return Audio(m_AudioClip);
                case Shader m_Shader:
                    using (var text = new StringWriter())
                    {
                        if (!m_Shader.WriteText(text, MaxText))
                            text.Write(TextIsCut);
                        return new TextPreview(text.ToString(), CodeLanguage.Hlsl);
                    }
                case TextAsset m_TextAsset:
                    return TextOf(row.Name, Encoding.UTF8.GetString(m_TextAsset.m_Script).Replace("\0", ""));
                case MonoBehaviour m_MonoBehaviour:
                    var obj = m_MonoBehaviour.ToType() ?? m_MonoBehaviour.ToType(context.AssemblyLoader.TreeOf(m_MonoBehaviour));
                    return new TextPreview(Json(obj), CodeLanguage.Json) { MissesFields = context.MissesFields(m_MonoBehaviour) };
                case Font m_Font:
                    return m_Font.m_FontData != null
                        ? new FontPreview(m_Font.m_FontData)
                        : new NoPreview { Status = "Unsupported font for preview. Try to export." };
                case Mesh m_Mesh:
                    var mesh = MeshData.FromMesh(m_Mesh);
                    return mesh != null
                        ? new MeshPreview(mesh) { Status = ModelHelp }
                        : new NoPreview { Status = "Unable to preview this mesh" };
                case VideoClip:
                case MovieTexture:
                    return new NoPreview { Status = "Only supported export." };
                case Sprite m_Sprite:
                    return Sprite(m_Sprite);
                case AnimationClip m_AnimationClip:
                    using (var text = new StringWriter())
                    {
                        m_AnimationClip.WriteText(text, MaxText, context.AssemblyLoader);
                        return new TextPreview(Cut(text.ToString()), CodeLanguage.Yaml);
                    }
                case MiHoYoBinData m_MiHoYoBinData:
                    return TextOf(row.Name, m_MiHoYoBinData.AsString) with { Status = "Can be exported/previewed as JSON if data is a valid JSON (check XOR)." };
                case NapAssetBundleIndexAsset:
                    return new TextPreview(Dump(asset), CodeLanguage.Dump);
                default:
                    return context.TextTreeOf(asset) != null ? new TextPreview(Dump(asset), CodeLanguage.Dump) : new NoPreview();
            }
        }

        private ModelConverter.Options ModelOptions() => settings().ToExportConfig().CreateModelOptions(context.Game, exportMaterials: false);

        private static PreviewResult Model(ModelConverter model)
        {
            var mesh = MeshData.FromModel(model);
            return mesh != null
                ? new MeshPreview(mesh) { Status = ModelHelp }
                : new NoPreview { Status = "Unable to preview this model" };
        }

        private static PreviewResult Texture(Texture2D m_Texture2D)
        {
            using var image = m_Texture2D.ConvertToImage(true);
            var pixels = image?.ConvertToBytes();
            if (pixels == null)
                return new NoPreview { Status = "Unsupported image for preview" };

            var info = new StringBuilder();
            info.Append($"Width: {m_Texture2D.m_Width}\nHeight: {m_Texture2D.m_Height}\nFormat: {m_Texture2D.m_TextureFormat}");
            var settings = m_Texture2D.m_TextureSettings;
            info.Append(settings.m_FilterMode switch
            {
                0 => "\nFilter Mode: Point ",
                1 => "\nFilter Mode: Bilinear ",
                2 => "\nFilter Mode: Trilinear ",
                _ => "",
            });
            info.Append($"\nAnisotropic level: {settings.m_Aniso}\nMip map bias: {settings.m_MipBias}");
            info.Append(settings.m_WrapMode switch
            {
                0 => "\nWrap mode: Repeat",
                1 => "\nWrap mode: Clamp",
                _ => "",
            });
            return new TexturePreview(pixels, m_Texture2D.m_Width, m_Texture2D.m_Height, ShowChannels: true)
            {
                InfoText = info.ToString(),
                Status = "'Ctrl'+'R'/'G'/'B'/'A' for Channel Toggle",
            };
        }

        private static PreviewResult Sprite(Sprite m_Sprite)
        {
            using var image = m_Sprite.GetImage();
            var pixels = image?.ConvertToBytes();
            if (pixels == null)
                return new NoPreview { Status = "Unsupported sprite for preview." };
            return new TexturePreview(pixels, image.Width, image.Height, ShowChannels: false)
            {
                InfoText = $"Width: {image.Width}\nHeight: {image.Height}\n",
            };
        }

        private static PreviewResult Audio(AudioClip m_AudioClip)
        {
            var info = "Compression format: " + (m_AudioClip.version[0] < 5
                ? m_AudioClip.m_Type switch
                {
                    FMODSoundType.ACC => "Acc",
                    FMODSoundType.AIFF => "AIFF",
                    FMODSoundType.IT => "Impulse tracker",
                    FMODSoundType.MOD => "Protracker / Fasttracker MOD",
                    FMODSoundType.MPEG => "MP2/MP3 MPEG",
                    FMODSoundType.OGGVORBIS => "Ogg vorbis",
                    FMODSoundType.S3M => "ScreamTracker 3",
                    FMODSoundType.WAV => "Microsoft WAV",
                    FMODSoundType.XM => "FastTracker 2 XM",
                    FMODSoundType.XMA => "Xbox360 XMA",
                    FMODSoundType.VAG => "PlayStation Portable ADPCM",
                    FMODSoundType.AUDIOQUEUE => "iPhone",
                    _ => "Unknown",
                }
                : m_AudioClip.m_CompressionFormat switch
                {
                    AudioCompressionFormat.PCM => "PCM",
                    AudioCompressionFormat.Vorbis => "Vorbis",
                    AudioCompressionFormat.ADPCM => "ADPCM",
                    AudioCompressionFormat.MP3 => "MP3",
                    AudioCompressionFormat.PSMVAG => "PlayStation Portable ADPCM",
                    AudioCompressionFormat.HEVAG => "PSVita ADPCM",
                    AudioCompressionFormat.XMA => "Xbox360 XMA",
                    AudioCompressionFormat.AAC => "AAC",
                    AudioCompressionFormat.GCADPCM => "Nintendo 3DS/Wii DSP",
                    AudioCompressionFormat.ATRAC9 => "PSVita ATRAC9",
                    _ => "Unknown",
                });

            var data = m_AudioClip.m_AudioData.GetData();
            if (data == null || data.Length == 0)
                return new NoPreview { InfoText = info };
            return new AudioPreview(data, "audio" + new AudioClipConverter(m_AudioClip).GetExtensionName()) { InfoText = info };
        }

        private PreviewResult CreateVirtual(AssetRow row)
        {
            var game = context.Game;
            switch (row.Type)
            {
                case ClassIDType.Texture2D:
                    var decoded = game.Hooks.ReadLooseTexture(row.ExternalPath);
                    FlipVertically(decoded.Pixels, decoded.Width, decoded.Height);
                    return new TexturePreview(decoded.Pixels, decoded.Width, decoded.Height, ShowChannels: false)
                    {
                        InfoText = $"Width: {decoded.Width}\nHeight: {decoded.Height}\nFormat: {decoded.Format}\nPath: {row.ExternalPath}",
                        Status = $"{game.DisplayName} loose texture preview",
                    };
                case ClassIDType.TextAsset:
                    row.VirtualContent ??= game.Hooks.ReadLooseText(row.ExternalPath);
                    return TextOf(row.Name, row.VirtualContent ?? string.Empty) with
                    {
                        InfoText = $"Path: {row.ExternalPath}",
                        Status = $"{game.DisplayName} loose text preview",
                    };
                default:
                    return new NoPreview { Status = $"Unsupported {game.DisplayName} loose asset preview." };
            }
        }

        private static void FlipVertically(byte[] pixels, int width, int height)
        {
            var stride = width * 4;
            var row = new byte[stride];
            for (var y = 0; y < height / 2; y++)
            {
                var top = y * stride;
                var bottom = (height - y - 1) * stride;
                Buffer.BlockCopy(pixels, top, row, 0, stride);
                Buffer.BlockCopy(pixels, bottom, pixels, top, stride);
                Buffer.BlockCopy(row, 0, pixels, bottom, stride);
            }
        }
    }
}
