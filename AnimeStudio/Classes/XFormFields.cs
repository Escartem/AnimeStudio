namespace AnimeStudio
{
    // t and s are float4 before 5.4
    public static class XFormFields
    {
        public static XForm Read(ref FieldReader f) => new XForm(f.Vector3("t"), f.Quaternion("q"), f.Vector3("s"));
    }
}
