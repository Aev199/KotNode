using System;
using System.Collections.Generic;
using System.Linq;
namespace KotNode.Core
{
    public static class AnnotationViewContext
    {
        // View composition changes presentation only, never quantities or saved bindings.
        public static HashSet<Guid> OmittedInstances(AssemblyMark mark,IEnumerable<Guid> includedPartIds)
        {
            if(mark==null||includedPartIds==null)return new HashSet<Guid>();
            var included=new HashSet<Guid>(includedPartIds);
            return new HashSet<Guid>(mark.Instances.Where(i=>!included.Contains(i.PartId)).Select(i=>i.Id));
        }
    }
}
