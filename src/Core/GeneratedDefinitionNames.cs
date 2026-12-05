using System;
namespace KotNode.Core
{
    public static class GeneratedDefinitionNames
    {
        public const string DetailSketchPrefix="NA_DETAIL_SKETCH_";

        public static bool IsDisposable(string name)
        {
            if(string.IsNullOrEmpty(name))return false;
            foreach(var prefix in new[]{"NA_PARAM_VIEW_",DetailSketchPrefix,"NA_"})
                if(name.StartsWith(prefix,StringComparison.Ordinal)&&name.Length==prefix.Length+32&&
                   Guid.TryParseExact(name.Substring(prefix.Length),"N",out _))return true;
            // Native dimension pictures are purgeable only when AutoCAD confirms
            // that no dimension or other database object still owns them.
            return name.StartsWith("*D",StringComparison.Ordinal)&&name.Length>2&&
                System.Linq.Enumerable.All(name.Substring(2),c=>c>='0'&&c<='9');
        }
    }
}
