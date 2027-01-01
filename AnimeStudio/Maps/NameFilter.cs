using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace AnimeStudio
{
    public static class NameFilter
    {
        // the regexes of a type listed in typeNames replace the common ones for its assets
        public static bool Matches(ClassIDType type, string name, Regex[] names, IReadOnlyDictionary<ClassIDType, Regex[]> typeNames)
        {
            var filters = typeNames != null && typeNames.TryGetValue(type, out var own) ? own : names;
            return filters.IsNullOrEmpty() || filters.Any(x => x.IsMatch(name));
        }
    }
}
