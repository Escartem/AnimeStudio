using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AnimeStudio.App;

namespace AnimeStudio.GUI.Core
{
    public enum AssetColumn
    {
        Name,
        Container,
        Type,
        PathID,
        Size,
        Hash
    }

    public sealed record AssetFilter(IReadOnlySet<ClassIDType> Types, bool ModelsOnly, string Search);

    public readonly record struct AssetSort(AssetColumn Column, bool Descending);

    // runs on index arrays off the UI thread, the rows are never reordered
    public static class AssetQuery
    {
        public static Regex CreateRegex(string search)
        {
            if (string.IsNullOrEmpty(search))
                return null;
            return new Regex(search, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        public static int[] Run(IReadOnlyList<AssetRow> rows, AssetFilter filter, AssetSort? sort, CancellationToken token)
        {
            var types = filter.Types;
            var indices = Filter(rows.Count, () =>
            {
                var regex = CreateRegex(filter.Search);
                return i =>
                {
                    var row = rows[i];
                    return (types == null || types.Contains(row.Type))
                        && (regex == null || regex.IsMatch(row.Name) || regex.IsMatch(row.Container) || MatchesId(regex, row.PathID))
                        && (!filter.ModelsOnly || IsModel(row, token));
                };
            }, token);
            return sort is { } s ? Sort(rows, indices, s, token) : indices;
        }

        // each part gets its own match, a regex shared by several threads allocates for each call
        public static int[] Filter(int count, Func<Func<int, bool>> createMatch, CancellationToken token)
        {
            const int partSize = 8192;
            var parts = new int[(count + partSize - 1) / partSize][];
            Parallel.For(0, parts.Length, new ParallelOptions { CancellationToken = token }, createMatch, (part, _, match) =>
            {
                var found = new List<int>();
                var end = Math.Min(count, (part + 1) * partSize);
                for (var i = part * partSize; i < end; i++)
                {
                    if (match(i))
                        found.Add(i);
                }
                parts[part] = found.ToArray();
                return match;
            }, _ => { });
            return parts.SelectMany(x => x).ToArray();
        }

        public static bool MatchesId(Regex regex, long pathID)
        {
            Span<char> text = stackalloc char[20];
            pathID.TryFormat(text, out var length, default, CultureInfo.InvariantCulture);
            return regex.IsMatch(text[..length]);
        }

        private static bool IsModel(AssetRow row, CancellationToken token) => row.Type is not (ClassIDType.GameObject or ClassIDType.Animator)
            || AssetIo.Run(() => row.Asset switch
            {
                GameObject m_GameObject => m_GameObject.HasModel(),
                Animator m_Animator => m_Animator.m_GameObject.TryGet(out var gameObject) && gameObject.HasModel(),
                _ => true,
            }, token);

        public static int[] Sort(IReadOnlyList<AssetRow> rows, int[] indices, AssetSort sort, CancellationToken token)
        {
            Comparison<int> compare = sort.Column switch
            {
                AssetColumn.PathID => (a, b) => rows[a].PathID.CompareTo(rows[b].PathID),
                AssetColumn.Size => (a, b) => rows[a].FullSize.CompareTo(rows[b].FullSize),
                AssetColumn.Type => (a, b) => string.CompareOrdinal(rows[a].TypeString, rows[b].TypeString),
                AssetColumn.Container => (a, b) => string.CompareOrdinal(rows[a].Container, rows[b].Container),
                AssetColumn.Hash => (a, b) => string.CompareOrdinal(rows[a].CachedHash, rows[b].CachedHash),
                _ => (a, b) => string.Compare(rows[a].Name, rows[b].Name, StringComparison.OrdinalIgnoreCase),
            };
            return IndexSort.Sort(indices, compare, sort.Descending, token);
        }
    }
}
