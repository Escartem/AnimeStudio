using Smolv;
using SpirV;
using System;
using System.IO;
using System.Text;

namespace AnimeStudio
{
    public static class SpirVShaderConverter
    {
        public static string Convert(byte[] m_ProgramCode)
        {
            // one stage has the code of all of them
            if (m_ProgramCode.Length == 0)
                return "// No code, it's with another stage\n";
            var sb = new StringBuilder();
            using (var ms = new MemoryStream(m_ProgramCode))
            {
                using (var reader = new BinaryReader(ms))
                {
                    int requirements = reader.ReadInt32();
                    int minOffset = m_ProgramCode.Length;
                    int snippetCount = 5;
                    /*if (version[0] > 2019 || (version[0] == 2019 && version[1] >= 3)) //2019.3 and up
                    {
                        snippetCount = 6;
                    }*/
                    for (int i = 0; i < snippetCount; i++)
                    {
                        if (reader.BaseStream.Position >= minOffset)
                        {
                            break;
                        }

                        int offset = reader.ReadInt32();
                        int size = reader.ReadInt32();
                        if (size > 0)
                        {
                            if (offset < minOffset)
                            {
                                minOffset = offset;
                            }
                            sb.Append(ExportSnippet(m_ProgramCode, offset, size));
                        }
                    }
                }
            }
            return sb.ToString();
        }

        private static string ExportSnippet(byte[] data, int offset, int size)
        {
            var decoded = SmolvDecoder.Decode(data.AsSpan(offset, size)) ?? throw new InvalidDataException("Unable to decode the SMOL-V shader");
            var module = Module.ReadFrom(new MemoryStream(decoded));
            return new Disassembler().Disassemble(module, DisassemblyOptions.Default).Replace("\r\n", "\n");
        }
    }
}
