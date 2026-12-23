using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.IO.Pipelines;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using AnimeStudio;
using AnimeStudio.App;
using Newtonsoft.Json;

namespace AssetIndex
{
    public sealed class IndexItem : INotifyPropertyChanged
    {
        public string Name { get; init; }
        public RemoteVersion Remote { get; internal set; }
        public long? DiskSize { get; internal set; }
        internal string Source { get; set; }
        internal CancellationTokenSource Download { get; set; }
        internal int Progress { get; set; }

        public bool IsDownloading => Download != null;
        public bool IsDownloaded => DiskSize != null && !IsDamaged;
        public bool IsDamaged { get; internal set; }
        public bool IsLoaded { get; internal set; }
        public bool HasUpdate => IsDownloaded && Remote?.Source != null && !string.IsNullOrEmpty(Source) && Source != Remote.Source;

        public string Coverage => Remote != null ? $"{Remote.Coverage:0.#} %" : "-";
        public string RemoteSize => Remote is { Size: > 0 } ? SizeOf(Remote.Size) : "-";
        public string LocalSize => DiskSize is { } size ? SizeOf(size) : "-";
        public string State => this switch
        {
            { IsDownloading: true } => $"Downloading, {Progress} %",
            { IsDamaged: true } => "Damaged",
            { IsLoaded: true, HasUpdate: true } => "Loaded, update available",
            { IsLoaded: true } => "Loaded",
            { HasUpdate: true } => "Update available",
            { IsDownloaded: true } => "Downloaded",
            _ => "Not downloaded",
        };

        private static string SizeOf(long bytes) => $"{bytes / 1e6:0.#} MB";

        public event PropertyChangedEventHandler PropertyChanged;

        internal void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    // Everything runs on the UI thread except for GetFinder, and Load which is for the CLI.
    public sealed class IndexManager : IContainerNames
    {
        private const string Extension = ".index";
        private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(1);
        private static readonly string[] games = { "GI", "GI_CB2", "GI_CB3", "GI_CB3Pre" };

        private sealed class Settings
        {
            public string Selected { get; set; }
            public DateTime Checked { get; set; }
            public List<RemoteVersion> Versions { get; set; } = new();
        }

        private IPluginHost host;
        private Settings settings = new();
        private volatile IndexFile loaded;
        private IndexItem loading;

        public Repository Repository { get; set; } = new();
        public ObservableCollection<IndexItem> Items { get; } = new();
        public IndexItem Loaded { get; private set; }
        public string Status { get; private set; } = string.Empty;
        public bool IsChecking { get; private set; }

        public event Action Changed;

        #region Names
        public bool Supports(Game game) => games.Contains(game.Name);

        public ContainerFinder GetFinder() => loaded is { } index ? index.Find : null;

        public void Load(string path)
        {
            if (IndexFile.IsIndexFile(path))
            {
                loaded = IndexFile.Load(path);
                return;
            }
            var temp = Path.GetTempFileName();
            try
            {
                Task.Run(() => ConvertAsync(path, temp, default)).GetAwaiter().GetResult();
                loaded = IndexFile.Load(temp);
            }
            finally
            {
                File.Delete(temp);
            }
        }
        #endregion

        public void Start(IPluginHost host)
        {
            this.host = host;
            ReadSettings();
            RemoveOldParts();
            Refresh();
            host.GameChanged += LoadSelected;
            LoadSelected();
        }

        private async void LoadSelected()
        {
            if (Loaded == null && loading == null && Supports(host.Game) && Find(settings.Selected) is { IsDownloaded: true } item)
                await LoadAsync(item);
        }

        private IndexItem Find(string name) => Items.FirstOrDefault(x => x.Name == name);

        private string PathOf(string name) => Path.Combine(host.DataDirectory, name + Extension);

