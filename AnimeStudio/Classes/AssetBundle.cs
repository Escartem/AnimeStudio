using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace AnimeStudio
{
    public class AssetInfo
    {
        public int preloadIndex;
        public int preloadSize;
        public PPtr<Object> asset;

        public AssetInfo(ref FieldReader f)
        {
            preloadIndex = f.Int32("preloadIndex");
            preloadSize = f.Int32("preloadSize");
            asset = f.PPtr<Object>("asset");
        }
    }

    public sealed class AssetBundle : NamedObject
    {
        public List<PPtr<Object>> m_PreloadTable;
        public List<KeyValuePair<string, AssetInfo>> m_Container;

        public AssetBundle(ObjectReader reader) : base(reader)
        {
            ref var f = ref reader.Fields;
            m_PreloadTable = f.PPtrList<Object>("m_PreloadTable");
            m_Container = f.List("m_Container", static (ref FieldReader e) => new KeyValuePair<string, AssetInfo>(e.String("first"), e.Struct("second", static (ref FieldReader a) => new AssetInfo(ref a))));
        }
    }
}
