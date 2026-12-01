using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Xml;
using MessagePack;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace AnimeStudio
{
    internal sealed class AssetMapWriter : IDisposable
    {
        private readonly MapBuildRequest request;
        private readonly string path;
        private readonly List<AssetEntry> entries;
        private FileStream tempEntries;
        private string tempEntriesPath;
        private XmlWriter xml;
        private int count;

        public AssetMapWriter(MapBuildRequest request)
        {
            this.request = request;
            path = Path.Combine(request.AssetMapDirectory, request.AssetMapName);
            Directory.CreateDirectory(request.AssetMapDirectory);
            var types = request.AssetMapTypes;
            if (types == ExportListType.None)
                Logger.Info("No export list type has been selected, counting assets only...");
            if (request.Game.Hooks.UsesAssetIndex || types.HasFlag(ExportListType.JSON))
            {
                entries = new List<AssetEntry>();
                return;
            }
            if (types.HasFlag(ExportListType.MessagePack))
            {
                // the number of entries comes before them
                Directory.CreateDirectory(MemoryPolicy.CacheDirectory);
                tempEntriesPath = Path.Combine(MemoryPolicy.CacheDirectory, $"map-{Guid.NewGuid():N}.tmp");
                tempEntries = new FileStream(tempEntriesPath, FileMode.Create, FileAccess.Write, FileShare.None, 1024 * 64, FileOptions.SequentialScan);
            }
            if (types.HasFlag(ExportListType.XML))
                OpenXml();
        }

        public void Add(IEnumerable<AssetEntry> found)
        {
            foreach (var entry in found)
            {
                count = checked(count + 1);
                if (entries != null)
                {
                    entries.Add(entry);
                    continue;
                }
                if (tempEntries != null)
                    MessagePackSerializer.Serialize(tempEntries, entry, MessagePackSerializerOptions.Standard);
                if (xml != null)
                    WriteXml(entry);
            }
        }

        public void Complete()
        {
            if (entries != null)
                WriteEntries();
            CloseXml();
            if (tempEntries != null)
                JoinEntries();
            Logger.Info($"Finished building AssetMap with {count} assets.");
        }

        private void WriteEntries()
        {
            if (request.Game.Hooks.UsesAssetIndex)
                UpdateContainers();
            var types = request.AssetMapTypes;
            if (types.HasFlag(ExportListType.XML))
            {
                OpenXml();
                foreach (var entry in entries)
                    WriteXml(entry);
            }
            if (types.HasFlag(ExportListType.JSON))
            {
                using var file = File.CreateText($"{path}.json");
                var serializer = new JsonSerializer { Formatting = Newtonsoft.Json.Formatting.Indented };
                serializer.Converters.Add(new StringEnumConverter());
                serializer.Serialize(file, new { GameType = request.Game.Name, AssetEntries = entries });
            }
            if (types.HasFlag(ExportListType.MessagePack))
            {
                using var file = File.Create($"{path}.map");
                var map = new AssetMap { Game = request.Game.Name, AssetEntries = entries };
                MessagePackSerializer.Serialize(file, map, MessagePackSerializerOptions.Standard.WithCompression(MessagePackCompression.Lz4BlockArray));
            }
        }

        // containers are hashes of the paths in the asset index
        private void UpdateContainers()
        {
            Logger.Info("Updating Containers...");
            foreach (var entry in entries)
            {
                if (!int.TryParse(entry.Container, out var hash) || !uint.TryParse(Path.GetFileNameWithoutExtension(entry.Source), out var id))
                    continue;
                var container = ResourceIndex.GetContainer(id, unchecked((uint)hash));
                if (string.IsNullOrEmpty(container))
                    continue;
                entry.Container = container;
                if (entry.Type == ClassIDType.MiHoYoBinData)
                    entry.Name = Path.GetFileNameWithoutExtension(container);
            }
        }

        private void JoinEntries()
        {
            tempEntries.Dispose();
            tempEntries = null;

            using var output = new FileStream($"{path}.map", FileMode.Create, FileAccess.Write, FileShare.None, 1024 * 64);
            var header = new ArrayBufferWriter<byte>(16);
            var writer = new MessagePackWriter(header);
            writer.WriteArrayHeader(2);
            new AssetMap.GameFormatter().Serialize(ref writer, request.Game.Name, null);
            writer.WriteArrayHeader(count);
            writer.Flush();
            output.Write(header.WrittenSpan);
            using (var input = new FileStream(tempEntriesPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 64, FileOptions.SequentialScan | FileOptions.DeleteOnClose))
                input.CopyTo(output);
            tempEntriesPath = null;
        }

        // renamed at the end, a cancelled build keeps the previous map
        private void OpenXml()
        {
            xml = XmlWriter.Create($"{path}.xml.tmp", new XmlWriterSettings { Indent = true });
            xml.WriteStartDocument();
            xml.WriteStartElement("Assets");
            xml.WriteAttributeString("filename", $"{path}.xml");
            xml.WriteAttributeString("createdAt", DateTime.UtcNow.ToString("s"));
        }

        private void WriteXml(AssetEntry entry)
        {
            xml.WriteStartElement("Asset");
            xml.WriteElementString("Name", XmlText.Clean(entry.Name));
            xml.WriteElementString("Container", XmlText.Clean(entry.Container));
            xml.WriteStartElement("Type");
            xml.WriteAttributeString("id", ((int)entry.Type).ToString());
            xml.WriteValue(entry.Type.ToString());
            xml.WriteEndElement();
            xml.WriteElementString("PathID", entry.PathID.ToString());
            xml.WriteElementString("Source", XmlText.Clean(entry.Source));
            xml.WriteEndElement();
        }

        private void CloseXml()
        {
            if (xml == null)
                return;
            xml.WriteEndElement();
            xml.WriteEndDocument();
            xml.Dispose();
            xml = null;
            File.Move($"{path}.xml.tmp", $"{path}.xml", true);
        }

        public void Dispose()
        {
            if (xml != null)
            {
                xml.Dispose();
                File.Delete($"{path}.xml.tmp");
            }
            tempEntries?.Dispose();
            if (tempEntriesPath != null)
            {
                // emptied at the next start otherwise
                try { File.Delete(tempEntriesPath); } catch (IOException) { }
            }
        }
    }
}
