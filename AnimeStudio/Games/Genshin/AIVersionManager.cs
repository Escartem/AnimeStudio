using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Net.Http;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Threading;

namespace AnimeStudio
{
    public static class AIVersionManager
    {
        private const string BaseUrl = "https://raw.githubusercontent.com/14eyes/gi-asset-indexes/master/";
        private const string CommitsUrl = "https://api.github.com/repos/14eyes/gi-asset-indexes/commits?path=";
        private const string VersionIndexName = "version-index.json";
        private const string VersionIndexKey = "index";

        public static string BaseAIFolder { get; set; } = Path.Combine(AppContext.BaseDirectory, "AI");
        private static string VersionsPath => Path.Combine(BaseAIFolder, "versions.json");

        private static readonly HttpClient Client;

        private static Dictionary<string, VersionIndex> Versions;
        
        static AIVersionManager()
        {
            Client = new HttpClient();
            Client.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (compatible; MSIE 6.0; Windows 98; Trident/5.1)");
            Versions = new Dictionary<string, VersionIndex>();
        }

        // Coverage: how many of the paths are known, in percent
        public static IReadOnlyList<(string Version, double Coverage, bool Downloaded)> GetVersions() =>
            Versions.Values.Select(x => (x.Version, x.Coverage, File.Exists(GetPath(x.Version)))).ToList();

        public static async Task<bool> FetchVersions()
        {
            var url = Path.Combine(BaseUrl, VersionIndexName);
            var path = GetPath(VersionIndexKey);
            if (await NeedDownload(VersionIndexKey, VersionIndexName))
            {
                var json = await DownloadString(url, TimeSpan.FromSeconds(5));
                if (string.IsNullOrEmpty(json))
                {
                    Logger.Warning("Could not load AI versions !!");
                    return false;
                }
                // read first, so a wrong answer isn't kept
                Versions = ReadVersions(json);
                Directory.CreateDirectory(BaseAIFolder);
                File.WriteAllText(path, json);
                await StoreCommit(VersionIndexKey, VersionIndexName);
            }
            else
            {
                Versions = ReadVersions(File.ReadAllText(path));
            }
            return Versions.Count > 0;
        }

        private static Dictionary<string, VersionIndex> ReadVersions(string json) =>
            JsonConvert.DeserializeObject<List<VersionIndex>>(json).ToDictionary(x => x.Version, x => x);

        // empty when it can't be downloaded
        public static async Task<string> FetchAI(string version, CancellationToken token = default)
        {
            if (!Versions.TryGetValue(version, out var index))
            {
                return "";
            }
            // GitHub refuses files over 100 MB, the bigger ones are only there in parts
            var parts = index.MappedParts is { Count: > 0 } ? index.MappedParts : new List<string> { index.MappedPath };
            var path = GetPath(version);
            if (await NeedDownload(version, parts[0]))
            {
                Logger.Info("Downloading...");
                // not on the UI thread, it comes in thousands of small reads
                if (!await Task.Run(() => DownloadFile(parts, path, token), token))
                {
                    return "";
                }
                await StoreCommit(version, parts[0]);
            }
            return path;
        }

        private static async Task<bool> DownloadFile(List<string> parts, string path, CancellationToken token)
        {
            var temp = path + ".tmp";
            try
            {
                Directory.CreateDirectory(BaseAIFolder);
                Progress.Reset();
                using (var output = File.Create(temp))
                {
                    for (var i = 0; i < parts.Count; i++)
                    {
                        var before = i;
                        await DownloadPart(parts[i], output, x => Progress.Report((int)((before + x) * 1000 / parts.Count), 1000), token);
                    }
                }
                File.Move(temp, path, true);
                return true;
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                Logger.Warning($"Timeout occured while trying to download {Path.GetFileName(path)}");
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException)
            {
                Logger.Warning($"Failed to download {Path.GetFileName(path)}, {ex.Message}");
            }
            finally
            {
                File.Delete(temp);
            }
            return false;
        }

