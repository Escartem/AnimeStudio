using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace Smolv
{
	// https://github.com/aras-p/smol-v
	public static class SmolvDecoder
	{
		private const uint SpirVHeaderMagic = 0x07230203;
		private const uint SmolHeaderMagic = 0x534D4F4C;
		private const int HeaderSize = 6 * sizeof(uint);

		private enum Encoding
		{
			// of August 2016, most ids have no sign, with the same version number as the next one
			BeforeZero, Zero, One
		}

		public static byte[] Decode(ReadOnlySpan<byte> data)
		{
			if (data.Length < HeaderSize || BinaryPrimitives.ReadUInt32LittleEndian(data) != SmolHeaderMagic)
			{
				return null;
			}
			var size = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(HeaderSize - sizeof(uint)));
			if (size < 5 * sizeof(uint) || size > data.Length * 20L)
			{
				return null;
			}

			var output = new byte[size];
			switch (BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(sizeof(uint))) >> 24)
			{
				case 0:
					return Decode(data, output, Encoding.Zero) || Decode(data, output, Encoding.BeforeZero) ? output : null;
				case 1:
					return Decode(data, output, Encoding.One) ? output : null;
				default:
					return null;
			}
		}

		private ref struct Reader
		{
			private readonly ReadOnlySpan<byte> input;
			private readonly Span<byte> output;
			private int at;
			private int written;
			public bool Failed;

			public Reader(ReadOnlySpan<byte> input, Span<byte> output)
			{
				this.input = input;
				this.output = output;
			}

			public readonly bool AtEnd => Failed || at >= input.Length;
			public readonly bool IsComplete => !Failed && written == output.Length;

			public byte ReadByte()
			{
				if (at < input.Length)
				{
					return input[at++];
				}
				Failed = true;
				return 0;
			}

			public uint ReadWord()
			{
				if (at + sizeof(uint) > input.Length)
				{
					Failed = true;
					return 0;
				}
				var value = BinaryPrimitives.ReadUInt32LittleEndian(input.Slice(at));
				at += sizeof(uint);
				return value;
			}

			public uint ReadVarint()
			{
				var value = 0u;
				var shift = 0;
				byte b;
				do
				{
					b = ReadByte();
					value |= (uint)(b & 127) << shift;
					shift += 7;
				}
				while ((b & 128) != 0);
				return value;
			}

			public int ReadSigned()
			{
				var value = ReadVarint();
				return (value & 1) != 0 ? (int)~(value >> 1) : (int)(value >> 1);
			}

			public void Write(uint value)
			{
				if (written + sizeof(uint) > output.Length)
				{
					Failed = true;
					return;
				}
				BinaryPrimitives.WriteUInt32LittleEndian(output.Slice(written), value);
				written += sizeof(uint);
			}
		}

		private static bool Decode(ReadOnlySpan<byte> data, byte[] output, Encoding encoding)
		{
			var reader = new Reader(data, output);
			reader.ReadWord();
			reader.Write(SpirVHeaderMagic);
			reader.Write(reader.ReadWord() & 0xFFFFFF);
			// generator, bound, schema
			reader.Write(reader.ReadWord());
			reader.Write(reader.ReadWord());
			reader.Write(reader.ReadWord());
			reader.ReadWord();

			var knownOps = encoding == Encoding.One ? SpvOp.KnownOpsCount : SpvOp.ModuleProcessed + 1;
			// nothing says which version 0 it is, but only the right one has its ids defined before they're used
			var defined = encoding == Encoding.One ? null : new HashSet<uint>();
			var prevResult = 0;
			var prevDecorate = 0;
			while (!reader.AtEnd)
			{
				var value = reader.ReadVarint();
				var op = RemapOp((SpvOp)(((value >> 4) & 0xFFF0) | (value & 0xF)));
				var length = DecodeLen(op, ((value >> 20) << 4) | ((value >> 4) & 0xF));
				var wasSwizzle = op == SpvOp.VectorShuffleCompact;
				if (wasSwizzle)
				{
					op = SpvOp.VectorShuffle;
				}
				reader.Write((length << 16) | (uint)op);

				var info = op < knownOps ? OpData.SpirvOpData[(int)op] : default;
				var words = 1;
				if (info.hasType != 0)
				{
					reader.Write(reader.ReadVarint());
					words++;
				}
				if (info.hasResult != 0)
				{
					prevResult += reader.ReadSigned();
					reader.Write((uint)prevResult);
					defined?.Add((uint)prevResult);
					words++;
				}

				if (op is SpvOp.Decorate or SpvOp.MemberDecorate)
				{
					prevDecorate += encoding == Encoding.BeforeZero ? (int)reader.ReadVarint() : reader.ReadSigned();
					reader.Write((uint)prevDecorate);
					words++;
				}
				if (op == SpvOp.MemberDecorate && encoding != Encoding.BeforeZero)
				{
					ReadMembers(ref reader, (uint)prevDecorate);
					continue;
				}

				var isSigned = info.deltaFromResult < 0 || encoding != Encoding.BeforeZero;
				for (var i = Math.Abs(info.deltaFromResult); i > 0 && words < length; i--, words++)
				{
					var id = (uint)(prevResult - (isSigned ? reader.ReadSigned() : (int)reader.ReadVarint()));
					if (defined != null && info.deltaFromResult > 0 && op != SpvOp.FunctionCall && !defined.Contains(id))
					{
						return false;
					}
					reader.Write(id);
				}

				if (wasSwizzle && length <= 9)
				{
					var swizzle = reader.ReadByte();
					for (var i = 0; i < length - 5; i++)
					{
						reader.Write((uint)(swizzle >> (6 - i * 2)) & 3);
					}
					continue;
				}
				for (; words < length && !reader.Failed; words++)
				{
					reader.Write(info.varrest != 0 ? reader.ReadVarint() : reader.ReadWord());
				}
			}
			return reader.IsComplete;
		}

		// all the decorations of a structure come together
		private static void ReadMembers(ref Reader reader, uint structure)
		{
			var count = reader.ReadByte();
			var member = 0u;
			var offset = 0u;
			for (var i = 0; i < count && !reader.Failed; i++)
			{
				member += reader.ReadVarint();
				var decoration = reader.ReadVarint();
				var extra = DecorationExtraOps((int)decoration);
				var length = 4 + (extra < 0 ? reader.ReadVarint() : (uint)extra);
				if (i > 0)
				{
					reader.Write((length << 16) | (uint)SpvOp.MemberDecorate);
					reader.Write(structure);
				}
				reader.Write(member);
				reader.Write(decoration);
				if (decoration == OffsetDecoration)
				{
					offset += reader.ReadVarint();
					reader.Write(offset);
					continue;
				}
				for (var j = 4; j < length && !reader.Failed; j++)
				{
					reader.Write(reader.ReadVarint());
				}
			}
		}

		private const uint OffsetDecoration = 35;

		/// <summary>
		/// Remap most common Op codes (Load, Store, Decorate, VectorShuffle etc.) to be in &lt; 16 range, for 
		/// more compact varint encoding. This basically swaps rarely used op values that are &lt; 16 with the
		/// ones that are common.
		/// </summary>
		private static SpvOp RemapOp(SpvOp op)
		{
			switch (op)
			{
				// 0: 24%
				case SpvOp.Decorate:
					return SpvOp.Nop;
				case SpvOp.Nop:
					return SpvOp.Decorate;

				// 1: 17%
				case SpvOp.Load:
					return SpvOp.Undef;
				case SpvOp.Undef:
					return SpvOp.Load;

				// 2: 9%
				case SpvOp.Store:
					return SpvOp.SourceContinued;
				case SpvOp.SourceContinued:
					return SpvOp.Store;

				// 3: 7.2%
				case SpvOp.AccessChain:
					return SpvOp.Source;
				case SpvOp.Source:
					return SpvOp.AccessChain;

				// 4: 5.0%
				// Name - already small enum value - 5: 4.4%
				// MemberName - already small enum value - 6: 2.9% 
				case SpvOp.VectorShuffle:
					return SpvOp.SourceExtension;
				case SpvOp.SourceExtension:
					return SpvOp.VectorShuffle;

				// 7: 4.0%
				case SpvOp.MemberDecorate:
					return SpvOp.String;
				case SpvOp.String:
					return SpvOp.MemberDecorate;

				// 8: 0.9%
				case SpvOp.Label:
					return SpvOp.Line;
				case SpvOp.Line:
					return SpvOp.Label;

				// 9: 3.9%
				case SpvOp.Variable:
					return (SpvOp)9;
				case (SpvOp)9:
					return SpvOp.Variable;

				// 10: 3.9%
				case SpvOp.FMul:
					return SpvOp.Extension;
				case SpvOp.Extension:
					return SpvOp.FMul;

				// 11: 2.5%
				// ExtInst - already small enum value - 12: 1.2%
				// VectorShuffleCompact - already small enum value - used for compact shuffle encoding
				case SpvOp.FAdd:
					return SpvOp.ExtInstImport;
				case SpvOp.ExtInstImport:
					return SpvOp.FAdd;

				// 14: 2.2%
				case SpvOp.TypePointer:
					return SpvOp.MemoryModel;
				case SpvOp.MemoryModel:
					return SpvOp.TypePointer;

				// 15: 1.1%
				case SpvOp.FNegate:
					return SpvOp.EntryPoint;
				case SpvOp.EntryPoint:
					return SpvOp.FNegate;
			}
			return op;
		}

		private static uint DecodeLen(SpvOp op, uint len)
		{
			len++;
			switch (op)
			{
				case SpvOp.VectorShuffle:
					len += 4;
					break;
				case SpvOp.VectorShuffleCompact:
					len += 4;
					break;
				case SpvOp.Decorate:
					len += 2;
					break;
				case SpvOp.Load:
					len += 3;
					break;
				case SpvOp.AccessChain:
					len += 3;
					break;
			}
			return len;
		}

		private static int DecorationExtraOps(int dec)
		{
			// RelaxedPrecision, Block..ColMajor
			if (dec == 0 || (dec >= 2 && dec <= 5))
			{
				return 0;
			}
			// Stream..XfbStride
			if (dec >= 29 && dec <= 37)
			{
				return 1;
			}

			// unknown, encode length
			return -1;
		}
	}
}
