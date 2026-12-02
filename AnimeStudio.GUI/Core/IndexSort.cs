using System;
using System.Threading;
using System.Threading.Tasks;

namespace AnimeStudio.GUI.Core
{
    // stable, big lists are sorted in parts and merged
    public static class IndexSort
    {
        private const int MinPart = 16384;

        public static int[] Sort(int[] indices, Comparison<int> compare, bool descending, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Comparison<int> ordered = descending
                ? (a, b) => { var c = compare(b, a); return c != 0 ? c : a.CompareTo(b); }
                : (a, b) => { var c = compare(a, b); return c != 0 ? c : a.CompareTo(b); };
            var parts = 1;
            while (parts < Environment.ProcessorCount && indices.Length / (parts * 2) >= MinPart)
                parts *= 2;
            if (parts == 1)
            {
                Array.Sort(indices, ordered);
                return indices;
            }

            var options = new ParallelOptions { CancellationToken = token };
            int Start(int part, int count) => (int)((long)indices.Length * part / count);
            Parallel.For(0, parts, options, i => indices.AsSpan(Start(i, parts)..Start(i + 1, parts)).Sort(ordered));
            var source = indices;
            var target = new int[indices.Length];
            for (; parts > 1; parts /= 2)
            {
                var (from, to, count) = (source, target, parts);
                Parallel.For(0, count / 2, options, i => Merge(from, to, Start(i * 2, count), Start(i * 2 + 1, count), Start(i * 2 + 2, count), ordered));
                (source, target) = (target, source);
            }
            return source;
        }

        private static void Merge(int[] source, int[] target, int start, int middle, int end, Comparison<int> compare)
        {
            var left = start;
            var right = middle;
            for (var i = start; i < end; i++)
                target[i] = right >= end || left < middle && compare(source[left], source[right]) <= 0 ? source[left++] : source[right++];
        }
    }
}
