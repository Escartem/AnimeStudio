namespace AnimeStudio
{
    // the property a binding animates, like Unity writes it in clips
    internal sealed class CustomCurveResolver
    {
        private readonly AnimationClip clip;
        private readonly ClipNames names;
        private readonly AssemblyLoader assemblies;

        public CustomCurveResolver(AnimationClip clip, ClipNames names, AssemblyLoader assemblies)
        {
            this.clip = clip;
            this.names = names;
            this.assemblies = assemblies;
        }

        public string ToAttributeName(GenericBinding binding, string path)
        {
            var type = (BindingCustomType)binding.customType;
            var attribute = binding.attribute;
            switch (type)
            {
                case BindingCustomType.BlendShape:
                    return "blendShape." + (names.ShapeOf(clip, path, attribute) ?? attribute.ToString());

                case BindingCustomType.Renderer:
                    return $"m_Materials.Array.data[{attribute}]";

                case BindingCustomType.RendererMaterial:
                    {
                        const string Prefix = "material.";
                        if (names.MaterialPropertyOf(clip, path, attribute) is not { } property)
                            return Prefix + attribute;
                        if ((attribute & 0x80000000) != 0)
                            return Prefix + property;
                        var parts = (attribute & 0x40000000) != 0 ? "rgba" : "xyzw";
                        return $"{Prefix}{property}.{parts[(int)(attribute >> 28 & 3)]}";
                    }

                case BindingCustomType.SpriteRenderer:
                    if (attribute == 0)
                        return "m_Sprite";
                    break;

                case BindingCustomType.PositionConstraint:
                    {
                        uint property = attribute & 0xF;
                        switch (property)
                        {
                            case 0:
                                return "m_RestTranslation.x";
                            case 1:
                                return "m_RestTranslation.y";
                            case 2:
                                return "m_RestTranslation.z";
                            case 3:
                                return "m_Weight";
                            case 4:
                                return "m_TranslationOffset.x";
                            case 5:
                                return "m_TranslationOffset.y";
                            case 6:
                                return "m_TranslationOffset.z";
                            case 7:
                                return "m_AffectTranslationX";
                            case 8:
                                return "m_AffectTranslationY";
                            case 9:
                                return "m_AffectTranslationZ";
                            case 10:
                                return "m_Active";
                            case 11:
                                return $"m_Sources.Array.data[{attribute >> 8}].sourceTransform";
                            case 12:
                                return $"m_Sources.Array.data[{attribute >> 8}].weight";
                        }
                    }
                    break;

                case BindingCustomType.RotationConstraint:
                    {
                        uint property = attribute & 0xF;
                        switch (property)
                        {
                            case 0:
                                return "m_RestRotation.x";
                            case 1:
                                return "m_RestRotation.y";
                            case 2:
                                return "m_RestRotation.z";
                            case 3:
                                return "m_Weight";
                            case 4:
                                return "m_RotationOffset.x";
                            case 5:
                                return "m_RotationOffset.y";
                            case 6:
                                return "m_RotationOffset.z";
                            case 7:
                                return "m_AffectRotationX";
                            case 8:
                                return "m_AffectRotationY";
                            case 9:
                                return "m_AffectRotationZ";
                            case 10:
                                return "m_Active";
                            case 11:
                                return $"m_Sources.Array.data[{attribute >> 8}].sourceTransform";
                            case 12:
                                return $"m_Sources.Array.data[{attribute >> 8}].weight";
                        }
                    }
                    break;

                case BindingCustomType.ScaleConstraint:
                    {
                        uint property = attribute & 0xF;
                        switch (property)
                        {
                            case 0:
                                return "m_ScaleAtRest.x";
                            case 1:
                                return "m_ScaleAtRest.y";
                            case 2:
                                return "m_ScaleAtRest.z";
                            case 3:
                                return "m_Weight";
                            case 4:
                                return "m_ScalingOffset.x";
                            case 5:
                                return "m_ScalingOffset.y";
                            case 6:
                                return "m_ScalingOffset.z";
                            case 7:
                                return "m_AffectScalingX";
                            case 8:
                                return "m_AffectScalingY";
                            case 9:
                                return "m_AffectScalingZ";
                            case 10:
                                return "m_Active";
                            case 11:
                                return $"m_Sources.Array.data[{attribute >> 8}].sourceTransform";
                            case 12:
                                return $"m_Sources.Array.data[{attribute >> 8}].weight";
                        }
                    }
                    break;

                case BindingCustomType.AimConstraint:
                    {
                        uint property = attribute & 0xF;
                        switch (property)
                        {
                            case 0:
                                return "m_Weight";
                            case 1:
                                return "m_AffectRotationX";
                            case 2:
                                return "m_AffectRotationY";
                            case 3:
                                return "m_AffectRotationZ";
                            case 4:
                                return "m_Active";
                            case 5:
                                return "m_WorldUpObject";
                            case 6:
                                return $"m_Sources.Array.data[{attribute >> 8}].sourceTransform";
                            case 7:
                                return $"m_Sources.Array.data[{attribute >> 8}].weight";
                        }
                    }
                    break;

                case BindingCustomType.ParentConstraint:
                    {
                        uint property = attribute & 0xF;
                        switch (property)
                        {
                            case 0:
                                return "m_Weight";
                            case 1:
                                return "m_AffectTranslationX";
                            case 2:
                                return "m_AffectTranslationY";
                            case 3:
                                return "m_AffectTranslationZ";
                            case 4:
                                return "m_AffectRotationX";
                            case 5:
                                return "m_AffectRotationY";
                            case 6:
                                return "m_AffectRotationZ";
                            case 7:
                                return "m_Active";
                            case 8:
                                return $"m_TranslationOffsets.Array.data[{attribute >> 8}].x";
                            case 9:
                                return $"m_TranslationOffsets.Array.data[{attribute >> 8}].y";
                            case 10:
                                return $"m_TranslationOffsets.Array.data[{attribute >> 8}].z";
                            case 11:
                                return $"m_RotationOffsets.Array.data[{attribute >> 8}].x";
                            case 12:
                                return $"m_RotationOffsets.Array.data[{attribute >> 8}].y";
                            case 13:
                                return $"m_RotationOffsets.Array.data[{attribute >> 8}].z";
                            case 14:
                                return $"m_Sources.Array.data[{attribute >> 8}].sourceTransform";
                            case 15:
                                return $"m_Sources.Array.data[{attribute >> 8}].weight";
                        }
                    }
                    break;

                case BindingCustomType.LookAtConstraint:
                    {
                        uint property = attribute & 0xF;
                        switch (property)
                        {
                            case 0:
                                return "m_Weight";
                            case 1:
                                return "m_Active";
                            case 2:
                                return "m_WorldUpObject";
                            case 3:
                                return $"m_Sources.Array.data[{attribute >> 8}].sourceTransform";
                            case 4:
                                return $"m_Sources.Array.data[{attribute >> 8}].weight";
                            case 5:
                                return "m_Roll";
                        }
                    }
                    break;

            }

            if (binding.typeID == ClassIDType.GameObject)
            {
                // that means that dev exported animation clip with missing component
                return ClipNames.PropertyOf(clip, binding.typeID, attribute) ?? $"missed_{attribute}";
            }
            if (ClipNames.PropertyOf(clip, binding.typeID, attribute) is { } field)
                return field;
            if (binding.typeID == ClassIDType.Animator && names.ParameterOf(attribute) is { } parameter)
                return parameter;
            if (binding.typeID == ClassIDType.MonoBehaviour)
                return names.ScriptFieldOf(binding, attribute, assemblies) ?? $"script_{attribute}";
            return type == BindingCustomType.None ? $"typetree_{attribute}" : $"{type}_{attribute}";
        }
    }
}
