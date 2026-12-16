using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AnimeStudio
{
    public class WebFile
    {
        public List<StreamFile> fileList;

        private class WebData
        {
            public int dataOffset;
            public int dataLength;
            public string path;

            public override string ToString()
            {
                var sb = new StringBuilder();
                sb.Append($"dataOffset: 0x{dataOffset:X8} | ");
                sb.Append($"dataLength: 0x{dataLength:X8} | ");
                sb.Append($"path: {path}");
                return sb.ToString();
            }
        }

        public WebFile(EndianBinaryReader reader)
        {
            reader.Endian = EndianType.LittleEndian;
            var signature = reader.ReadStringToNull();
            var headLength = reader.ReadInt32();
            var dataList = new List<WebData>();
            Logger.Verbose($"Header size: 0x{headLength:X8}");
            while (reader.BaseStream.Position < headLength)
            {
                var data = new WebData();
                data.dataOffset = reader.ReadInt32();
                data.dataLength = reader.ReadInt32();
                var pathLength = reader.ReadInt32();
                Logger.Verbose($"Path length: {pathLength}");
                data.path = Encoding.UTF8.GetString(reader.ReadBytes(pathLength));
                Logger.Verbose($"Web data Info: {data}");
                dataList.Add(data);
            }
            Logger.Verbose("Writing files to streams...");
            fileList = new List<StreamFile>();
            using var source = new SharedSource(ByteSource.FromStream(reader.BaseStream, out var origin));
            for (int i = 0; i < dataList.Count; i++)
            {
                var data = dataList[i];
                // the web file itself, it would be read forever
                if (data.dataOffset <= 0)
                    continue;
                var file = new StreamFile();
                file.path = data.path;
                file.fileName = Path.GetFileName(data.path);
                file.stream = new SourceStream(() => new SliceSource(source.Share(), origin + data.dataOffset, data.dataLength));
                fileList.Add(file);
            }
        }
    }
}
