using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media.Imaging;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.GUI.Core
{
    // Avatar is null in builds not made with build.ps1, which downloads them
    public sealed record Contributor(string Name, string Url, string Did, Bitmap Avatar)
    {
        public string Initial => Name.Length > 0 ? char.ConvertFromUtf32(char.ConvertToUtf32(Name, 0)).ToUpperInvariant() : string.Empty;
        public string Tip => $"{Name}: {Did}";
    }

    public static class Contributors
    {
        private const int AvatarSize = 96;

        private static readonly Dictionary<string, string> work = new()
        {
            ["bug"] = "bug reports",
            ["question"] = "answers",
            ["platform"] = "porting",
            ["review"] = "reviews",
            ["infra"] = "infrastructure",
            ["doc"] = "docs",
            ["test"] = "tests",
        };

        public static IReadOnlyList<Contributor> Load()
        {
            try
            {
                using var stream = Open("json");
                using var reader = new System.IO.StreamReader(stream);
                return JObject.Parse(reader.ReadToEnd())["contributors"].Select(x => new Contributor(
                    (string)x["name"] ?? (string)x["login"],
                    (string)x["profile"],
                    string.Join(", ", x["contributions"].Select(y => work.GetValueOrDefault((string)y, (string)y))),
                    ReadAvatar((string)x["login"]))).ToList();
            }
            catch (Exception e)
            {
                Logger.Warning($"The list of contributors can't be read: {e.Message}");
                return Array.Empty<Contributor>();
            }
        }

        private static System.IO.Stream Open(string name) => typeof(Contributors).Assembly.GetManifestResourceStream($"AnimeStudio.GUI.Contributors.{name}");

        private static Bitmap ReadAvatar(string login)
        {
            using var stream = Open(login);
            try
            {
                return stream == null ? null : Bitmap.DecodeToWidth(stream, AvatarSize);
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
