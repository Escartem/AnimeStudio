using System;
using Newtonsoft.Json;
using System.Collections.Generic;

namespace AnimeStudio
{
    public class UnityTexEnv
    {
        public PPtr<Texture> m_Texture;
        public Vector2 m_Scale;
        public Vector2 m_Offset;

        public UnityTexEnv(ref FieldReader f)
        {
            m_Texture = f.PPtr<Texture>("m_Texture");
            m_Scale = f.Vector2("m_Scale");
            m_Offset = f.Vector2("m_Offset");
        }
    }

    public class UnityPropertySheet
    {
        [JsonConverter(typeof(KVPConverter<UnityTexEnv>))]
        public List<KeyValuePair<string, UnityTexEnv>> m_TexEnvs;
        [JsonConverter(typeof(KVPConverter<int>))]
        public List<KeyValuePair<string, int>> m_Ints;
        [JsonConverter(typeof(KVPConverter<float>))]
        public List<KeyValuePair<string, float>> m_Floats;
        [JsonConverter(typeof(KVPConverter<Color>))]
        public List<KeyValuePair<string, Color>> m_Colors;

        public UnityPropertySheet(ref FieldReader f)
        {
            m_TexEnvs = f.List("m_TexEnvs", static (ref FieldReader e) => new KeyValuePair<string, UnityTexEnv>(e.String("first"), e.Struct("second", static (ref FieldReader t) => new UnityTexEnv(ref t))));
            if (f.Has("m_Ints"))
                m_Ints = f.List("m_Ints", static (ref FieldReader e) => new KeyValuePair<string, int>(e.String("first"), e.Int32("second")));
            m_Floats = f.List("m_Floats", static (ref FieldReader e) => new KeyValuePair<string, float>(e.String("first"), e.Single("second")));
            m_Colors = f.List("m_Colors", static (ref FieldReader e) => new KeyValuePair<string, Color>(e.String("first"), e.Color("second")));
        }
    }

    public sealed class Material : NamedObject
    {
        public PPtr<Shader> m_Shader;
        public UnityPropertySheet m_SavedProperties;

        public Material(ObjectReader reader) : base(reader)
        {
            ref var f = ref reader.Fields;
            m_Shader = f.PPtr<Shader>("m_Shader");
            m_SavedProperties = f.Struct("m_SavedProperties", static (ref FieldReader p) => new UnityPropertySheet(ref p));
        }
    }
}
