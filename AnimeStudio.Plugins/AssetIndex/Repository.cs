using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.IO.Pipelines;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace AssetIndex
{
    // Files: more than one when the JSON is over the 100 MB that GitHub allows, they only have to be joined
    public sealed record RemoteVersion(string Version, double? Coverage, string[] Files, long Size = 0, string Source = null);

    public sealed class Repository
    {
        // it only gives up when nothing comes anymore, slow connections need minutes
        private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

        private static readonly HttpClient client = new() { Timeout = Timeout.InfiniteTimeSpan, DefaultRequestHeaders = { { "User-Agent", "AnimeStudio" } } };

        public string Name { get; }
        public string FilesUrl { get; init; }
        // 60 requests per hour are allowed, this one has all the files
        public string TreeUrl { get; init; }

        // "owner/name"
        public Repository(string name, string branch)
        {
            Name = "github.com/" + name;
            FilesUrl = $"https://raw.githubusercontent.com/{name}/{branch}/";
            TreeUrl = $"https://api.github.com/repos/{name}/git/trees/{branch}?recursive=1";
        }

        public Task<string> GetTextAsync(string file) => ReadTextAsync(FilesUrl + file);

        public async Task<List<RemoteVersion>> AddFilesAsync(List<RemoteVersion> versions)
        {
            var files = JObject.Parse(await ReadTextAsync(TreeUrl))["tree"]
                .Where(x => (string)x["type"] == "blob")
                .ToDictionary(x => (string)x["path"], x => (Size: (long)x["size"], Hash: (string)x["sha"]));
            return versions.ConvertAll(x => x.Files.All(files.ContainsKey)
                ? x with { Size = x.Files.Sum(file => files[file].Size), Source = string.Join(" ", x.Files.Select(file => files[file].Hash)) }
                : x);
        }

        public async Task<string> DownloadAsync(RemoteVersion version, PipeWriter output, Action<double> report, CancellationToken token)
        {
            var sizes = new long[version.Files.Length];
            for (var i = 0; i < sizes.Length; i++)
            {
                using var response = await SendAsync(HttpMethod.Head, FilesUrl + version.Files[i], false, token);
                sizes[i] = response.Content.Headers.ContentLength ?? throw new HttpRequestException($"the size of {version.Files[i]} is unknown");
            }

            var hashes = new List<string>();
            long done = 0;
            for (var i = 0; i < sizes.Length; i++)
            {
                using var response = await SendAsync(HttpMethod.Get, FilesUrl + version.Files[i], true, token);
                await using var content = await response.Content.ReadAsStreamAsync(token);
                await using var input = response.Content.Headers.ContentEncoding.Contains("gzip") ? new GZipStream(content, CompressionMode.Decompress) : content;
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
                // how git names a file
                hash.AppendData(Encoding.ASCII.GetBytes($"blob {sizes[i]}\0"));
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(token);
                while (true)
                {
                    wait.CancelAfter(Patience);
                    var buffer = output.GetMemory(1 << 16);
                    var read = await WaitAsync(input.ReadAsync(buffer, wait.Token).AsTask(), token);
                    if (read == 0)
                        break;
                    hash.AppendData(buffer.Span[..read]);
                    output.Advance(read);
                    done += read;
                    report((double)done / sizes.Sum());
                    if ((await output.FlushAsync(token)).IsCompleted)
                        return null;
                }
                hashes.Add(Convert.ToHexStringLower(hash.GetHashAndReset()));
            }
            if (done != sizes.Sum())
                throw new HttpRequestException($"only {done} of {sizes.Sum()} bytes came");
            return string.Join(" ", hashes);
        }

        private static async Task<string> ReadTextAsync(string url)
        {
            using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            async Task<string> Read()
            {
                using var response = await SendAsync(HttpMethod.Get, url, false, wait.Token);
                return await response.Content.ReadAsStringAsync(wait.Token);
            }
            return await WaitAsync(Read(), default);
        }

        private static async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, bool compressed, CancellationToken token)
        {
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(token);
            wait.CancelAfter(Patience);
            using var request = new HttpRequestMessage(method, url);
            if (compressed)
                request.Headers.AcceptEncoding.ParseAdd("gzip");
            var response = await WaitAsync(client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, wait.Token), token);
            if (response.IsSuccessStatusCode)
                return response;
            using (response)
            {
                if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests
                    && response.Headers.TryGetValues("X-RateLimit-Reset", out var reset) && long.TryParse(reset.First(), out var seconds))
                    throw new HttpRequestException($"GitHub's limit is reached, it answers again at {DateTimeOffset.FromUnixTimeSeconds(seconds).ToLocalTime():HH:mm}", null, response.StatusCode);
                throw new HttpRequestException($"{Path.GetFileName(url)}: {(int)response.StatusCode} {response.ReasonPhrase}", null, response.StatusCode);
            }
        }

        private static async Task<T> WaitAsync<T>(Task<T> work, CancellationToken token)
        {
            try
            {
                return await work;
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                throw new HttpRequestException("GitHub doesn't answer");
            }
        }
    }
}