        #region List
        private void Refresh()
        {
            var files = new DirectoryInfo(host.DataDirectory).GetFiles("*" + Extension).ToDictionary(x => Path.GetFileNameWithoutExtension(x.Name));
            var names = files.Keys.Except(settings.Versions.Select(x => x.Version)).Order().Concat(settings.Versions.Select(x => x.Version)).ToList();
            // the rows stay the same objects, so the list doesn't jump
            for (var i = 0; i < names.Count; i++)
            {
                var item = Find(names[i]);
                if (item == null)
                    Items.Insert(i, item = new IndexItem { Name = names[i] });
                else if (Items.IndexOf(item) != i)
                    Items.Move(Items.IndexOf(item), i);
                item.Remote = settings.Versions.Find(x => x.Version == item.Name);
                var file = files.GetValueOrDefault(item.Name);
                if (item.DiskSize != file?.Length)
                    ReadFile(item, file);
                item.Refresh();
            }
            while (Items.Count > names.Count)
                Items.RemoveAt(Items.Count - 1);
            Changed?.Invoke();
        }

        private static void ReadFile(IndexItem item, FileInfo file)
        {
            item.DiskSize = file?.Length;
            item.IsDamaged = false;
            item.Source = null;
            if (file == null)
                return;
            try
            {
                item.Source = IndexFile.ReadSource(file.FullName);
            }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                Logger.Warning($"Asset index {item.Name} can't be read: {e.Message}");
                item.IsDamaged = true;
            }
        }

        // Not every time the panel opens. The list of the last time stays when GitHub can't be reached.
        public async Task CheckAsync(bool now)
        {
            if (IsChecking || !now && DateTime.UtcNow - settings.Checked < CheckInterval)
            {
                DescribeCheck(null);
                return;
            }
            IsChecking = true;
            Status = "Checking GitHub...";
            Changed?.Invoke();
            string problem = null;
            try
            {
                var versions = await Repository.GetVersionsAsync();
                var known = settings.Versions.ToDictionary(x => x.Version);
                settings.Versions = versions.ConvertAll(x => known.TryGetValue(x.Version, out var old) ? x with { Size = old.Size, Source = old.Source } : x);
                Refresh();
                settings.Versions = await Repository.AddFilesAsync(versions);
                settings.Checked = DateTime.UtcNow;
            }
            catch (Exception e)
            {
                Logger.Warning($"The list of asset indexes can't be updated: {e.Message}");
                problem = e switch
                {
                    HttpRequestException { StatusCode: null } or IOException => "GitHub can't be reached",
                    HttpRequestException => e.Message,
                    _ => "The list on GitHub can't be read",
                };
            }
            IsChecking = false;
            SaveSettings();
            DescribeCheck(problem);
            Refresh();
        }

        private void DescribeCheck(string problem)
        {
            if (IsChecking)
                return;
            var when = settings.Checked == default ? null : $"last checked {settings.Checked.ToLocalTime():g}";
            Status = string.Join(", ", new[] { problem ?? $"{settings.Versions.Count} versions on GitHub", when }.Where(x => x != null));
            Changed?.Invoke();
        }
        #endregion

        #region Load
        public async Task LoadAsync(IndexItem item)
        {
            if (item == loading || item.IsLoaded)
                return;
            loading = item;
            IndexFile index = null;
            Exception problem = null;
            var path = PathOf(item.Name);
            await host.RunAsync($"Reading asset index {item.Name}", _ =>
            {
                try
                {
                    index = IndexFile.Load(path);
                }
                catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
                {
                    problem = e;
                }
                return Task.CompletedTask;
            });
            if (loading != item)
                return;
            loading = null;
            if (item == Loaded && index == null)
                item.IsLoaded = true;
            if (problem is InvalidDataException)
            {
                Logger.Warning(problem.Message);
                item.IsDamaged = true;
                item.Refresh();
                host.ShowNotice(item.Remote != null ? $"Asset index {item.Name} is damaged, download it again" : $"Asset index {item.Name} is damaged, load its JSON file again");
                Changed?.Invoke();
            }
            else if (problem != null)
            {
                Logger.Error($"Asset index {item.Name} can't be read", problem);
                Refresh();
                host.ShowNotice($"Asset index {item.Name} can't be read, see the Log");
            }
            else if (index != null)
            {
                await UseAsync(item, index);
            }
        }

