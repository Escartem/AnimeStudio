using System;
using System.Collections.Generic;
using Mono.Cecil;

namespace AnimeStudio
{
    internal static class MonoBehaviourConverter
    {
        public static TypeTree ToTypeTree(int[] version, TypeDefinition type)
        {
            var nodes = new List<TypeTreeNode>();
            var helper = new SerializedTypeHelper(version);
            helper.AddMonoBehaviour(nodes, 0);
            if (type != null)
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
            return new TypeTree { m_Nodes = nodes };
        }
    }
}