        // report: from 0 to 1. It only times out when nothing comes anymore, slow connections need minutes.
        private static async Task DownloadPart(string part, Stream output, Action<double> report, CancellationToken token)
        {
            var stall = TimeSpan.FromSeconds(30);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
            cts.CancelAfter(stall);
            using var response = await Client.GetAsync(BaseUrl + part, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            response.EnsureSuccessStatusCode();
            var size = response.Content.Headers.ContentLength ?? 0;
            using var input = await response.Content.ReadAsStreamAsync(cts.Token);
            var buffer = new byte[1 << 17];
            long done = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, cts.Token)) > 0)
            {
                cts.CancelAfter(stall);
                await output.WriteAsync(buffer.AsMemory(0, read), cts.Token);
                done += read;
                if (size > 0)
                    report(Math.Min(1, (double)done / size));
            }
        }

        private static bool CreateUri(string source, out Uri result) => Uri.TryCreate(source, UriKind.Absolute, out result) && result.Scheme == Uri.UriSchemeHttps;

        private static async Task<string> DownloadString(string url, TimeSpan timeout, CancellationToken token = default)
        {
            var content = "";
            if (CreateUri(url, out var uri))
            {
                try
                {
                    using (var cts = CancellationTokenSource.CreateLinkedTokenSource(token))
                    {
                        cts.CancelAfter(timeout);
                        content = await Client.GetStringAsync(uri, cts.Token);
                    }
                }
                catch (OperationCanceledException ex) when (!token.IsCancellationRequested)
                {
                    Logger.Warning($"Timeout occured while trying to download {Path.GetFileName(url)}, {ex.Message}");
                }
                catch (HttpRequestException ex)
                {
                    Logger.Warning($"Failed to download {Path.GetFileName(url)}, {ex.Message}");
                }
            }
            return content;
        }

        private static async Task<bool> NeedDownload(string key, string path)
        {
            if (!File.Exists(GetPath(key)))
            {
                return true;
            }
            var latestCommit = await GetLatestCommit(path);
            if (string.IsNullOrEmpty(latestCommit))
            {
                return !File.Exists(GetPath(key));
            }
            var dict = LoadVersions();
            if (dict.TryGetValue(key, out var commit))
            {
                if (commit == latestCommit)
                {
                    return false;
                }
            }
            return true;
        }

        // without it the file is downloaded again next time, github limits how often it is asked
        private static async Task StoreCommit(string key, string path)
        {
            var latestCommit = await GetLatestCommit(path);
            if (string.IsNullOrEmpty(latestCommit))
            {
                return;
            }
            var dict = LoadVersions();
            dict[key] = latestCommit;
            StoreVersions(dict);
        }

        private static Dictionary<string, string> CreateVersions()
        {
            var dict = new Dictionary<string, string>();
            var dir = Path.GetDirectoryName(VersionsPath);
            Directory.CreateDirectory(dir);
            var json = JsonConvert.SerializeObject(dict);
            File.WriteAllText(VersionsPath, json);
            return dict;
        }

        private static Dictionary<string, string> LoadVersions()
        {
            if (!File.Exists(VersionsPath))
            {
                return CreateVersions();
            }

            var file = File.ReadAllText(VersionsPath);
            return JsonConvert.DeserializeObject<Dictionary<string, string>>(file);
        }

        private static void StoreVersions(Dictionary<string, string> dict)
        {
            var json = JsonConvert.SerializeObject(dict, Formatting.Indented);
            File.WriteAllText(VersionsPath, json);
        }

        private static string GetPath(string version)
        {
            string path = "";
            if (Versions.TryGetValue(version, out var versionIndex))
            {
                path = Path.Combine(BaseAIFolder, Path.GetFileName(versionIndex.MappedPath));
            }
            else if (version == VersionIndexKey)
            {
                path = Path.Combine(BaseAIFolder, VersionIndexName);
            }
            return path;
        }

        private static async Task<string> GetLatestCommit(string path)
        {
            string commit = "";
            var json = await DownloadString($"{CommitsUrl}{path}", TimeSpan.FromSeconds(2));
            try
            {
                JArray data = JArray.Parse(json);
                commit = data[0]["sha"].ToString();
            }
            catch (Exception)
            {
                Logger.Warning($"Failed to parse latest commit {Path.GetFileName(path)}");
            }
            return commit;
        }

        internal record VersionIndex
        {
            public string MappedPath = "";
            public List<string> MappedParts = new();
            public string Version = "";
            public double Coverage = 0;
        }
    }
}