        public Task UnloadAsync()
        {
            loading = null;
            return Loaded != null ? UseAsync(null, null) : Task.CompletedTask;
        }

        private async Task UseAsync(IndexItem item, IndexFile index)
        {
            loaded = index;
            if (Loaded is { } before)
            {
                before.IsLoaded = false;
                before.Refresh();
            }
            Loaded = item;
            if (item != null)
            {
                item.IsLoaded = true;
                item.Refresh();
            }
            settings.Selected = item?.Name;
            SaveSettings();
            Changed?.Invoke();

            var named = await host.ResolveContainersAsync();
            if (Loaded != item)
                return;
            var total = host.Catalog.Rows.Count;
            if (item == null)
                host.ShowNotice("Asset index unloaded");
            else if (host.SkipsContainers)
                host.ShowNotice($"Asset index {item.Name} loaded, but it isn't used while container recovery is skipped");
            else if (named == null || total == 0 || !Supports(host.Game))
                host.ShowNotice($"Asset index {item.Name} loaded");
            else
                host.ShowNotice($"Asset index {item.Name} loaded, {named} of {total} assets got their path");
        }

        // it is kept like a downloaded one
        public async Task LoadFileAsync()
        {
            var json = await host.PickFileAsync("Load asset index", "Asset index JSON file", "*.json");
            if (json == null)
                return;
            var name = Path.GetFileNameWithoutExtension(json);
            var path = PathOf(name);
            string problem = null;
            var done = await host.RunAsync($"Reading {Path.GetFileName(json)}", async token =>
            {
                try
                {
                    await WriteAsync(path, temp => ConvertAsync(json, temp, token));
                }
                catch (InvalidDataException e)
                {
                    problem = e.Message;
                }
            });
            if (problem != null)
                await host.ShowMessageAsync("Asset Index", problem);
            else if (done)
                await ReloadAsync(name);
        }

        private static async Task ConvertAsync(string json, string path, CancellationToken token)
        {
            await using var file = new FileStream(json, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.Asynchronous | FileOptions.SequentialScan);
            var reader = PipeReader.Create(file, new StreamPipeReaderOptions(bufferSize: 1 << 16));
            try
            {
                IndexFile.Write(path, await AssetPaths.ReadJsonAsync(reader, token), string.Empty);
            }
            catch (InvalidDataException e)
            {
                throw new InvalidDataException($"{Path.GetFileName(json)} can't be used, {e.Message}", e);
            }
        }

        private async Task ReloadAsync(string name)
        {
            if (Find(name) is { } old)
                old.DiskSize = null;
            Refresh();
            if (Find(name) is not { } item)
                return;
            if (item == Loaded)
                item.IsLoaded = false;
            await LoadAsync(item);
        }
        #endregion

