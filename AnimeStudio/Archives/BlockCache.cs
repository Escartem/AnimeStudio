using System;
using System.Collections.Generic;
using System.Threading;

namespace AnimeStudio
{
    internal readonly record struct BlockKey(ArchiveBlocks Blocks, int Index, int Chunk);

    public static class BlockCache
    {
        public static long Capacity = 256L * 1024 * 1024;

        public static long DecodedBlocks => Interlocked.Read(ref decodedBlocks);
        public static long DecodedBytes => Interlocked.Read(ref decodedBytes);

        private static readonly object gate = new();
        // UnityCN, Blb and VFS crypto is static, one block at a time
        private static readonly object decodeGate = new();
        private static readonly Dictionary<BlockKey, LinkedListNode<(BlockKey Key, byte[] Data)>> entries = new();
        private static readonly LinkedList<(BlockKey Key, byte[] Data)> order = new();
        private static long size;
        private static long decodedBlocks, decodedBytes;

        internal static byte[] GetOrAdd(BlockKey key, Func<byte[]> decode)
        {
            if (TryGet(key, out var data))
                return data;
            if (key.Blocks.ParallelDecode)
            {
                return Add(key, decode());
            }
            lock (decodeGate)
            {
                if (TryGet(key, out data))
                    return data;
                return Add(key, decode());
            }
        }

        private static byte[] Add(BlockKey key, byte[] data)
        {
            lock (gate)
            {
                if (entries.TryGetValue(key, out var existing))
                    return existing.Value.Data;
                entries[key] = order.AddFirst((key, data));
                key.Blocks.CachedEntries++;
                size += data.Length;
                while (size > Capacity && order.Count > 1)
                {
                    var last = order.Last;
                    order.RemoveLast();
                    entries.Remove(last.Value.Key);
                    last.Value.Key.Blocks.CachedEntries--;
                    size -= last.Value.Data.Length;
                }
            }
            return data;
        }

        private static bool TryGet(BlockKey key, out byte[] data)
        {
            lock (gate)
            {
                if (entries.TryGetValue(key, out var node))
                {
                    order.Remove(node);
                    order.AddFirst(node);
                    data = node.Value.Data;
                    return true;
                }
            }
            data = null;
            return false;
        }

        internal static void CountDecode(int bytes)
        {
            Interlocked.Increment(ref decodedBlocks);
            Interlocked.Add(ref decodedBytes, bytes);
        }

        internal static void Remove(ArchiveBlocks blocks)
        {
            lock (gate)
            {
                if (blocks.CachedEntries <= 0)
                    return;
                var node = order.First;
                while (node != null)
                {
                    var next = node.Next;
                    if (ReferenceEquals(node.Value.Key.Blocks, blocks))
                    {
                        order.Remove(node);
                        entries.Remove(node.Value.Key);
                        size -= node.Value.Data.Length;
                        if (--blocks.CachedEntries == 0)
                            break;
                    }
                    node = next;
                }
            }
        }

        public static void Clear()
        {
            lock (gate)
            {
                foreach (var (key, _) in order)
                    key.Blocks.CachedEntries = 0;
                entries.Clear();
                order.Clear();
                size = 0;
            }
        }
    }
}
