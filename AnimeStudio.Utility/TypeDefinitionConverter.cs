using Mono.Cecil;
using System;
using System.Collections.Generic;
using System.Linq;
using Unity.CecilTools;
using Unity.SerializationLogic;

namespace AnimeStudio
{
    public class TypeDefinitionConverter
    {
        private readonly TypeDefinition TypeDef;
        private readonly TypeResolver TypeResolver;
        private readonly SerializedTypeHelper Helper;
        private readonly int Indent;
        private readonly int Depth;

        public TypeDefinitionConverter(TypeDefinition typeDef, SerializedTypeHelper helper, int indent, GenericInstanceType genericType = null, int depth = 0)
        {
            TypeDef = typeDef;
            TypeResolver = new TypeResolver(genericType);
            Helper = helper;
            Indent = indent;
            Depth = depth;
        }

        public List<TypeTreeNode> ConvertToTypeTreeNodes()
        {
            var nodes = new List<TypeTreeNode>();

            var baseTypes = new Stack<TypeReference>();
            var lastBaseType = TypeDef.BaseType;
            while (!UnitySerializationLogic.IsNonSerialized(lastBaseType))
            {
                var genericInstanceType = lastBaseType as GenericInstanceType;
                if (genericInstanceType != null)
                {
                    TypeResolver.Add(genericInstanceType);
                }
                baseTypes.Push(lastBaseType);
                lastBaseType = lastBaseType.Resolve().BaseType;
            }
            while (baseTypes.Count > 0)
            {
                var typeReference = baseTypes.Pop();
                var typeDefinition = typeReference.Resolve();
                foreach (var fieldDefinition in typeDefinition.Fields.Where(WillUnitySerialize))
                {
                    if (!IsHiddenByParentClass(baseTypes, fieldDefinition, TypeDef))
                    {
                        nodes.AddRange(ProcessingFieldRef(ResolveGenericFieldReference(fieldDefinition), IsReference(fieldDefinition)));
                    }
                }

                var genericInstanceType = typeReference as GenericInstanceType;
                if (genericInstanceType != null)
                {
                    TypeResolver.Remove(genericInstanceType);
                }
            }
            foreach (var field in FilteredFields())
            {
                nodes.AddRange(ProcessingFieldRef(field, IsReference(field)));
            }

            return nodes;
        }

        private bool WillUnitySerialize(FieldDefinition fieldDefinition)
        {
            try
            {
                var resolvedFieldType = TypeResolver.Resolve(fieldDefinition.FieldType);
                if (UnitySerializationLogic.ShouldNotTryToResolve(resolvedFieldType))
                {
                    return false;
                }
                if (!UnityEngineTypePredicates.IsUnityEngineObject(resolvedFieldType))
                {
                    if (resolvedFieldType.FullName == fieldDefinition.DeclaringType.FullName)
                    {
                        return false;
                    }
                }
                if (StoredTypeOf(ElementOf(resolvedFieldType)).MetadataType is MetadataType.Int64 or MetadataType.UInt64 && IsEnum(ElementOf(resolvedFieldType)))
                {
                    return false;
                }
                if (!IsReference(fieldDefinition) && HasOwnFields(resolvedFieldType) && !UnitySerializationLogic.IsFixedBuffer(fieldDefinition)
                    && (Depth >= Helper.MaxDepth || ElementOf(resolvedFieldType).Resolve() is { IsAbstract: true }))
                {
                    return false;
                }
                return UnitySerializationLogic.WillUnitySerialize(fieldDefinition, TypeResolver);
            }
            catch (Exception e)
            {
                Logger.Verbose($"Field {fieldDefinition.FullName} is left out: {e.Message}");
                return false;
            }
        }

        private static bool IsHiddenByParentClass(IEnumerable<TypeReference> parentTypes, FieldDefinition fieldDefinition, TypeDefinition processingType)
        {
            return processingType.Fields.Any(f => f.Name == fieldDefinition.Name) || parentTypes.Any(t => t.Resolve().Fields.Any(f => f.Name == fieldDefinition.Name));
        }

        private IEnumerable<FieldDefinition> FilteredFields()
        {
            return TypeDef.Fields.Where(WillUnitySerialize).Where(f => Helper.HasGenericFields || IsReference(f) || !IsGeneric(TypeResolver.Resolve(f.FieldType)));
        }

        private static bool IsGeneric(TypeReference typeRef)
        {
            var type = ElementOf(typeRef);
            return type.IsGenericInstance && !UnitySerializationLogic.ShouldImplementIDeserializable(type.Resolve());
        }