        #region Files
        public async Task DownloadAsync(IndexItem item)
        {
            if (item.IsDownloading || item.Remote == null)
                return;
            using var stop = new CancellationTokenSource();
            item.Download = stop;
            item.Progress = 0;
            item.Refresh();
            Changed?.Invoke();

            var version = item.Remote;
            var path = PathOf(item.Name);
            var repository = Repository;
            string problem = null, source = null;
            IProgress<int> progress = new Progress<int>(x =>
            {
                item.Progress = x;
                item.Refresh();
            });
            var done = await host.RunAsync($"Downloading asset index {item.Name}", async token =>
            {
                using var either = CancellationTokenSource.CreateLinkedTokenSource(token, stop.Token);
                var shown = -1;
                Progress.Reset();
                void Report(double part)
                {
                    var percent = (int)(part * 100);
                    if (percent == shown)
                        return;
                    progress.Report(shown = percent);
                    Progress.Report(percent, 100);
                }
                try
                {
                    await WriteAsync(path, async temp => source = await DownloadAsync(repository, version, temp, Report, either.Token));
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    problem = e.Message;
                    throw;
                }
            });
            item.Download = null;
            item.Refresh();
            Changed?.Invoke();
            if (!done)
            {
                host.ShowNotice(problem != null ? $"Asset index {item.Name} can't be downloaded: {problem}" : "Download cancelled");
                return;
            }
            settings.Versions = settings.Versions.ConvertAll(x => x.Version == item.Name ? x with { Source = source } : x);
            SaveSettings();
            if (item == Loaded || settings.Selected == item.Name)
            {
                await ReloadAsync(item.Name);
                return;
            }
            item.DiskSize = null;
            Refresh();
            host.ShowNotice($"Asset index {item.Name} downloaded");
        }

        // The JSON goes from GitHub to the parser, only the small file is written.
        private static async Task<string> DownloadAsync(Repository repository, RemoteVersion version, string path, Action<double> report, CancellationToken token)
        {
            var pipe = new Pipe(new PipeOptions(pauseWriterThreshold: 1 << 22, resumeWriterThreshold: 1 << 21));
            async Task<string> Fill()
            {
                try
                {
                    var source = await repository.DownloadAsync(version, pipe.Writer, report, token);
                    await pipe.Writer.CompleteAsync();
                    return source;
                }
                catch (Exception e)
                {
                    await pipe.Writer.CompleteAsync(e);
                    return null;
                }
            }
            var download = Task.Run(Fill, CancellationToken.None);
            AssetPaths paths;
            try
            {
                paths = await AssetPaths.ReadJsonAsync(pipe.Reader, token);
            }
            finally
            {
                await pipe.Reader.CompleteAsync();
                await download;
            }
            var source = await download;
            IndexFile.Write(path, paths, source);
            return source;
        }

        // write: gets a temporary name, what was there stays when it fails
        private static async Task WriteAsync(string path, Func<string, Task> write)
        {
            var temp = $"{path}.{Guid.NewGuid():N}.tmp";
            try
            {
                await write(temp);
                File.Move(temp, path, true);
            }
            finally
            {
                File.Delete(temp);
            }
        }

        // of a program that was stopped, another one can be downloading now
        private void RemoveOldParts()
        {
            foreach (var file in new DirectoryInfo(host.DataDirectory).GetFiles("*.tmp").Where(x => x.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1)))
            {
                try
                {
                    file.Delete();
                }
                catch (IOException) { }
            }
        }

        public async Task DeleteAsync(IndexItem item)
        {
            if (item.IsDownloading || !await host.ConfirmAsync("Asset Index", $"Delete the asset index {item.Name} ?"))
                return;
            if (item == Loaded || item == loading)
                await UnloadAsync();
            try
            {
                File.Delete(PathOf(item.Name));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Logger.Error($"Asset index {item.Name} can't be deleted", e);
                host.ShowNotice($"Asset index {item.Name} can't be deleted, see the Log");
                return;
            }
            Refresh();
            host.ShowNotice($"Asset index {item.Name} deleted");
        }

        private string SettingsPath => Path.Combine(host.DataDirectory, "settings.json");

        private void ReadSettings()
        {
            try
            {
                if (File.Exists(SettingsPath))
                    settings = JsonConvert.DeserializeObject<Settings>(File.ReadAllText(SettingsPath)) ?? settings;
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
            {
                Logger.Warning($"{SettingsPath} can't be read: {e.Message}");
            }
        }

        private void SaveSettings()
        {
            try
            {
                File.WriteAllText(SettingsPath, JsonConvert.SerializeObject(settings, Formatting.Indented));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Logger.Warning($"{SettingsPath} can't be written: {e.Message}");
            }
        }
        #endregion
    }
}
