namespace AnimeStudio
{
    public readonly struct ObjectInfo
    {
        public readonly long m_PathID;
        public readonly long byteStart;
        public readonly uint byteSize;
        public readonly int typeID;
        public readonly int classID;
        public readonly int Index;
        // null when the file was parked
        public readonly SerializedType serializedType;

        public ObjectInfo(int index, long pathID, long byteStart, uint byteSize, int typeID, int classID, SerializedType serializedType)
        {
            Index = index;
            m_PathID = pathID;
            this.byteStart = byteStart;
            this.byteSize = byteSize;
            this.typeID = typeID;
            this.classID = classID;
            this.serializedType = serializedType;
        }

        public override string ToString() => $"PathID: {m_PathID} | classID: {classID} | typeID: {typeID} | byteStart: 0x{byteStart:X8} | byteSize: 0x{byteSize:X8}";
    }
}
