using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipelines;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AssetIndex
{
    // What an index needs of a JSON file. It is read while it comes and never in memory or on the disk as a whole.
    public abstract class AssetPaths
    {
        private JsonReaderState state;

        protected abstract List<(byte[] Path, ulong Key)> Collect();

        protected abstract void Read(ref Utf8JsonReader reader);

        public async Task ReadJsonAsync(PipeReader json, CancellationToken token)
        {
            try
            {
                while (true)
                {
                    var read = await json.ReadAsync(token);
                    json.AdvanceTo(Read(read.Buffer, read.IsCompleted), read.Buffer.End);
                    if (read.IsCompleted)
                        break;
                }
            }
            catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException or OverflowException)
            {
                throw new InvalidDataException($"it isn't an asset index: {e.Message}", e);
            }
        }

        private SequencePosition Read(ReadOnlySequence<byte> json, bool isEnd)
        {
            var reader = new Utf8JsonReader(json, isEnd, state);
            while (reader.Read())
                Read(ref reader);
            state = reader.CurrentState;
            return reader.Position;
        }

        public (byte[][] Paths, ulong[] Keys) Sort()
        {
            var paths = Collect();
            if (paths.Count == 0)
                throw new InvalidDataException("it isn't an asset index, there are no paths in it");
            var sorted = new byte[paths.Count][];
            var keys = new ulong[paths.Count];
            for (var i = 0; i < sorted.Length; i++)
                (sorted[i], keys[i]) = paths[i];
            Array.Sort(sorted, keys, Comparer<byte[]>.Create((a, b) => a.AsSpan().SequenceCompareTo(b)));
            return (sorted, keys);
        }
    }
}
