using System;
using System.Collections.Generic;
using System.Linq;

namespace KotNode.Core
{
    // A fully covered, homogeneous comb of welds on an array is a repeatable
    // annotation. Partial selections and unrelated welds are never expanded.
    public static class ArrayWeldAnnotations
    {
        static Guid Cell(ViewWeldOverlay w,HashSet<Guid> cells)
        {
            if(cells.Contains(w.InstanceId))return w.InstanceId;
            // A fragment on a fixed support is repeatable only if BOTH ends
            // are explicitly bound to the same array member.
            if(w.StartBoundary?.Edge!=null&&w.EndBoundary?.Edge!=null&&
               w.StartBoundary.Edge.InstanceId==w.EndBoundary.Edge.InstanceId&&
               cells.Contains(w.StartBoundary.Edge.InstanceId))
                return w.StartBoundary.Edge.InstanceId;
            return Guid.Empty;
        }
        static void Remap(ViewAnchor a,Guid from,Guid to)
        {
            if(a==null)return;
            if(a.InstanceId==from&&a.ArrayRuleId==Guid.Empty)a.InstanceId=to;
            Remap(a.Secondary,from,to);
        }
        static ViewWeldOverlay OnCell(ViewWeldOverlay w,Guid from,Guid to)
        {
            var c=Json.Copy(w);
            if(c.InstanceId==from)c.InstanceId=to;
            Remap(c.SectionAnchor,from,to);Remap(c.SecondSectionAnchor,from,to);Remap(c.EndSectionAnchor,from,to);
            Remap(c.StartBoundary?.Edge,from,to);Remap(c.EndBoundary?.Edge,from,to);
            return c;
        }
        static string Signature(AssemblyMark mark,ViewWeldOverlay w,Guid cell)
        {
            var c=OnCell(WeldCatalog.Effective(mark,w),cell,Guid.Empty);
            c.Id=Guid.Empty;c.GroupId=Guid.Empty;c.DefinitionId=Guid.Empty;c.BatchId=Guid.Empty;
            if(c.StartBoundary!=null&&c.EndBoundary!=null){c.From=0;c.To=1;}
            return Json.Write(c);
        }
        public static List<ViewAnchor> Targets(ViewLeader leader,AssemblyMark mark,IEnumerable<ViewWeldOverlay> welds)
        {
            var rule=mark?.PlacementRules.SingleOrDefault(r=>r.Id==leader.TargetArrayId&&PlacementArrays.IsArray(r.Kind));
            if(rule==null)return new List<ViewAnchor>();
            var cells=new HashSet<Guid>(ArrayAnchors.Cells(rule).Where(id=>ArrayExclusions.IsActive(mark,id)));
            var targets=new[]{leader.Target}.Concat(leader.ExtraTargets??new List<ViewAnchor>()).ToList();
            var byId=(welds??Enumerable.Empty<ViewWeldOverlay>()).GroupBy(w=>w.Id).ToDictionary(g=>g.Key,g=>g.First());
            return targets.Where(a=>a!=null&&byId.TryGetValue(a.WeldId,out var w)&&Cell(w,cells)!=Guid.Empty).ToList();
        }
        public static bool Update(AssemblyMark before,AssemblyMark after,IList<ViewWeldOverlay> welds,IEnumerable<ViewLeader> leaders)
        {
            if(welds==null||leaders==null)return false;
            bool changed=false;
            foreach(var l in leaders.Where(x=>x.Kind==ViewLeaderKind.Weld&&x.CombLanding!=null))
            {
                var anchors=new[]{l.Target}.Concat(l.ExtraTargets??new List<ViewAnchor>()).ToList();
                if(anchors.Any(a=>a==null||a.Kind!=ViewAnchorKind.WeldMidpoint))continue;
                var picked=anchors.Select(a=>welds.FirstOrDefault(w=>w.Id==a.WeldId)).ToList();
                if(picked.Any(w=>w==null||w.GroupId!=Guid.Empty))continue;
                foreach(var old in before.PlacementRules.Where(r=>PlacementArrays.IsArray(r.Kind)&&
                    (l.TargetArrayId==Guid.Empty||l.TargetArrayId==r.Id)))
                {
                    var next=after.PlacementRules.SingleOrDefault(r=>r.Id==old.Id&&PlacementArrays.IsArray(r.Kind));
                    if(next==null)continue;
                    var previous=new HashSet<Guid>(ArrayAnchors.Cells(old).Where(id=>ArrayExclusions.IsActive(before,id)));
                    var known=new HashSet<Guid>(ArrayAnchors.Cells(old).Concat(ArrayAnchors.Cells(next))
                        .Concat((old.DormantCells??new List<ArraySlotIdentity>()).Select(c=>c.InstanceId))
                        .Concat((next.DormantCells??new List<ArraySlotIdentity>()).Select(c=>c.InstanceId)));
                    var mapped=picked.Select(w=>Cell(w,known)).ToList();
                    if(mapped.Any(id=>id==Guid.Empty)||mapped.Distinct().Count()!=mapped.Count)continue;
                    if(l.TargetArrayId==Guid.Empty)
                    {
                        if(previous.Count<2||!previous.SetEquals(mapped))continue;
                        if(picked.Select((w,i)=>Signature(before,w,mapped[i])).Distinct().Count()!=1)continue;
                        l.TargetArrayId=old.Id;changed=true;
                    }
                    var source=picked[0];var sourceCell=mapped[0];
                    foreach(var id in ArrayAnchors.Cells(next))
                    {
                        if(mapped.Contains(id)||!ArrayExclusions.IsActive(after,id))continue;
                        var copy=OnCell(source,sourceCell,id);
                        copy.Id=Guid.NewGuid();copy.BatchId=Guid.NewGuid();
                        WeldCatalog.Register(after,copy);
                        welds.Add(copy);
                        if(l.ExtraTargets==null)l.ExtraTargets=new List<ViewAnchor>();
                        l.ExtraTargets.Add(new ViewAnchor{Kind=ViewAnchorKind.WeldMidpoint,WeldId=copy.Id});
                        mapped.Add(id);changed=true;
                    }
                    if(l.TargetArrayId!=Guid.Empty)after.Schema=Math.Max(after.Schema,28);
                    break;
                }
            }
            return changed;
        }
    }
}
