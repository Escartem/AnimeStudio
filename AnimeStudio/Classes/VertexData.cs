using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace AnimeStudio
{
    public class StreamInfo
    {
        public uint channelMask;
        public uint offset;
        public uint stride;
        public uint align;
        public byte dividerOp;
        public ushort frequency;

        public StreamInfo() { }

        public StreamInfo(ref FieldReader f)
        {
            channelMask = f.UInt32("channelMask");
            offset = f.UInt32("offset");
            stride = (uint)f.Integer("stride");
            if (f.Has("align"))
            {
                align = f.UInt32("align");
            }
            else
            {
                dividerOp = f.Byte("dividerOp");
                frequency = f.UInt16("frequency");
            }
        }
    }

    public class ChannelInfo
    {
        public byte stream;
        public byte offset;
        public byte format;
        public byte dimension;

        public ChannelInfo() { }

        public ChannelInfo(ref FieldReader f)
        {
            stream = f.Byte("stream");
            offset = f.Byte("offset");
            format = f.Byte("format");
            dimension = (byte)(f.Byte("dimension") & 0xF);
        }
    }

    public class VertexData
    {
        public uint m_CurrentChannels;
        public uint m_VertexCount;
        public List<ChannelInfo> m_Channels;
        public List<StreamInfo> m_Streams;
        public byte[] m_DataSize;

        public VertexData(ref FieldReader f, int[] version)
        {
            if (f.Has("m_CurrentChannels"))
                m_CurrentChannels = (uint)f.Integer("m_CurrentChannels");
            m_VertexCount = f.UInt32("m_VertexCount");
            if (f.Has("m_Channels"))
                m_Channels = f.List("m_Channels", static (ref FieldReader e) => new ChannelInfo(ref e));
            if (f.Has("m_Streams"))
            {
                m_Streams = f.List("m_Streams", static (ref FieldReader e) => new StreamInfo(ref e));
            }
            else if (f.Has("m_Streams[0]"))
            {
                m_Streams = new List<StreamInfo>();
                for (int i = 0; i < 4; i++)
                    m_Streams.Add(f.Struct($"m_Streams[{i}]", static (ref FieldReader s) => new StreamInfo(ref s)));
                GetChannels(version);
            }
            else
            {
                GetStreams(version);
            }
            m_DataSize = f.Bytes("m_DataSize");
        }

        private void GetStreams(int[] version)
        {
            var streamCount = m_Channels.Count == 0 ? 0 : m_Channels.Max(x => x.stream) + 1;
            m_Streams = new List<StreamInfo>();
            uint offset = 0;
            for (int s = 0; s < streamCount; s++)
            {
                uint chnMask = 0;
                uint stride = 0;
                for (int chn = 0; chn < m_Channels.Count; chn++)
                {
                    var m_Channel = m_Channels[chn];
                    if (m_Channel.stream == s)
                    {
                        if (m_Channel.dimension > 0)
                        {
                            chnMask |= 1u << chn;
                            stride += m_Channel.dimension * MeshHelper.GetFormatSize(MeshHelper.ToVertexFormat(m_Channel.format, version));
                        }
                    }
                }
                m_Streams.Add(new StreamInfo
                {
                    channelMask = chnMask,
                    offset = offset,
                    stride = stride,
                    dividerOp = 0,
                    frequency = 0
                });
                offset += m_VertexCount * stride;
                //static size_t AlignStreamSize (size_t size) { return (size + (kVertexStreamAlign-1)) & ~(kVertexStreamAlign-1); }
                offset = (offset + (16u - 1u)) & ~(16u - 1u);
            }
        }

        private void GetChannels(int[] version)
        {
            m_Channels = new List<ChannelInfo>(6);
            for (int i = 0; i < 6; i++)
            {
                m_Channels.Add(new ChannelInfo());
            }
            for (var s = 0; s < m_Streams.Count; s++)
            {
                var m_Stream = m_Streams[s];
                var channelMask = new BitArray(new[] { (int)m_Stream.channelMask });
                byte offset = 0;
                for (int i = 0; i < 6; i++)
                {
                    if (channelMask.Get(i))
                    {
                        var m_Channel = m_Channels[i];
                        m_Channel.stream = (byte)s;
                        m_Channel.offset = offset;
                        switch (i)
                        {
                            case 0: //kShaderChannelVertex
                            case 1: //kShaderChannelNormal
                                m_Channel.format = 0; //kChannelFormatFloat
                                m_Channel.dimension = 3;
                                break;
                            case 2: //kShaderChannelColor
                                m_Channel.format = 2; //kChannelFormatColor
                                m_Channel.dimension = 4;
                                break;
                            case 3: //kShaderChannelTexCoord0
                            case 4: //kShaderChannelTexCoord1
                                m_Channel.format = 0; //kChannelFormatFloat
                                m_Channel.dimension = 2;
                                break;
                            case 5: //kShaderChannelTangent
                                m_Channel.format = 0; //kChannelFormatFloat
                                m_Channel.dimension = 4;
                                break;
                        }
                        offset += (byte)(m_Channel.dimension * MeshHelper.GetFormatSize(MeshHelper.ToVertexFormat(m_Channel.format, version)));
                    }
                }
            }
        }
    }
}