        private bool IsReference(FieldDefinition field)
        {
            if (!UnitySerializationLogic.HasSerializeReferenceAttribute(field))
            {
                return false;
            }
            var type = ElementOf(TypeResolver.Resolve(field.FieldType));
            return !type.IsValueType && !IsSystemString(type) && !UnityEngineTypePredicates.IsUnityEngineObject(type);
        }

        private static TypeReference ElementOf(TypeReference typeRef) =>
            typeRef.IsArray || CecilUtils.IsGenericList(typeRef) ? CecilUtils.ElementTypeOfCollection(typeRef) : typeRef;

        private static bool HasOwnFields(TypeReference typeRef)
        {
            var type = ElementOf(typeRef);
            return !type.IsPrimitive && !IsSystemString(type) && !IsEnum(type) && !UnityEngineTypePredicates.IsUnityEngineObject(type)
                && !UnityEngineTypePredicates.IsSerializableUnityClass(type) && !UnityEngineTypePredicates.IsSerializableUnityStruct(type);
        }

        private FieldReference ResolveGenericFieldReference(FieldReference fieldRef)
        {
            var field = new FieldReference(fieldRef.Name, fieldRef.FieldType, ResolveDeclaringType(fieldRef.DeclaringType));
            return TypeDef.Module.ImportReference(field);
        }

        private TypeReference ResolveDeclaringType(TypeReference declaringType)
        {
            var typeDefinition = declaringType.Resolve();
            if (typeDefinition == null || !typeDefinition.HasGenericParameters)
            {
                return typeDefinition;
            }
            var genericInstanceType = new GenericInstanceType(typeDefinition);
            foreach (var genericParameter in typeDefinition.GenericParameters)
            {
                genericInstanceType.GenericArguments.Add(genericParameter);
            }
            return TypeResolver.Resolve(genericInstanceType);
        }

        private List<TypeTreeNode> ProcessingFieldRef(FieldReference fieldDef, bool isReference)
        {
            var typeRef = TypeResolver.Resolve(fieldDef.FieldType);
            if (fieldDef.Resolve() is { } field && UnitySerializationLogic.IsFixedBuffer(field))
            {
                typeRef = new ArrayType(typeRef.Resolve().Fields[0].FieldType);
            }
            return isReference ? ReferenceToTypeTreeNodes(typeRef, fieldDef.Name) : TypeRefToTypeTreeNodes(typeRef, fieldDef.Name, Indent, false);
        }

        private List<TypeTreeNode> ReferenceToTypeTreeNodes(TypeReference typeRef, string name)
        {
            var nodes = new List<TypeTreeNode>();
            var element = ElementOf(typeRef);
            if (element == typeRef)
            {
                Helper.AddReferenceId(nodes, "managedReference", name, Indent);
                return nodes;
            }
            nodes.Add(new TypeTreeNode(element.Name, name, Indent, false));
            Helper.AddArray(nodes, Indent + 1);
            Helper.AddReferenceId(nodes, "managedRefArrayItem", "data", Indent + 2);
            return nodes;
        }

        private static bool IsStruct(TypeReference typeRef)
        {
            return typeRef.IsValueType && !IsEnum(typeRef) && !typeRef.IsPrimitive;
        }

        private static bool IsEnum(TypeReference typeRef)
        {
            return !typeRef.IsArray && !typeRef.IsPrimitive && typeRef.Resolve()?.IsEnum == true;
        }

        // enums can be smaller than an int
        private static TypeReference StoredTypeOf(TypeReference typeRef)
        {
            return IsEnum(typeRef) ? typeRef.Resolve().Fields.First(f => !f.IsStatic).FieldType : typeRef;
        }

        private static bool RequiresAlignment(TypeReference typeRef)
        {
            switch (StoredTypeOf(typeRef).MetadataType)
            {
                case MetadataType.Boolean:
                case MetadataType.Char:
                case MetadataType.SByte:
                case MetadataType.Byte:
                case MetadataType.Int16:
                case MetadataType.UInt16:
                    return true;
                default:
                    return UnitySerializationLogic.IsSupportedCollection(typeRef) && RequiresAlignment(CecilUtils.ElementTypeOfCollection(typeRef));
            }
        }

        private static bool IsSystemString(TypeReference typeRef)
        {
            return typeRef.FullName == "System.String";
        }

