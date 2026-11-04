// generated from reference exports of the FBX SDK, the same from 7.1 to 7.5

namespace AnimeStudio.FbxExport
{
    internal static class FbxTemplates
    {
        public static FbxRecord Get(string name) => name switch
        {
            "FbxNode" => FbxNode(),
            "FbxNull" => FbxNull(),
            "FbxSkeleton" => FbxSkeleton(),
            "FbxCluster" => FbxCluster(),
            "FbxMesh" => FbxMesh(),
            "FbxSurfacePhong" => FbxSurfacePhong(),
            "FbxFileTexture" => FbxFileTexture(),
            "FbxVideo" => FbxVideo(),
            "FbxAnimStack" => FbxAnimStack(),
            "FbxAnimLayer" => FbxAnimLayer(),
            "FbxAnimCurveNode" => FbxAnimCurveNode(),
            _ => null,
        };

        private static FbxRecord FbxNode()
        {
            var t = new FbxRecord("PropertyTemplate", "FbxNode");
            var r1 = t.Child("Properties70");
            r1.Child("P", "QuaternionInterpolate", "enum", "", "", 0);
            r1.Child("P", "RotationOffset", "Vector3D", "Vector", "", 0.0d, 0.0d, 0.0d);
            r1.Child("P", "RotationPivot", "Vector3D", "Vector", "", 0.0d, 0.0d, 0.0d);
            r1.Child("P", "ScalingOffset", "Vector3D", "Vector", "", 0.0d, 0.0d, 0.0d);
            r1.Child("P", "ScalingPivot", "Vector3D", "Vector", "", 0.0d, 0.0d, 0.0d);
            r1.Child("P", "TranslationActive", "bool", "", "", 0);
            r1.Child("P", "TranslationMin", "Vector3D", "Vector", "", 0.0d, 0.0d, 0.0d);
            r1.Child("P", "TranslationMax", "Vector3D", "Vector", "", 0.0d, 0.0d, 0.0d);
            r1.Child("P", "TranslationMinX", "bool", "", "", 0);
            r1.Child("P", "TranslationMinY", "bool", "", "", 0);
            r1.Child("P", "TranslationMinZ", "bool", "", "", 0);
            r1.Child("P", "TranslationMaxX", "bool", "", "", 0);
            r1.Child("P", "TranslationMaxY", "bool", "", "", 0);
            r1.Child("P", "TranslationMaxZ", "bool", "", "", 0);
            r1.Child("P", "RotationOrder", "enum", "", "", 0);
            r1.Child("P", "RotationSpaceForLimitOnly", "bool", "", "", 0);
            r1.Child("P", "RotationStiffnessX", "double", "Number", "", 0.0d);
            r1.Child("P", "RotationStiffnessY", "double", "Number", "", 0.0d);
            r1.Child("P", "RotationStiffnessZ", "double", "Number", "", 0.0d);
            r1.Child("P", "AxisLen", "double", "Number", "", 10.0d);
            r1.Child("P", "PreRotation", "Vector3D", "Vector", "", 0.0d, 0.0d, 0.0d);
            r1.Child("P", "PostRotation", "Vector3D", "Vector", "", 0.0d, 0.0d, 0.0d);
            r1.Child("P", "RotationActive", "bool", "", "", 0);
            r1.Child("P", "RotationMin", "Vector3D", "Vector", "", 0.0d, 0.0d, 0.0d);
            r1.Child("P", "RotationMax", "Vector3D", "Vector", "", 0.0d, 0.0d, 0.0d);
            r1.Child("P", "RotationMinX", "bool", "", "", 0);
            r1.Child("P", "RotationMinY", "bool", "", "", 0);
            r1.Child("P", "RotationMinZ", "bool", "", "", 0);
            r1.Child("P", "RotationMaxX", "bool", "", "", 0);
            r1.Child("P", "RotationMaxY", "bool", "", "", 0);
            r1.Child("P", "RotationMaxZ", "bool", "", "", 0);
            r1.Child("P", "InheritType", "enum", "", "", 0);
            r1.Child("P", "ScalingActive", "bool", "", "", 0);
            r1.Child("P", "ScalingMin", "Vector3D", "Vector", "", 0.0d, 0.0d, 0.0d);
            r1.Child("P", "ScalingMax", "Vector3D", "Vector", "", 1.0d, 1.0d, 1.0d);
            r1.Child("P", "ScalingMinX", "bool", "", "", 0);
            r1.Child("P", "ScalingMinY", "bool", "", "", 0);
            r1.Child("P", "ScalingMinZ", "bool", "", "", 0);
            r1.Child("P", "ScalingMaxX", "bool", "", "", 0);
            r1.Child("P", "ScalingMaxY", "bool", "", "", 0);
            r1.Child("P", "ScalingMaxZ", "bool", "", "", 0);
            r1.Child("P", "GeometricTranslation", "Vector3D", "Vector", "", 0.0d, 0.0d, 0.0d);
            r1.Child("P", "GeometricRotation", "Vector3D", "Vector", "", 0.0d, 0.0d, 0.0d);
            r1.Child("P", "GeometricScaling", "Vector3D", "Vector", "", 1.0d, 1.0d, 1.0d);
            r1.Child("P", "MinDampRangeX", "double", "Number", "", 0.0d);
            r1.Child("P", "MinDampRangeY", "double", "Number", "", 0.0d);
            r1.Child("P", "MinDampRangeZ", "double", "Number", "", 0.0d);
            r1.Child("P", "MaxDampRangeX", "double", "Number", "", 0.0d);
            r1.Child("P", "MaxDampRangeY", "double", "Number", "", 0.0d);
            r1.Child("P", "MaxDampRangeZ", "double", "Number", "", 0.0d);
            r1.Child("P", "MinDampStrengthX", "double", "Number", "", 0.0d);
            r1.Child("P", "MinDampStrengthY", "double", "Number", "", 0.0d);
            r1.Child("P", "MinDampStrengthZ", "double", "Number", "", 0.0d);
            r1.Child("P", "MaxDampStrengthX", "double", "Number", "", 0.0d);
            r1.Child("P", "MaxDampStrengthY", "double", "Number", "", 0.0d);
            r1.Child("P", "MaxDampStrengthZ", "double", "Number", "", 0.0d);
            r1.Child("P", "PreferedAngleX", "double", "Number", "", 0.0d);
            r1.Child("P", "PreferedAngleY", "double", "Number", "", 0.0d);
            r1.Child("P", "PreferedAngleZ", "double", "Number", "", 0.0d);
            r1.Child("P", "LookAtProperty", "object", "", "");
            r1.Child("P", "UpVectorProperty", "object", "", "");
            r1.Child("P", "Show", "bool", "", "", 1);
            r1.Child("P", "NegativePercentShapeSupport", "bool", "", "", 1);
            r1.Child("P", "DefaultAttributeIndex", "int", "Integer", "", -1);
            r1.Child("P", "Freeze", "bool", "", "", 0);
            r1.Child("P", "LODBox", "bool", "", "", 0);
            r1.Child("P", "Lcl Translation", "Lcl Translation", "", "A", 0.0d, 0.0d, 0.0d);
            r1.Child("P", "Lcl Rotation", "Lcl Rotation", "", "A", 0.0d, 0.0d, 0.0d);
            r1.Child("P", "Lcl Scaling", "Lcl Scaling", "", "A", 1.0d, 1.0d, 1.0d);
            r1.Child("P", "Visibility", "Visibility", "", "A", 1.0d);
            r1.Child("P", "Visibility Inheritance", "Visibility Inheritance", "", "", 1);
            return t;
        }

