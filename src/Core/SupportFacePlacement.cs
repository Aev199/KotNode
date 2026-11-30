using System;
using System.Collections.Generic;
using System.Linq;

namespace KotNode.Core
{
    public static class SupportFacePlacement
    {
        public static bool HasRules(AssemblyMark mark)
            =>(mark.PlacementRules??new List<PlacementRule>()).Any(r=>r!=null&&r.Kind==PlacementRuleKind.OnSupportFace);
        public static void Validate(AssemblyMark mark)
        {
            foreach(var rule in mark.PlacementRules??new List<PlacementRule>())
            {
                if(rule==null||rule.Kind!=PlacementRuleKind.OnSupportFace)continue;
                var target=mark.Instances.SingleOrDefault(i=>i.Id==rule.TargetInstanceId);
                var support=mark.Instances.SingleOrDefault(i=>i.Id==rule.ReferenceInstanceId);
                Guard.Require(target!=null&&support!=null&&target.Id!=support.Id,"Для размещения по поверхности нужны разные целевая и опорная детали этого узла.");
                EndPlaneLinks.FacePlane(mark.Parts.Single(p=>p.Id==support.PartId),rule.SupportFace);
            }
        }
        internal static void RemoveReferencesTo(AssemblyMark mark,IEnumerable<Guid> ids)
        {
            var removed=new HashSet<Guid>(ids);
            mark.PlacementRules?.RemoveAll(r=>r!=null&&r.Kind==PlacementRuleKind.OnSupportFace&&
                (removed.Contains(r.TargetInstanceId)||removed.Contains(r.ReferenceInstanceId)));
        }
    }
}
