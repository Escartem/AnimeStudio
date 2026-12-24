using SharpGen.Runtime;
using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text;
using Vortice.D3DCompiler;

namespace AnimeStudio.Shaders
{
    internal sealed class ShaderCode
    {
        // most variants of a shader have the same code as another one
        private readonly ConcurrentDictionary<(ulong, int, ShaderGpuProgramType, int), Lazy<string>> texts = new();

        public string ToText(ShaderSubProgram program, ShaderBindings bindings)
        {
            var key = (HashOf(program.m_ProgramCode), program.m_ProgramCode.Length, program.m_ProgramType, bindings?.ComputeHash() ?? 0);
            return texts.GetOrAdd(key, _ => new Lazy<string>(() => Convert(program, bindings))).Value;
        }

        private static string Convert(ShaderSubProgram program, ShaderBindings bindings)
        {
            var code = program.m_ProgramCode;
            // the engine puts a few bytes before the shader
            var start = DxbcProgram.Find(code.AsSpan(0, Math.Min(code.Length, 128)));
            if (start >= 0)
                return $"// hash: {HashOf(code.AsSpan(start)):x8}\n" + DecompileDirectX(code.AsSpan(start), bindings);
            return $"// hash: {HashOf(code):x8}\n" + (program.m_ProgramType switch
            {
                ShaderGpuProgramType.DX9VertexSM20 or ShaderGpuProgramType.DX9VertexSM30 or ShaderGpuProgramType.DX9PixelSM20 or ShaderGpuProgramType.DX9PixelSM30 => Disassemble(code),
                ShaderGpuProgramType.MetalVS or ShaderGpuProgramType.MetalFS => ReadMetal(code),
                ShaderGpuProgramType.SPIRV => SpirVShaderConverter.Convert(code),
                ShaderGpuProgramType.WebGPU => ReadWebGpu(code),
                >= ShaderGpuProgramType.GLLegacy and <= ShaderGpuProgramType.GLCore43 or >= ShaderGpuProgramType.ConsoleVS and <= ShaderGpuProgramType.ConsoleGS => Encoding.UTF8.GetString(code),
                _ => $"// {program.m_ProgramType} programs aren't supported\n",
            });
        }

        private static string DecompileDirectX(ReadOnlySpan<byte> code, ShaderBindings bindings)
        {
            try
            {
                return HlslProgram.Decompile(code, bindings);
            }
            catch (Exception e)
            {
                Logger.Verbose($"Unable to decompile a shader, disassembling it: {e.Message}");
                return Disassemble(code);
            }
        }

        private static unsafe string Disassemble(ReadOnlySpan<byte> code)
        {
            if (!OperatingSystem.IsWindows())
                return "// This one can only be disassembled on Windows\n";
            fixed (byte* pointer = code)
            {
                using var text = Compiler.Disassemble((IntPtr)pointer, new PointerUSize((ulong)code.Length), DisasmFlags.None, "");
                return text.AsString();
            }
        }

        private static string ReadMetal(ReadOnlySpan<byte> code)
        {
            if (code.Length > 8 && BinaryPrimitives.ReadUInt32LittleEndian(code) == 0xf00dcafe)
                code = code.Slice(BinaryPrimitives.ReadInt32LittleEndian(code.Slice(4)));
            return Encoding.UTF8.GetString(code.Slice(code.IndexOf((byte)0) + 1));
        }

        private static string ReadWebGpu(ReadOnlySpan<byte> code)
        {
            var sb = new StringBuilder();
            for (var i = 0; i < 2; i++)
            {
                var offset = BinaryPrimitives.ReadInt32LittleEndian(code.Slice(i * 8));
                var length = BinaryPrimitives.ReadInt32LittleEndian(code.Slice(i * 8 + 4));
                sb.Append(Encoding.UTF8.GetString(code.Slice(offset, length)).TrimEnd('\0')).Append('\n');
            }
            return sb.ToString();
        }

        private static ulong HashOf(ReadOnlySpan<byte> data)
        {
            ulong hash = 0;
            foreach (var b in data)
            {
                hash *= 0x100000001B3;
                hash ^= b;
            }
            return hash;
        }
    }
}
