// generated from reference exports of the FBX SDK
namespace AnimeStudio.FbxExport
{
    internal sealed class P60
    {
        public readonly string Name, Type, Flags;
        public readonly object[] Values;

        public P60(string name, string type, string flags, params object[] values)
        {
            Name = name;
            Type = type;
            Flags = flags;
            Values = values;
        }
    }

    internal static class Fbx6Properties
    {
        internal static readonly P60[] Node =
        {
            new("QuaternionInterpolate", "enum", "", 0),
            new("RotationOffset", "Vector3D", "", 0.0d, 0.0d, 0.0d),
            new("RotationPivot", "Vector3D", "", 0.0d, 0.0d, 0.0d),
            new("ScalingOffset", "Vector3D", "", 0.0d, 0.0d, 0.0d),
            new("ScalingPivot", "Vector3D", "", 0.0d, 0.0d, 0.0d),
            new("TranslationActive", "bool", "", 0),
            new("TranslationMin", "Vector3D", "", 0.0d, 0.0d, 0.0d),
            new("TranslationMax", "Vector3D", "", 0.0d, 0.0d, 0.0d),
            new("TranslationMinX", "bool", "", 0),
            new("TranslationMinY", "bool", "", 0),
            new("TranslationMinZ", "bool", "", 0),
            new("TranslationMaxX", "bool", "", 0),
            new("TranslationMaxY", "bool", "", 0),
            new("TranslationMaxZ", "bool", "", 0),
            new("RotationOrder", "enum", "", 0),
            new("RotationSpaceForLimitOnly", "bool", "", 0),
            new("RotationStiffnessX", "double", "", 0.0d),
            new("RotationStiffnessY", "double", "", 0.0d),
            new("RotationStiffnessZ", "double", "", 0.0d),
            new("AxisLen", "double", "", 10.0d),
            new("PreRotation", "Vector3D", "", 0.0d, 0.0d, 0.0d),
            new("PostRotation", "Vector3D", "", 0.0d, 0.0d, 0.0d),
            new("RotationActive", "bool", "", 0),
            new("RotationMin", "Vector3D", "", 0.0d, 0.0d, 0.0d),
            new("RotationMax", "Vector3D", "", 0.0d, 0.0d, 0.0d),
            new("RotationMinX", "bool", "", 0),
            new("RotationMinY", "bool", "", 0),
            new("RotationMinZ", "bool", "", 0),
            new("RotationMaxX", "bool", "", 0),
            new("RotationMaxY", "bool", "", 0),
            new("RotationMaxZ", "bool", "", 0),
            new("InheritType", "enum", "", 1),
            new("ScalingActive", "bool", "", 0),
            new("ScalingMin", "Vector3D", "", 0.0d, 0.0d, 0.0d),
            new("ScalingMax", "Vector3D", "", 0.0d, 0.0d, 0.0d),
            new("ScalingMinX", "bool", "", 0),
            new("ScalingMinY", "bool", "", 0),
            new("ScalingMinZ", "bool", "", 0),
            new("ScalingMaxX", "bool", "", 0),
            new("ScalingMaxY", "bool", "", 0),
            new("ScalingMaxZ", "bool", "", 0),
            new("GeometricTranslation", "Vector3D", "", 0.0d, 0.0d, 0.0d),
            new("GeometricRotation", "Vector3D", "", 0.0d, 0.0d, 0.0d),
            new("GeometricScaling", "Vector3D", "", 1.0d, 1.0d, 1.0d),
            new("MinDampRangeX", "double", "", 0.0d),
            new("MinDampRangeY", "double", "", 0.0d),
            new("MinDampRangeZ", "double", "", 0.0d),
            new("MaxDampRangeX", "double", "", 0.0d),
            new("MaxDampRangeY", "double", "", 0.0d),
            new("MaxDampRangeZ", "double", "", 0.0d),
            new("MinDampStrengthX", "double", "", 0.0d),
            new("MinDampStrengthY", "double", "", 0.0d),
            new("MinDampStrengthZ", "double", "", 0.0d),
            new("MaxDampStrengthX", "double", "", 0.0d),
            new("MaxDampStrengthY", "double", "", 0.0d),
            new("MaxDampStrengthZ", "double", "", 0.0d),
            new("PreferedAngleX", "double", "", 0.0d),
            new("PreferedAngleY", "double", "", 0.0d),
            new("PreferedAngleZ", "double", "", 0.0d),
            new("LookAtProperty", "object", ""),
            new("UpVectorProperty", "object", ""),
            new("Show", "bool", "", 1),
            new("NegativePercentShapeSupport", "bool", "", 1),
            new("DefaultAttributeIndex", "int", "", 0),
            new("Freeze", "bool", "", 0),
            new("LODBox", "bool", "", 0),
            new("Lcl Translation", "Lcl Translation", "A", 0.0d, 0.0d, 0.0d),
            new("Lcl Rotation", "Lcl Rotation", "A", 0.0d, 0.0d, 0.0d),
            new("Lcl Scaling", "Lcl Scaling", "A", 1.0d, 1.0d, 1.0d),
            new("Visibility", "Visibility", "A", 1.0d),
        };
        internal static readonly P60[] NullAttribute =
        {
            new("Color", "ColorRGB", "N", 0.80000000000000004d, 0.80000000000000004d, 0.80000000000000004d),
            new("Size", "double", "N", 100.0d),
            new("Look", "enum", "N", 0),
        };
        internal static readonly P60[] SkeletonAttribute =
        {
            new("Color", "ColorRGB", "N", 0.80000000000000004d, 0.80000000000000004d, 0.80000000000000004d),
            new("Size", "double", "N", 10.0d),
            new("LimbLength", "double", "HN", 1.0d),
        };
        internal static readonly P60[] MeshAttribute =
        {
            new("Color", "ColorRGB", "N", 0.80000000000000004d, 0.80000000000000004d, 0.80000000000000004d),
            new("BBoxMin", "Vector3D", "N", 0.0d, 0.0d, 0.0d),
            new("BBoxMax", "Vector3D", "N", 0.0d, 0.0d, 0.0d),
            new("Primary Visibility", "bool", "N", 1),
            new("Casts Shadows", "bool", "N", 1),
            new("Receive Shadows", "bool", "N", 1),
        };
        internal static readonly P60[] NullNodeAttribute =
        {
            new("Color", "ColorRGB", "", 0.80000000000000004d, 0.80000000000000004d, 0.80000000000000004d),
            new("Size", "double", "", 100.0d),
            new("Look", "enum", "", 1),
        };
        internal static readonly P60[] SkeletonNodeAttribute =
        {
            new("Color", "ColorRGB", "", 0.80000000000000004d, 0.80000000000000004d, 0.80000000000000004d),
            new("Size", "double", "", 10.0d),
            new("LimbLength", "double", "H", 1.0d),
        };
        internal static readonly P60[] Material =
        {
            new("ShadingModel", "KString", "", "Phong"),
            new("MultiLayer", "bool", "", 0),
            new("EmissiveColor", "Color", "A", 0.0d, 0.0d, 0.0d),
            new("EmissiveFactor", "Number", "A", 1.0d),
            new("AmbientColor", "Color", "A", 0.20000000298023224d, 0.20000000298023224d, 0.20000000298023224d),
            new("AmbientFactor", "Number", "A", 1.0d),
            new("DiffuseColor", "Color", "A", 0.80000001192092896d, 0.80000001192092896d, 0.80000001192092896d),
            new("DiffuseFactor", "Number", "A", 1.0d),
            new("Bump", "Vector3D", "", 0.0d, 0.0d, 0.0d),
            new("NormalMap", "Vector3D", "", 0.0d, 0.0d, 0.0d),
            new("BumpFactor", "double", "", 1.0d),
            new("TransparentColor", "Color", "A", 0.0d, 0.0d, 0.0d),
            new("TransparencyFactor", "Number", "A", 0.0d),
            new("DisplacementColor", "ColorRGB", "", 0.0d, 0.0d, 0.0d),
            new("DisplacementFactor", "double", "", 1.0d),
            new("VectorDisplacementColor", "ColorRGB", "", 0.0d, 0.0d, 0.0d),
            new("VectorDisplacementFactor", "double", "", 1.0d),
            new("SpecularColor", "Color", "A", 0.20000000298023224d, 0.20000000298023224d, 0.20000000298023224d),
            new("SpecularFactor", "Number", "A", 1.0d),
            new("ShininessExponent", "Number", "A", 20.0d),
            new("ReflectionColor", "Color", "A", 0.0d, 0.0d, 0.0d),
            new("ReflectionFactor", "Number", "A", 1.0d),
            new("Emissive", "Vector3D", "", 0.0d, 0.0d, 0.0d),
            new("Ambient", "Vector3D", "", 0.20000000298023224d, 0.20000000298023224d, 0.20000000298023224d),
            new("Diffuse", "Vector3D", "", 0.80000001192092896d, 0.80000001192092896d, 0.80000001192092896d),
            new("Specular", "Vector3D", "", 0.20000000298023224d, 0.20000000298023224d, 0.20000000298023224d),
            new("Shininess", "double", "", 20.0d),
            new("Opacity", "double", "", 1.0d),
            new("Reflectivity", "double", "", 0.0d),
        };
        internal static readonly P60[] Texture =
        {
            new("TextureTypeUse", "enum", "", 0),
            new("Texture alpha", "Number", "A", 1.0d),
            new("CurrentMappingType", "enum", "", 0),
            new("WrapModeU", "enum", "", 0),
            new("WrapModeV", "enum", "", 0),
            new("UVSwap", "bool", "", 0),
            new("PremultiplyAlpha", "bool", "", 1),
            new("Translation", "Vector", "A", 0.0d, 0.0d, 0.0d),
            new("Rotation", "Vector", "A", 0.0d, 0.0d, 0.0d),
            new("Scaling", "Vector", "A", 1.0d, 1.0d, 1.0d),
            new("TextureRotationPivot", "Vector3D", "", 0.0d, 0.0d, 0.0d),
            new("TextureScalingPivot", "Vector3D", "", 0.0d, 0.0d, 0.0d),
            new("CurrentTextureBlendMode", "enum", "", 1),
            new("UVSet", "KString", "", "default"),
            new("UseMaterial", "bool", "", 1),
            new("UseMipMap", "bool", "", 0),
        };
        internal static readonly P60[] Video =
        {
            new("Path", "KString", "", "Avatar_Kafka_00_Body_Cool_Ramp.png"),
            new("RelPath", "KString", "", "Avatar_Kafka_00_Body_Cool_Ramp.png"),
            new("Color", "ColorRGB", "", 0.80000000000000004d, 0.80000000000000004d, 0.80000000000000004d),
            new("ClipIn", "KTime", "", 0L),
            new("ClipOut", "KTime", "", 0L),
            new("Offset", "KTime", "", 0L),
            new("PlaySpeed", "double", "", 0.0d),
            new("FreeRunning", "bool", "", 0),
            new("Loop", "bool", "", 0),
            new("Mute", "bool", "", 0),
            new("AccessMode", "enum", "", 0),
            new("ImageSequence", "bool", "", 0),
            new("ImageSequenceOffset", "int", "", 0),
            new("FrameRate", "double", "", 0.0d),
            new("LastFrame", "int", "", 0),
            new("Width", "int", "", 0),
            new("Height", "int", "", 0),
            new("StartFrame", "int", "", 0),
            new("StopFrame", "int", "", 0),
            new("InterlaceMode", "enum", "", 0),
        };
        internal static readonly P60[] GlobalSettings =
        {
            new("UpAxis", "int", "", 1),
            new("UpAxisSign", "int", "", 1),
            new("FrontAxis", "int", "", 2),
            new("FrontAxisSign", "int", "", 1),
            new("CoordAxis", "int", "", 0),
            new("CoordAxisSign", "int", "", 1),
            new("OriginalUpAxis", "int", "", -1),
            new("OriginalUpAxisSign", "int", "", 1),
            new("UnitScaleFactor", "double", "", 1.0d),
            new("OriginalUnitScaleFactor", "double", "", 1.0d),
            new("AmbientColor", "ColorRGB", "", 0.0d, 0.0d, 0.0d),
            new("DefaultCamera", "KString", "", "Producer Perspective"),
            new("TimeMode", "enum", "", 3),
            new("TimeProtocol", "enum", "", 2),
            new("SnapOnFrameMode", "enum", "", 0),
            new("TimeSpanStart", "KTime", "", 0L),
            new("TimeSpanStop", "KTime", "", 46186158000L),
            new("CustomFrameRate", "double", "", -1.0d),
        };
        internal static readonly P60[] SceneInfo =
        {
            new("DocumentUrl", "KString", "", "Avatar_Kafka_00.fbx"),
            new("SrcDocumentUrl", "KString", "", "Avatar_Kafka_00.fbx"),
            new("Original", "Compound", ""),
            new("Original|ApplicationVendor", "KString", "", ""),
            new("Original|ApplicationName", "KString", "", ""),
            new("Original|ApplicationVersion", "KString", "", ""),
            new("Original|DateTime_GMT", "DateTime", "", ""),
            new("Original|FileName", "KString", "", ""),
            new("LastSaved", "Compound", ""),
            new("LastSaved|ApplicationVendor", "KString", "", ""),
            new("LastSaved|ApplicationName", "KString", "", ""),
            new("LastSaved|ApplicationVersion", "KString", "", ""),
            new("LastSaved|DateTime_GMT", "DateTime", "", ""),
        };
        internal static readonly P60[] Cluster =
        {
            new("SrcModelReference", "object", ""),
        };
    }
}
