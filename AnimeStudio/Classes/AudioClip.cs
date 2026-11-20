namespace AnimeStudio
{
    public sealed class AudioClip : NamedObject
    {
        public int m_Format;
        public FMODSoundType m_Type;
        public bool m_3D;
        public bool m_UseHardware;

        //version 5
        public int m_LoadType;
        public int m_Channels;
        public int m_Frequency;
        public int m_BitsPerSample;
        public float m_Length;
        public bool m_IsTrackerFormat;
        public int m_SubsoundIndex;
        public bool m_PreloadAudioData;
        public bool m_LoadInBackground;
        public bool m_Legacy3D;
        public AudioCompressionFormat m_CompressionFormat;

        public string m_Source;
        public long m_Offset; //ulong
        public long m_Size; //ulong
        public ResourceReader m_AudioData;

        public AudioClip(ObjectReader reader) : base(reader)
        {
            ref var f = ref reader.Fields;
            if (f.Has("m_Resource"))
            {
                m_LoadType = f.Int32("m_LoadType");
                m_Channels = f.Int32("m_Channels");
                m_Frequency = f.Int32("m_Frequency");
                m_BitsPerSample = f.Int32("m_BitsPerSample");
                m_Length = f.Single("m_Length");
                m_IsTrackerFormat = f.Bool("m_IsTrackerFormat");
                m_SubsoundIndex = f.Int32("m_SubsoundIndex");
                m_PreloadAudioData = f.Bool("m_PreloadAudioData");
                m_LoadInBackground = f.Bool("m_LoadInBackground");
                m_Legacy3D = f.Bool("m_Legacy3D");
                var resource = f.Struct("m_Resource", static (ref FieldReader s) => new StreamedResource(ref s));
                m_Source = resource.m_Source;
                m_Offset = resource.m_Offset;
                m_Size = resource.m_Size;
                m_CompressionFormat = (AudioCompressionFormat)f.Int32("m_CompressionFormat");
            }
            else
            {
                m_Format = f.Int32("m_Format");
                m_Type = (FMODSoundType)f.Int32("m_Type");
                m_3D = f.Bool("m_3D");
                m_UseHardware = f.Bool("m_UseHardware");
                // streamed clips have an offset in the .resS instead of the data
                var streamable = f.Has("m_Stream");
                f.Raw("m_AudioData");
                m_Size = reader.ReadInt32();
                if (streamable && reader.Remaining != (m_Size + 3 & ~3L))
                {
                    m_Offset = reader.ReadUInt32();
                    m_Source = assetsFile.fullName + ".resS";
                }
            }

            m_AudioData = !string.IsNullOrEmpty(m_Source)
                ? new ResourceReader(m_Source, assetsFile, m_Offset, m_Size)
                : new ResourceReader(reader, reader.BaseStream.Position, m_Size);
        }
    }

    public enum FMODSoundType
    {
        UNKNOWN = 0,
        ACC = 1,
        AIFF = 2,
        ASF = 3,
        AT3 = 4,
        CDDA = 5,
        DLS = 6,
        FLAC = 7,
        FSB = 8,
        GCADPCM = 9,
        IT = 10,
        MIDI = 11,
        MOD = 12,
        MPEG = 13,
        OGGVORBIS = 14,
        PLAYLIST = 15,
        RAW = 16,
        S3M = 17,
        SF2 = 18,
        USER = 19,
        WAV = 20,
        XM = 21,
        XMA = 22,
        VAG = 23,
        AUDIOQUEUE = 24,
        XWMA = 25,
        BCWAV = 26,
        AT9 = 27,
        VORBIS = 28,
        MEDIA_FOUNDATION = 29
    }

    public enum AudioCompressionFormat
    {
        PCM = 0,
        Vorbis = 1,
        ADPCM = 2,
        MP3 = 3,
        PSMVAG = 4,
        HEVAG = 5,
        XMA = 6,
        AAC = 7,
        GCADPCM = 8,
        ATRAC9 = 9
    }
}