        private static FbxRecord FbxNull()
        {
            var t = new FbxRecord("PropertyTemplate", "FbxNull");
            var r1 = t.Child("Properties70");
            r1.Child("P", "Color", "ColorRGB", "Color", "", 0.80000000000000004d, 0.80000000000000004d, 0.80000000000000004d);
            r1.Child("P", "Size", "double", "Number", "", 100.0d);
            r1.Child("P", "Look", "enum", "", "", 1);
            return t;
        }

        private static FbxRecord FbxSkeleton()
        {
            var t = new FbxRecord("PropertyTemplate", "FbxSkeleton");
            var r1 = t.Child("Properties70");
            r1.Child("P", "Color", "ColorRGB", "Color", "", 0.80000000000000004d, 0.80000000000000004d, 0.80000000000000004d);
            r1.Child("P", "Size", "double", "Number", "", 100.0d);
            r1.Child("P", "LimbLength", "double", "Number", "H", 1.0d);
            return t;
        }

        private static FbxRecord FbxCluster()
        {
            var t = new FbxRecord("PropertyTemplate", "FbxCluster");
            var r1 = t.Child("Properties70");
            r1.Child("P", "SrcModelReference", "object", "", "");
            return t;
        }

        private static FbxRecord FbxMesh()
        {
            var t = new FbxRecord("PropertyTemplate", "FbxMesh");
            var r1 = t.Child("Properties70");
            r1.Child("P", "Color", "ColorRGB", "Color", "", 0.80000000000000004d, 0.80000000000000004d, 0.80000000000000004d);
            r1.Child("P", "BBoxMin", "Vector3D", "Vector", "", 0.0d, 0.0d, 0.0d);
            r1.Child("P", "BBoxMax", "Vector3D", "Vector", "", 0.0d, 0.0d, 0.0d);
            r1.Child("P", "Primary Visibility", "bool", "", "", 1);
            r1.Child("P", "Casts Shadows", "bool", "", "", 1);
            r1.Child("P", "Receive Shadows", "bool", "", "", 1);
            return t;
        }

