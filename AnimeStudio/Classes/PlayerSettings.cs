namespace AnimeStudio
{
    public sealed class PlayerSettings : Object
    {
        public string companyName;
        public string productName;

        public PlayerSettings(ObjectReader reader) : base(reader)
        {
            ref var f = ref reader.Fields;
            companyName = f.String("companyName");
            productName = f.String("productName");
        }
    }
}
