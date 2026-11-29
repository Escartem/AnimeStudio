using System;
using System.IO;
using System.Text;

namespace AnimeStudio.Shaders
{
    internal sealed class ShaderProgramSet
    {
        public readonly ShaderCompilerPlatform Platform;

        private readonly Shader shader;
        private readonly int version;
        // code comes with the rest, unless the game keeps it apart
        private readonly ShaderPlatformInfos separate;
        private readonly (int Offset, int Length, int Segment)[] entries;
        private readonly byte[][] segments;
        private readonly Func<int, byte[]> readSegment;

        public int Count => entries?.Length ?? separate.m_SubProgramInfoOffsets.Length;

        public ShaderProgramSet(Shader shader, int platform, byte[] blob)
        {
            this.shader = shader;
            Platform = shader.platforms[platform];
            if (shader.platformInfos != null)
            {
                separate = shader.platformInfos[platform];
                segments = new[] { separate.m_SubProgramInfoBlob };
                version = 201806140;
                return;
            }
            if (shader.assetsFile.game.Hooks.MayHaveUpdatedGpuPrograms && shader.HasField("m_GlobalKeywordIndices"))
                version = 201806140;
            segments = new byte[shader.offsets[platform].Length][];
            readSegment = index => Decompress(blob, (int)shader.offsets[platform][index], (int)shader.compressedLengths[platform][index], (int)shader.decompressedLengths[platform][index]);
            entries = ReadEntries(GetSegment(0));
        }

        // 5.3 and 5.4 only have one blob
        public ShaderProgramSet(Shader shader)
        {
            this.shader = shader;
            Platform = ShaderCompilerPlatform.None;
            segments = new[] { Decompress(shader.m_SubProgramBlob, 0, shader.m_SubProgramBlob.Length, (int)shader.decompressedSize) };
            entries = ReadEntries(segments[0]);
        }

        public ShaderSubProgram this[int index]
        {
            get
            {
                using var reader = Open(index);
                var program = new ShaderSubProgram(reader, version);
                if (separate != null)
                    program.m_ProgramCode = ReadSeparateCode(index);
                return program;
            }
        }

        public ShaderGpuProgramType TypeOf(int index)
        {
            using var reader = Open(index);
            reader.ReadInt32();
            return (ShaderGpuProgramType)reader.ReadInt32();
        }

        // an entry that only has names, since 2021.2
        public ShaderBindings ReadBindings(int index)
        {
            using var reader = Open(index);
            var bindings = new ShaderBindings();
            bindings.Read(reader, reader.ReadInt32());
            return bindings;
        }

        private EndianBinaryReader Open(int index)
        {
            var (offset, length, segment) = separate != null
                ? ((int)separate.m_SubProgramInfoOffsets[index], (int)separate.m_SubProgramInfoLengths[index], 0)
                : entries[index];
            return new EndianBinaryReader(new MemoryStream(GetSegment(segment), offset, length), EndianType.LittleEndian);
        }

        private byte[] GetSegment(int index) => segments[index] ??= readSegment(index);

        private (int, int, int)[] ReadEntries(byte[] data)
        {
            using var reader = new EndianBinaryReader(new MemoryStream(data), EndianType.LittleEndian);
            var hasSegments = shader.version[0] > 2019 || shader.version[0] == 2019 && shader.version[1] >= 3;
            var list = new (int, int, int)[reader.ReadInt32()];
            for (var i = 0; i < list.Length; i++)
                list[i] = (reader.ReadInt32(), reader.ReadInt32(), hasSegments ? reader.ReadInt32() : 0);
            return list;
        }

        private byte[] Decompress(byte[] blob, int offset, int compressedLength, int length)
        {
            var source = blob.AsSpan(offset, compressedLength);
            var data = new byte[length];
            if (shader.assetsFile.game.Hooks.StoresRawShaderBlobs)
            {
                blob.AsSpan(offset, length).CopyTo(data);
                return data;
            }
            var written = LZ4.Instance.Decompress(source, data);
            if (written != length)
                throw new IOException($"Lz4 decompression error, write {written} bytes but expected {length} bytes");
            return data;
        }

        private byte[] ReadSeparateCode(int index)
        {
            var (code, length, isCompressed) = separate.ReadCode(index);
            if (!isCompressed)
                return code;
            var dictionary = separate.m_CompressDictionary;
            var data = new byte[dictionary.Length + length];
            dictionary.CopyTo(data, 0);
            var end = LZ4.Instance.Decompress(code, data, dictionary.Length);
            if (end != data.Length)
                throw new IOException($"Lz4 decompression error, write {end - dictionary.Length} bytes but expected {length} bytes");
            return data.AsSpan(dictionary.Length).ToArray();
        }
    }

    internal sealed class ShaderSubProgram
    {
        public const int Unity20212 = 202012090;
        public const int Unity60006 = 202605290;

        public readonly ShaderGpuProgramType m_ProgramType;
        public readonly string[] m_Keywords;
        public readonly string[] m_LocalKeywords = Array.Empty<string>();
        public byte[] m_ProgramCode;
        public readonly ShaderBindings Bindings;

        // 201509030 - Unity 5.3
        // 201510240 - Unity 5.4
        // 201608170 - Unity 5.5
        // 201609010 - Unity 5.6, 2017.1 & 2017.2
        // 201708220 - Unity 2017.3, Unity 2017.4 & Unity 2018.1
        // 201802150 - Unity 2018.2 & Unity 2018.3
        // 201806140 - Unity 2019.1~2021.1
        // 202012090 - Unity 2021.2
        // 202605290 - Unity 6000.6
        public ShaderSubProgram(EndianBinaryReader reader, int knownVersion)
        {
            var version = reader.ReadInt32();
            if (knownVersion != 0)
                version = Math.Min(version, knownVersion);
            m_ProgramType = (ShaderGpuProgramType)reader.ReadInt32();
            reader.Position += version >= 201608170 ? 16 : 12;
            m_Keywords = ReadStrings(reader);
            if (version is >= 201806140 and < Unity20212)
                m_LocalKeywords = ReadStrings(reader);
            m_ProgramCode = reader.ReadUInt8Array();
            reader.AlignStream();

            if (version >= Unity20212 || reader.Remaining < 8)
                return;
            try
            {
                reader.ReadInt32();
                var channels = reader.ReadInt32();
                reader.Position += channels * 8;
                var bindings = new ShaderBindings();
                bindings.Read(reader, version);
                Bindings = bindings;
            }
            catch (Exception e)
            {
                Logger.Verbose($"Unable to read the names used by a shader program: {e.Message}");
            }
        }

        private static string[] ReadStrings(EndianBinaryReader reader)
        {
            var strings = new string[reader.ReadInt32()];
            for (var i = 0; i < strings.Length; i++)
                strings[i] = reader.ReadAlignedString();
            return strings;
        }
    }
}