        private static FbxRecord FbxSurfacePhong()
        {
            var t = new FbxRecord("PropertyTemplate", "FbxSurfacePhong");
            var r1 = t.Child("Properties70");
            r1.Child("P", "ShadingModel", "KString", "", "", "Phong");
            r1.Child("P", "MultiLayer", "bool", "", "", 0);
            r1.Child("P", "EmissiveColor", "Color", "", "A", 0.0d, 0.0d, 0.0d);
            r1.Child("P", "EmissiveFactor", "Number", "", "A", 1.0d);
            r1.Child("P", "AmbientColor", "Color", "", "A", 0.20000000000000001d, 0.20000000000000001d, 0.20000000000000001d);
            r1.Child("P", "AmbientFactor", "Number", "", "A", 1.0d);
            r1.Child("P", "DiffuseColor", "Color", "", "A", 0.80000000000000004d, 0.80000000000000004d, 0.80000000000000004d);
            r1.Child("P", "DiffuseFactor", "Number", "", "A", 1.0d);
            r1.Child("P", "Bump", "Vector3D", "Vector", "", 0.0d, 0.0d, 0.0d);
            r1.Child("P", "NormalMap", "Vector3D", "Vector", "", 0.0d, 0.0d, 0.0d);
            r1.Child("P", "BumpFactor", "double", "Number", "", 1.0d);
            r1.Child("P", "TransparentColor", "Color", "", "A", 0.0d, 0.0d, 0.0d);
            r1.Child("P", "TransparencyFactor", "Number", "", "A", 0.0d);
            r1.Child("P", "DisplacementColor", "ColorRGB", "Color", "", 0.0d, 0.0d, 0.0d);
            r1.Child("P", "DisplacementFactor", "double", "Number", "", 1.0d);
            r1.Child("P", "VectorDisplacementColor", "ColorRGB", "Color", "", 0.0d, 0.0d, 0.0d);
            r1.Child("P", "VectorDisplacementFactor", "double", "Number", "", 1.0d);
            r1.Child("P", "SpecularColor", "Color", "", "A", 0.20000000000000001d, 0.20000000000000001d, 0.20000000000000001d);
            r1.Child("P", "SpecularFactor", "Number", "", "A", 1.0d);
            r1.Child("P", "ShininessExponent", "Number", "", "A", 20.0d);
            r1.Child("P", "ReflectionColor", "Color", "", "A", 0.0d, 0.0d, 0.0d);
            r1.Child("P", "ReflectionFactor", "Number", "", "A", 1.0d);
            return t;
        }

        private static FbxRecord FbxFileTexture()
        {
            var t = new FbxRecord("PropertyTemplate", "FbxFileTexture");
            var r1 = t.Child("Properties70");
            r1.Child("P", "TextureTypeUse", "enum", "", "", 0);
            r1.Child("P", "Texture alpha", "Number", "", "A", 1.0d);
            r1.Child("P", "CurrentMappingType", "enum", "", "", 0);
            r1.Child("P", "WrapModeU", "enum", "", "", 0);
            r1.Child("P", "WrapModeV", "enum", "", "", 0);
            r1.Child("P", "UVSwap", "bool", "", "", 0);
            r1.Child("P", "PremultiplyAlpha", "bool", "", "", 1);
            r1.Child("P", "Translation", "Vector", "", "A", 0.0d, 0.0d, 0.0d);
            r1.Child("P", "Rotation", "Vector", "", "A", 0.0d, 0.0d, 0.0d);
            r1.Child("P", "Scaling", "Vector", "", "A", 1.0d, 1.0d, 1.0d);
            r1.Child("P", "TextureRotationPivot", "Vector3D", "Vector", "", 0.0d, 0.0d, 0.0d);
            r1.Child("P", "TextureScalingPivot", "Vector3D", "Vector", "", 0.0d, 0.0d, 0.0d);
            r1.Child("P", "CurrentTextureBlendMode", "enum", "", "", 1);
            r1.Child("P", "UVSet", "KString", "", "", "default");
            r1.Child("P", "UseMaterial", "bool", "", "", 0);
            r1.Child("P", "UseMipMap", "bool", "", "", 0);
            return t;
        }