        private List<TypeTreeNode> TypeRefToTypeTreeNodes(TypeReference typeRef, string name, int indent, bool isElement)
        {
            var align = false;
            typeRef = StoredTypeOf(typeRef);

            if (!IsStruct(TypeDef) || !UnityEngineTypePredicates.IsUnityEngineValueType(TypeDef))
            {
                if (IsStruct(typeRef) || RequiresAlignment(typeRef))
                {
                    align = true;
                }
            }

            var nodes = new List<TypeTreeNode>();
            if (typeRef.IsPrimitive)
            {
                var primitiveName = typeRef.Name;
                switch (primitiveName)
                {
                    case "Boolean":
                        primitiveName = "bool";
                        break;
                    case "Byte":
                        primitiveName = "UInt8";
                        break;
                    case "SByte":
                        primitiveName = "SInt8";
                        break;
                    case "Int16":
                        primitiveName = "SInt16";
                        break;
                    case "UInt16":
                        primitiveName = "UInt16";
                        break;
                    case "Int32":
                        primitiveName = "SInt32";
                        break;
                    case "UInt32":
                        primitiveName = "UInt32";
                        break;
                    case "Int64":
                        primitiveName = "SInt64";
                        break;
                    case "UInt64":
                        primitiveName = "UInt64";
                        break;
                    case "Char":
                        primitiveName = "char";
                        break;
                    case "Double":
                        primitiveName = "double";
                        break;
                    case "Single":
                        primitiveName = "float";
                        break;
                    default:
                        throw new NotSupportedException();
                }
                if (isElement)
                {
                    align = false;
                }
                nodes.Add(new TypeTreeNode(primitiveName, name, indent, align));
            }
            else if (IsSystemString(typeRef))
            {
                Helper.AddString(nodes, name, indent);
            }
            else if (CecilUtils.IsGenericList(typeRef))
            {
                var elementRef = CecilUtils.ElementTypeOfCollection(typeRef);
                nodes.Add(new TypeTreeNode(typeRef.Name, name, indent, align));
                Helper.AddArray(nodes, indent + 1);
                nodes.AddRange(TypeRefToTypeTreeNodes(elementRef, "data", indent + 2, true));
            }
            else if (typeRef.IsArray)
            {
                var elementRef = CecilUtils.ElementTypeOfCollection(typeRef);
                nodes.Add(new TypeTreeNode(typeRef.Name, name, indent, align));
                Helper.AddArray(nodes, indent + 1);
                nodes.AddRange(TypeRefToTypeTreeNodes(elementRef, "data", indent + 2, true));
            }
            else if (UnityEngineTypePredicates.IsUnityEngineObject(typeRef))
            {
                Helper.AddPPtr(nodes, typeRef.Name, name, indent);
            }
            else if (UnityEngineTypePredicates.IsSerializableUnityClass(typeRef) || UnityEngineTypePredicates.IsSerializableUnityStruct(typeRef))
            {
                switch (typeRef.FullName)
                {
                    case "UnityEngine.AnimationCurve":
                        Helper.AddAnimationCurve(nodes, name, indent);
                        break;
                    case "UnityEngine.Gradient":
                        Helper.AddGradient(nodes, name, indent);
                        break;
                    case "UnityEngine.GUIStyle":
                        Helper.AddGUIStyle(nodes, name, indent);
                        break;
                    case "UnityEngine.RectOffset":
                        Helper.AddRectOffset(nodes, name, indent);
                        break;
                    case "UnityEngine.Color32":
                        Helper.AddColor32(nodes, name, indent);
                        break;
                    case "UnityEngine.Matrix4x4":
                        Helper.AddMatrix4x4(nodes, name, indent);
                        break;
                    case "UnityEngine.Rendering.SphericalHarmonicsL2":
                        Helper.AddSphericalHarmonicsL2(nodes, name, indent);
                        break;
                    case "UnityEngine.PropertyName":
                        Helper.AddPropertyName(nodes, name, indent);
                        break;
                    case "UnityEngine.Hash128":
                        Helper.AddHash128(nodes, name, indent);
                        break;
                    default: // LazyLoadReference, saved like the reference itself
                        Helper.AddPPtr(nodes, ((GenericInstanceType)typeRef).GenericArguments[0].Name, name, indent);
                        break;
                }
            }
            else
            {
                nodes.Add(new TypeTreeNode(typeRef.Name, name, indent, align));
                var typeDef = typeRef.Resolve();
                var typeDefinitionConverter = new TypeDefinitionConverter(typeDef, Helper, indent + 1, typeRef as GenericInstanceType, Depth + 1);
                nodes.AddRange(typeDefinitionConverter.ConvertToTypeTreeNodes());
            }

            return nodes;
        }
    }
}
