using System;
using System.Collections.Generic;
using Mono.Cecil;

namespace AnimeStudio
{
    internal static class MonoBehaviourConverter
    {
        public static List<TypeTreeNode> ToNodes(int[] version, TypeDefinition type)
        {
            var nodes = new List<TypeTreeNode>();
            var helper = new SerializedTypeHelper(version);
            helper.AddMonoBehaviour(nodes, 0);
            if (type != null)
            {
                AddFields(nodes, type, helper);
                if (nodes.Exists(x => x.m_Type is "managedReference" or "managedRefArrayItem"))
                {
                    helper.AddReferences(nodes, 1);
                }
            }
            return nodes;
        }

        public static List<TypeTreeNode> ToReferenceNodes(int[] version, TypeDefinition type)
        {
            var nodes = new List<TypeTreeNode> { new TypeTreeNode(type.Name, "Base", 0, false) };
            AddFields(nodes, type, new SerializedTypeHelper(version));
            return nodes;
        }

        private static void AddFields(List<TypeTreeNode> nodes, TypeDefinition type, SerializedTypeHelper helper)
        {
            try
            {
                nodes.AddRange(new TypeDefinitionConverter(type, helper, 1).ConvertToTypeTreeNodes());
            }
            catch (Exception e)
            {
                Logger.Warning($"The fields of {type.FullName} can't be read from its DLL: {e.Message}");
            }
        }
    }
}
