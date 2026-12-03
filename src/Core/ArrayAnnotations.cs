using System;
using System.Collections.Generic;
using System.Linq;

namespace KotNode.Core
{
    public sealed class ViewDimensionChain
    {
        public Guid ArrayRuleId { get; set; }
        public bool AcrossColumns { get; set; }=true;
        public ViewAnchor Start { get; set; }
        public ViewAnchor End { get; set; }
        // Persist manual text positions by logical interval, including dormant ones.
        public Dictionary<string,ViewDimension> Segments { get; set; }=new Dictionary<string,ViewDimension>();
    }
    public static class ArrayAnnotations
    {
        public static void Validate(ViewDimension dimension)
        {
            var chain=dimension.Chain;
            Guard.Require(chain!=null&&chain.ArrayRuleId!=Guid.Empty&&
                (dimension.Kind==ViewDimensionKind.Horizontal||dimension.Kind==ViewDimensionKind.Vertical),"Цепочка требует массива и горизонтального или вертикального направления.");
            if(chain.Start!=null)ViewAnnotations.ValidateAnchor(chain.Start);
            if(chain.End!=null)ViewAnnotations.ValidateAnchor(chain.End);
            Guard.Require((chain.Segments?.Count??0)<=40000,"Слишком много сохранённых звеньев цепочки.");
            foreach(var d in (chain.Segments??new Dictionary<string,ViewDimension>()).Values)
            {Guard.Require(d!=null&&d.Chain==null,"Повреждено звено размерной цепочки.");ViewAnnotations.ValidateDimension(d);}
        }
        public static IEnumerable<ViewAnchor> Anchors(ViewDimension dimension)
        {
            yield return dimension.AnchorA;yield return dimension.AnchorB;yield return dimension.Vertex;
            if(dimension.Chain==null)yield break;
            yield return dimension.Chain.Start;yield return dimension.Chain.End;
            foreach(var d in (dimension.Chain.Segments??new Dictionary<string,ViewDimension>()).Values)
            {yield return d.AnchorA;yield return d.AnchorB;}
        }
        public static ViewDimension Find(IEnumerable<ViewDimension> dimensions,Guid id,out ViewDimension owner)
        {
            owner=null;
            foreach(var d in dimensions??Enumerable.Empty<ViewDimension>())
            {
                if(d.Id==id){owner=d;return d;}
                var child=d.Chain?.Segments?.Values.FirstOrDefault(s=>s.Id==id);
                if(child!=null){owner=d;return child;}
            }
            return null;
        }
        public static ViewAnchor OnInstance(ViewAnchor template,Guid id)
        {
            var copy=Json.Copy(template);copy.ArrayRuleId=Guid.Empty;copy.InstanceId=id;
            if(copy.Secondary!=null&&copy.Secondary.InstanceId==template.InstanceId)
            {copy.Secondary.InstanceId=id;copy.Secondary.ArrayRuleId=Guid.Empty;}
            return copy;
        }
        static int SliceIndex(ArrayAnchorRole role,int explicitIndex,int count)
        {
            switch(role){case ArrayAnchorRole.First:return 0;case ArrayAnchorRole.Last:return Math.Max(0,count-1);case ArrayAnchorRole.Middle:return Math.Max(0,(count-1)/2);default:return explicitIndex;}
        }
        public static List<ViewAnchor> LeaderTargets(ViewLeader leader,AssemblyMark mark)
        {
            if(leader.TargetConnectionRuleId!=Guid.Empty)
            {
                var connectionRule=mark?.WeldConnectionRules?.FirstOrDefault(r=>r.Id==leader.TargetConnectionRuleId);
                if(connectionRule==null)return new List<ViewAnchor>();
                var conns=WeldConnections.Resolve(mark,connectionRule);
                if(leader.TargetSliceKind!=ArraySliceKind.All)
                {
                    var scopeRule=mark?.PlacementRules.FirstOrDefault(r=>r.Id==connectionRule.PrimaryScope.ArrayRuleId&&PlacementArrays.IsArray(r.Kind));
                    if(scopeRule!=null)
                    {
                        var cells=ArrayAnchors.Cells(scopeRule);int columns=ArrayAnchors.Columns(scopeRule),rows=(cells.Count+columns-1)/columns;
                        int target=SliceIndex(leader.TargetSliceRole,leader.TargetSliceIndex,leader.TargetSliceKind==ArraySliceKind.Row?rows:columns);
                        conns=conns.Where(c=>{
                            var parts=(c.SlotKey??"").Split(':');
                            return parts.Length==2&&int.TryParse(parts[0],out var x)&&int.TryParse(parts[1],out var y)&&
                                (leader.TargetSliceKind==ArraySliceKind.Row?y:x)==target;
                        }).ToList();
                    }
                }
                return conns.Select(c=>{
                    var anchor=Json.Copy(leader.Target);anchor.WeldId=c.Id;anchor.WeldConnectionRuleId=connectionRule.Id;anchor.WeldConnectionSlot=c.SlotKey;return anchor;
                }).ToList();
            }
            if(leader.TargetArrayId==Guid.Empty)
                return new[]{leader.Target}.Concat(leader.ExtraTargets??new List<ViewAnchor>()).ToList();
            var rule=mark?.PlacementRules.SingleOrDefault(r=>r.Id==leader.TargetArrayId&&PlacementArrays.IsArray(r.Kind));
            if(rule==null)return new List<ViewAnchor>();
            var list=ArrayAnchors.Cells(rule);
            if(leader.TargetSliceKind!=ArraySliceKind.All)
            {
                int columns=ArrayAnchors.Columns(rule),rows=(list.Count+columns-1)/columns;
                int target=SliceIndex(leader.TargetSliceRole,leader.TargetSliceIndex,leader.TargetSliceKind==ArraySliceKind.Row?rows:columns);
                list=list.Where((id,i)=>(leader.TargetSliceKind==ArraySliceKind.Row?i/columns:i%columns)==target).ToList();
            }
            return list.Where(id=>ArrayExclusions.IsActive(mark,id))
                .Select(id=>OnInstance(leader.Target,id)).ToList();
        }
        sealed class Station
        {
            internal string Key;internal ViewAnchor Anchor;internal Point2 Point;
        }
        public static List<ViewDimension> Expand(ViewDimension owner,AssemblyMark mark,IList<ParametricProjection.Curve2> curves,
            IList<ViewWeldOverlay> welds,double scale,IEnumerable<WeldCutPatch> patches,out int unmatched)
        {
            unmatched=0;var chain=owner.Chain;Validate(owner);
            var rule=mark?.PlacementRules.SingleOrDefault(r=>r.Id==chain.ArrayRuleId&&PlacementArrays.IsArray(r.Kind));
            if(rule==null){unmatched=1;return new List<ViewDimension>();}
            var ids=ArrayAnchors.Cells(rule);int columns=ArrayAnchors.Columns(rule);
            var groups=ids.Select((id,i)=>new{id,index=i}).Where(c=>ArrayExclusions.IsActive(mark,c.id))
                .GroupBy(c=>rule.Kind==PlacementRuleKind.RectangularArray?(chain.AcrossColumns?c.index%columns:c.index/columns):c.index);
            var points=new List<Station>();
            foreach(var group in groups)
            {
                Station station=null;
                // A partially excluded grid column/row still has a dimension.
                foreach(var cell in group)
                {
                    var anchor=OnInstance(owner.AnchorA,cell.id);
                    var p=ViewAnnotations.ResolveAnchor(anchor,curves,welds,scale,out _,patches,mark);
                    if(p!=null){station=new Station{Key="cell:"+group.Key,Anchor=anchor,Point=p};break;}
                }
                if(station==null){unmatched++;continue;}
                points.Add(station);
            }
            // Never bridge a live station whose reference has become unresolved.
            if(unmatched>0||points.Count==0)return new List<ViewDimension>();
            double axis(Point2 p)=>owner.Kind==ViewDimensionKind.Horizontal?p.X:p.Y;
            points=points.OrderBy(s=>axis(s.Point)).ToList();
            var reference=points[0].Point;
            var distinct=new List<Station>();
            foreach(var p in points)if(distinct.Count==0||Math.Abs(axis(p.Point)-axis(distinct.Last().Point))>1e-6)distinct.Add(p);
            points=distinct;
            foreach(var pair in new[]{Tuple.Create("start",chain.Start),Tuple.Create("end",chain.End)})
            {
                if(pair.Item2==null)continue;
                var p=ViewAnnotations.ResolveAnchor(pair.Item2,curves,welds,scale,out _,patches,mark);
                if(p==null){unmatched++;return new List<ViewDimension>();}
                points.Add(new Station{Key=pair.Item1,Anchor=pair.Item2,Point=p});
            }
            points=points.OrderBy(s=>axis(s.Point)).ToList();
            var result=new List<ViewDimension>();
            if(chain.Segments==null)chain.Segments=new Dictionary<string,ViewDimension>();
            for(int i=1;i<points.Count;i++)
            {
                var a=points[i-1];var b=points[i];if(Math.Abs(axis(b.Point)-axis(a.Point))<=1e-6)continue;
                string key=a.Key+"/"+b.Key;
                if(!chain.Segments.TryGetValue(key,out var child))chain.Segments.Add(key,child=new ViewDimension());
                child.Kind=owner.Kind;child.AnchorA=Json.Copy(a.Anchor);child.AnchorB=Json.Copy(b.Anchor);child.Precision=owner.Precision;
                child.OffsetX=reference.X+owner.OffsetX-(a.Point.X+b.Point.X)/2;
                child.OffsetY=reference.Y+owner.OffsetY-(a.Point.Y+b.Point.Y)/2;
                result.Add(child);
            }
            return result;
        }
        public static void CaptureChainOffset(ViewDimension owner,ViewDimension child,double x,double y)
        {
            if(owner==child){child.OffsetX=x;child.OffsetY=y;return;}
            if(owner.Kind==ViewDimensionKind.Horizontal)owner.OffsetY+=y-child.OffsetY;
            else owner.OffsetX+=x-child.OffsetX;
            child.OffsetX=x;child.OffsetY=y;
        }
    }
}
