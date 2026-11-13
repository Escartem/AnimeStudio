using System.Collections.Generic;

namespace AnimeStudio
{
    public class Index
    {
        public PPtr<Object> Object;
        public ulong Size;

        public Index(ref FieldReader f)
        {
            Object = new PPtr<Object>(f.Int32("m_FileID"), f.Integer("m_PathID"), f.Object.assetsFile);
            Size = f.UInt64("m_FileSize");
        }
    }

    public sealed class IndexObject : NamedObject
    {
        public int Count;
        public List<KeyValuePair<string, Index>> AssetMap;

        public override string Name => "IndexObject";

        public IndexObject(ObjectReader reader) : base(reader)
        {
            // strings, or 32 bit hashes on HYG
            AssetMap = reader.Fields.List("m_AssetIndex", static (ref FieldReader e) => new KeyValuePair<string, Index>(
                e.TypeOf("first") == "string" ? e.String("first") : e.UInt32("first").ToString("x8"),
                e.Struct("second", static (ref FieldReader i) => new Index(ref i))));
            Count = AssetMap.Count;
        }
    } 
}