        private static FbxRecord FbxVideo()
        {
            var t = new FbxRecord("PropertyTemplate", "FbxVideo");
            var r1 = t.Child("Properties70");
            r1.Child("P", "Path", "KString", "XRefUrl", "", "");
            r1.Child("P", "RelPath", "KString", "XRefUrl", "", "");
            r1.Child("P", "Color", "ColorRGB", "Color", "", 0.80000000000000004d, 0.80000000000000004d, 0.80000000000000004d);
            r1.Child("P", "ClipIn", "KTime", "Time", "", 0L);
            r1.Child("P", "ClipOut", "KTime", "Time", "", 0L);
            r1.Child("P", "Offset", "KTime", "Time", "", 0L);
            r1.Child("P", "PlaySpeed", "double", "Number", "", 0.0d);
            r1.Child("P", "FreeRunning", "bool", "", "", 0);
            r1.Child("P", "Loop", "bool", "", "", 0);
            r1.Child("P", "Mute", "bool", "", "", 0);
            r1.Child("P", "AccessMode", "enum", "", "", 0);
            r1.Child("P", "ImageSequence", "bool", "", "", 0);
            r1.Child("P", "ImageSequenceOffset", "int", "Integer", "", 0);
            r1.Child("P", "FrameRate", "double", "Number", "", 0.0d);
            r1.Child("P", "LastFrame", "int", "Integer", "", 0);
            r1.Child("P", "Width", "int", "Integer", "", 0);
            r1.Child("P", "Height", "int", "Integer", "", 0);
            r1.Child("P", "StartFrame", "int", "Integer", "", 0);
            r1.Child("P", "StopFrame", "int", "Integer", "", 0);
            r1.Child("P", "InterlaceMode", "enum", "", "", 0);
            return t;
        }

        private static FbxRecord FbxAnimStack()
        {
            var t = new FbxRecord("PropertyTemplate", "FbxAnimStack");
            var r1 = t.Child("Properties70");
            r1.Child("P", "Description", "KString", "", "", "");
            r1.Child("P", "LocalStart", "KTime", "Time", "", 0L);
            r1.Child("P", "LocalStop", "KTime", "Time", "", 0L);
            r1.Child("P", "ReferenceStart", "KTime", "Time", "", 0L);
            r1.Child("P", "ReferenceStop", "KTime", "Time", "", 0L);
            return t;
        }

        private static FbxRecord FbxAnimLayer()
        {
            var t = new FbxRecord("PropertyTemplate", "FbxAnimLayer");
            var r1 = t.Child("Properties70");
            r1.Child("P", "Weight", "Number", "", "A", 100.0d);
            r1.Child("P", "Mute", "bool", "", "", 0);
            r1.Child("P", "Solo", "bool", "", "", 0);
            r1.Child("P", "Lock", "bool", "", "", 0);
            r1.Child("P", "Color", "ColorRGB", "Color", "", 0.80000000000000004d, 0.80000000000000004d, 0.80000000000000004d);
            r1.Child("P", "BlendMode", "enum", "", "", 0);
            r1.Child("P", "RotationAccumulationMode", "enum", "", "", 0);
            r1.Child("P", "ScaleAccumulationMode", "enum", "", "", 0);
            r1.Child("P", "BlendModeBypass", "ULongLong", "", "", 0L);
            return t;
        }

        private static FbxRecord FbxAnimCurveNode()
        {
            var t = new FbxRecord("PropertyTemplate", "FbxAnimCurveNode");
            var r1 = t.Child("Properties70");
            r1.Child("P", "d", "Compound", "", "");
            return t;
        }
    }
}
