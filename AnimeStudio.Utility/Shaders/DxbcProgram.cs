using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace AnimeStudio.Shaders
{
    internal sealed class DxbcOperand
    {
        public int Id;
        public DxbcOperandType Type;
        public int Mask = 0xF;
        public byte[] Swizzle = { 0, 1, 2, 3 };
        public (int Offset, DxbcOperand Relative)[] Indices = Array.Empty<(int, DxbcOperand)>();
        public uint[] Values;
        public bool Negative;
        public bool Absolute;

        public int Register => Indices.Length > 0 ? Indices[0].Offset : 0;
    }

    internal sealed class DxbcInstruction
    {
        public DxbcOpcode Opcode;
        public uint Token;
        public DxbcOperand[] Operands = Array.Empty<DxbcOperand>();
        public (int U, int V, int W) Offset;
        public uint[] Data = Array.Empty<uint>();

        public bool Saturate => (Token & 0x2000) != 0;
        public bool TestNonZero => (Token & 0x40000) != 0;
        public int Control => (int)(Token >> 11) & 0x1FFF;
    }

    internal sealed class DxbcSignatureElement
    {
        public string Semantic;
        public int Index;
        public int Register;
        public int Mask;
        public int ComponentType;
        public int Stream;

        public bool IsSystem => Semantic.StartsWith("SV_", StringComparison.OrdinalIgnoreCase);
    }

    internal sealed class DxbcProgram
    {
        public DxbcStage Stage;
        public int Major;
        public int Minor;
        public readonly List<DxbcSignatureElement> Inputs = new();
        public readonly List<DxbcSignatureElement> Outputs = new();
        public readonly List<DxbcSignatureElement> PatchConstants = new();
        public readonly List<DxbcInstruction> Declarations = new();
        public readonly List<DxbcInstruction> Instructions = new();
        public uint[] ImmediateConstants;
        public int OperandCount { get; private set; }

        public static int Find(ReadOnlySpan<byte> data) => data.IndexOf("DXBC"u8);

        public DxbcProgram(ReadOnlySpan<byte> data)
        {
            if (data.Length < 32 || !data.StartsWith("DXBC"u8))
                throw new InvalidDataException("Not a DXBC shader");
            var hasCode = false;
            var chunks = MemoryMarshal.Cast<byte, uint>(data.Slice(28));
            var count = (int)chunks[0];
            for (var i = 0; i < count; i++)
            {
                var chunk = data.Slice((int)chunks[i + 1]);
                var body = chunk.Slice(8, MemoryMarshal.Read<int>(chunk.Slice(4)));
                switch (Encoding.ASCII.GetString(chunk.Slice(0, 4)))
                {
                    case "ISGN":
                        ReadSignature(body, Inputs, false, false);
                        break;
                    case "ISG1":
                        ReadSignature(body, Inputs, true, true);
                        break;
                    case "OSGN":
                        ReadSignature(body, Outputs, false, false);
                        break;
                    case "OSG5":
                        ReadSignature(body, Outputs, true, false);
                        break;
                    case "OSG1":
                        ReadSignature(body, Outputs, true, true);
                        break;
                    case "PCSG":
                        ReadSignature(body, PatchConstants, false, false);
                        break;
                    case "PSG1":
                        ReadSignature(body, PatchConstants, true, true);
                        break;
                    case "SHDR":
                    case "SHEX":
                        ReadCode(MemoryMarshal.Cast<byte, uint>(body));
                        hasCode = true;
                        break;
                    case "DXIL":
                        throw new NotSupportedException("Shader model 6 isn't supported");
                }
            }
            if (!hasCode)
                throw new InvalidDataException("No code in the shader");
        }

        private static void ReadSignature(ReadOnlySpan<byte> body, List<DxbcSignatureElement> elements, bool hasStream, bool hasPrecision)
        {
            var count = MemoryMarshal.Read<int>(body);
            var size = 24 + (hasStream ? 4 : 0) + (hasPrecision ? 4 : 0);
            for (var i = 0; i < count; i++)
            {
                var values = MemoryMarshal.Cast<byte, int>(body.Slice(8 + i * size, size));
                var element = new DxbcSignatureElement();
                if (hasStream)
                {
                    element.Stream = values[0];
                    values = values.Slice(1);
                }
                var name = body.Slice(values[0]);
                element.Semantic = Encoding.ASCII.GetString(name.Slice(0, name.IndexOf((byte)0)));
                element.Index = values[1];
                element.ComponentType = values[3];
                element.Register = values[4];
                element.Mask = values[5] & 0xF;
                elements.Add(element);
            }
        }

        private void ReadCode(ReadOnlySpan<uint> code)
        {
            Stage = (DxbcStage)(code[0] >> 16);
            Major = (int)(code[0] >> 4) & 0xF;
            Minor = (int)code[0] & 0xF;
            code = code.Slice(0, (int)code[1]);
            for (var at = 2; at < code.Length;)
            {
                var token = code[at];
                var opcode = (DxbcOpcode)(token & 0x7FF);
                if (opcode == DxbcOpcode.CustomData)
                {
                    var size = (int)code[at + 1];
                    // comments and debug names have other numbers
                    if (token >> 11 == 3)
                        ImmediateConstants = code.Slice(at + 2, size - 2).ToArray();
                    at += Math.Max(size, 2);
                    continue;
                }
                var length = Math.Max((int)(token >> 24) & 0x7F, 1);
                var instruction = ReadInstruction(opcode, code.Slice(at, length));
                (IsDeclaration(opcode) ? Declarations : Instructions).Add(instruction);
                at += length;
            }
        }

        private static bool IsDeclaration(DxbcOpcode opcode) =>
            opcode is >= DxbcOpcode.DclResource and <= DxbcOpcode.DclGlobalFlags
                or >= DxbcOpcode.DclStream and <= DxbcOpcode.DclResourceStructured
                or DxbcOpcode.DclGsInstanceCount
            // they depend on the phase of the hull shader
            && opcode is not (DxbcOpcode.DclHsForkPhaseInstanceCount or DxbcOpcode.DclHsJoinPhaseInstanceCount);

        private DxbcInstruction ReadInstruction(DxbcOpcode opcode, ReadOnlySpan<uint> code)
        {
            var instruction = new DxbcInstruction { Opcode = opcode, Token = code[0] };
            var at = 1;
            for (var extended = (code[0] & 0x80000000) != 0; extended; at++)
            {
                var token = code[at];
                extended = (token & 0x80000000) != 0;
                if ((token & 0x3F) == 1)
                    instruction.Offset = (Signed(token >> 9), Signed(token >> 13), Signed(token >> 17));
            }

            if (HasNoOperands(opcode))
            {
                instruction.Data = code.Slice(at).ToArray();
                return instruction;
            }
            var operands = new List<DxbcOperand>();
            var isDeclaration = IsDeclaration(opcode);
            while (at < code.Length)
            {
                operands.Add(ReadOperand(code, ref at));
                if (isDeclaration)
                {
                    instruction.Data = code.Slice(at).ToArray();
                    break;
                }
            }
            instruction.Operands = operands.ToArray();
            return instruction;

            static int Signed(uint value) => (int)(value << 28) >> 28;
        }

        private static bool HasNoOperands(DxbcOpcode opcode) => opcode is DxbcOpcode.DclTemps or DxbcOpcode.DclIndexableTemp
            or DxbcOpcode.DclGlobalFlags or DxbcOpcode.DclGsInputPrimitive or DxbcOpcode.DclGsOutputTopology or DxbcOpcode.DclMaxOutputVertexCount
            or DxbcOpcode.DclInputControlPointCount or DxbcOpcode.DclOutputControlPointCount or DxbcOpcode.DclTessDomain
            or DxbcOpcode.DclTessPartitioning or DxbcOpcode.DclTessOutputPrimitive or DxbcOpcode.DclHsMaxTessFactor
            or DxbcOpcode.DclHsForkPhaseInstanceCount or DxbcOpcode.DclHsJoinPhaseInstanceCount or DxbcOpcode.DclThreadGroup
            or DxbcOpcode.DclGsInstanceCount or DxbcOpcode.DclFunctionBody or DxbcOpcode.DclFunctionTable or DxbcOpcode.DclInterface;

        private DxbcOperand ReadOperand(ReadOnlySpan<uint> code, ref int at)
        {
            var token = code[at++];
            var operand = new DxbcOperand { Id = OperandCount++, Type = (DxbcOperandType)((token >> 12) & 0xFF) };
            for (var extended = (token & 0x80000000) != 0; extended;)
            {
                var modifier = code[at++];
                extended = (modifier & 0x80000000) != 0;
                if ((modifier & 0x3F) == 1)
                {
                    operand.Negative = (modifier & 0x40) != 0;
                    operand.Absolute = (modifier & 0x80) != 0;
                }
            }

            var components = token & 3;
            var selection = (int)(token >> 4) & 0xFF;
            if (components == 1)
            {
                operand.Mask = 1;
                operand.Swizzle = new byte[4];
            }
            else if (components == 2)
            {
                switch ((token >> 2) & 3)
                {
                    case 0:
                        operand.Mask = selection & 0xF;
                        break;
                    case 1:
                        for (var i = 0; i < 4; i++)
                            operand.Swizzle[i] = (byte)((selection >> (i * 2)) & 3);
                        break;
                    case 2:
                        operand.Mask = 1 << (selection & 3);
                        operand.Swizzle.AsSpan().Fill((byte)(selection & 3));
                        break;
                }
            }

            if (operand.Type is DxbcOperandType.Immediate32 or DxbcOperandType.Immediate64)
            {
                // four values are two doubles
                var count = components == 2 ? 4 : operand.Type == DxbcOperandType.Immediate64 ? 2 : 1;
                operand.Values = code.Slice(at, count).ToArray();
                at += count;
                return operand;
            }

            operand.Indices = new (int, DxbcOperand)[(token >> 20) & 3];
            for (var i = 0; i < operand.Indices.Length; i++)
            {
                var kind = (token >> (22 + i * 3)) & 7;
                var offset = 0;
                if (kind is 0 or 3)
                {
                    offset = (int)code[at++];
                }
                else if (kind is 1 or 4)
                {
                    offset = (int)code[at + 1];
                    at += 2;
                }
                operand.Indices[i] = (offset, kind >= 2 ? ReadOperand(code, ref at) : null);
            }
            return operand;
        }
    }
}
