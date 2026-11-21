using System.Collections.Generic;

namespace AnimeStudio
{
    public sealed class OpenFileList
    {
        public static int Capacity = 256;

        private readonly LinkedList<SerializedFile> files = new();

        internal void Touch(SerializedFile file)
        {
            SerializedFile evicted = null;
            lock (files)
            {
                if (file.openNode != null)
                {
                    files.Remove(file.openNode);
                    files.AddFirst(file.openNode);
                    return;
                }
                file.openNode = files.AddFirst(file);
                if (files.Count > Capacity)
                {
                    evicted = files.Last.Value;
                    files.RemoveLast();
                    evicted.openNode = null;
                }
            }
            evicted?.Park();
        }

        internal void Clear()
        {
            lock (files)
            {
                foreach (var file in files)
                    file.openNode = null;
                files.Clear();
            }
        }
    }

    public sealed class SpilledFileList
    {
        public static int Capacity = 1024;

        private readonly LinkedList<SerializedFile> files = new();

        internal void Touch(SerializedFile file)
        {
            SerializedFile evicted = null;
            lock (files)
            {
                if (file.spilledNode != null)
                {
                    files.Remove(file.spilledNode);
                    files.AddFirst(file.spilledNode);
                    return;
                }
                file.spilledNode = files.AddFirst(file);
                if (files.Count > Capacity)
                {
                    evicted = files.Last.Value;
                    files.RemoveLast();
                    evicted.spilledNode = null;
                }
            }
            evicted?.DropSpilled();
        }

        internal void Clear()
        {
            lock (files)
            {
                foreach (var file in files)
                    file.spilledNode = null;
                files.Clear();
            }
        }
    }
}
