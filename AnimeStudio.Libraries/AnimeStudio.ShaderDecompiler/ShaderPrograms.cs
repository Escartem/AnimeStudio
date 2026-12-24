using System;
using System.Collections.Generic;
using System.Linq;

namespace AnimeStudio.Shaders
{
    internal sealed class ShaderPrograms
    {
        private readonly ShaderProgramSet[] sets;

        public ShaderPrograms(Shader shader)
        {
            var blob = shader.compressedBlob;
            sets = Enumerable.Range(0, shader.platforms.Length).Select(x => new ShaderProgramSet(shader, x, blob)).ToArray();
        }

        public IEnumerable<(string Name, ShaderSubProgram Program, ShaderBindings Bindings)> Read(SerializedPass pass, SerializedProgram stage)
        {
            var names = new Dictionary<int, string>();
            foreach (var (name, index) in pass.m_NameIndices)
                names[index] = name;
            string NameOf(int index) => names.GetValueOrDefault(index, $"_{index}");

            // the same program is there once for each hardware tier
            foreach (var group in stage.m_SubPrograms.GroupBy(x => (x.m_BlobIndex, x.m_GpuProgramType)))
            {
                if (FindSet(group.Key.m_GpuProgramType, group.Key.m_BlobIndex) is not { } set)
                    continue;
                var program = set[(int)group.Key.m_BlobIndex];
                var bindings = program.Bindings;
                if (bindings == null)
                {
                    bindings = new ShaderBindings();
                    var first = group.First();
                    if (first.m_Parameters != null)
                        bindings.Add(first.m_Parameters, NameOf);
                    else if (first.m_ConstantBuffers != null)
                        bindings.Add(first.m_ConstantBuffers, first.m_ConstantBufferBindings, first.m_TextureParams, first.m_BufferParams, first.m_UAVParams, first.m_Samplers, NameOf);
                }
                var tiers = group.Count() > 1 ? string.Concat(group.Select(x => $"hw_tier{x.m_ShaderHardwareTier:00} ")) : "";
                yield return ($"{ShaderConverter.GetPlatformString(set.Platform)} {tiers}", program, Complete(bindings));
            }

            for (var tier = 0; tier < (stage.m_PlayerSubPrograms?.Count ?? 0); tier++)
            {
                for (var i = 0; i < stage.m_PlayerSubPrograms[tier].Count; i++)
                {
                    var entry = stage.m_PlayerSubPrograms[tier][i];
                    if (FindSet(entry.m_GpuProgramType, entry.m_BlobIndex) is not { } set)
                        continue;
                    var indices = stage.m_ParameterBlobIndices;
                    var hasNames = indices != null && tier < indices.Length && i < indices[tier].Length;
                    yield return (ShaderConverter.GetPlatformString(set.Platform) + " ", set[(int)entry.m_BlobIndex], Complete(hasNames ? set.ReadBindings((int)indices[tier][i]) : new ShaderBindings()));
                }
            }

            ShaderBindings Complete(ShaderBindings bindings)
            {
                bindings.Add(stage.m_CommonParameters, NameOf);
                bindings.Resolve();
                return bindings;
            }
        }

        private ShaderProgramSet FindSet(ShaderGpuProgramType type, uint index) => Array.Find(sets, x => IsUsable(x.Platform, type) && index < x.Count)
            ?? Array.Find(sets, x => index < x.Count && type > ShaderGpuProgramType.PS5NGGC && x.TypeOf((int)index) == type);

        private static bool IsUsable(ShaderCompilerPlatform platform, ShaderGpuProgramType type) => platform switch
        {
            ShaderCompilerPlatform.GL => type == ShaderGpuProgramType.GLLegacy,
            ShaderCompilerPlatform.D3D9 => type is >= ShaderGpuProgramType.DX9VertexSM20 and <= ShaderGpuProgramType.DX9PixelSM30,
            ShaderCompilerPlatform.D3D11_9x => type is ShaderGpuProgramType.DX10Level9Vertex or ShaderGpuProgramType.DX10Level9Pixel,
            ShaderCompilerPlatform.D3D11 => type is >= ShaderGpuProgramType.DX11VertexSM40 and <= ShaderGpuProgramType.DX11DomainSM50,
            ShaderCompilerPlatform.GLES20 => type == ShaderGpuProgramType.GLES,
            ShaderCompilerPlatform.GLES3Plus => type is ShaderGpuProgramType.GLES31AEP or ShaderGpuProgramType.GLES31 or ShaderGpuProgramType.GLES3,
            ShaderCompilerPlatform.Metal => type is ShaderGpuProgramType.MetalVS or ShaderGpuProgramType.MetalFS,
            ShaderCompilerPlatform.OpenGLCore => type is >= ShaderGpuProgramType.GLCore32 and <= ShaderGpuProgramType.GLCore43,
            ShaderCompilerPlatform.Vulkan => type == ShaderGpuProgramType.SPIRV,
            ShaderCompilerPlatform.PS5NGGC => type == ShaderGpuProgramType.PS5NGGC,
            ShaderCompilerPlatform.Xbox360 or ShaderCompilerPlatform.PS3 or ShaderCompilerPlatform.PSP2 or ShaderCompilerPlatform.PS4 or ShaderCompilerPlatform.XboxOne
                or ShaderCompilerPlatform.N3DS or ShaderCompilerPlatform.WiiU or ShaderCompilerPlatform.Switch or ShaderCompilerPlatform.XboxOneD3D12
                or ShaderCompilerPlatform.GameCoreXboxOne or ShaderCompilerPlatform.GameCoreScarlett or ShaderCompilerPlatform.PS5
                => type is >= ShaderGpuProgramType.ConsoleVS and <= ShaderGpuProgramType.ConsoleGS,
            _ => false,
        };
    }
}
