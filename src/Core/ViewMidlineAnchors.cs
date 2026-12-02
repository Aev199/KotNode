using System;
using System.Collections.Generic;
using System.Linq;

namespace KotNode.Core
{
    // A virtual point halfway between two real parallel edges of one part.
    // Store both semantic edge references, never a world coordinate or a
    // guessed outline centre; the selected thickness can change later.
    public static class ViewMidlineAnchors
    {
        static double Distance(Point2 p,double x,double y)=>Math.Sqrt((p.X-x)*(p.X-x)+(p.Y-y)*(p.Y-y));
        static ViewAnchor Edge(ParametricProjection.Curve2 c,double t)=>new ViewAnchor
        {
            Kind=ViewAnchorKind.EdgePoint,InstanceId=c.InstanceId,SourceKey=c.SourceKey,
            Param=Math.Max(0,Math.Min(1,c.SourceFrom+(c.SourceTo-c.SourceFrom)*t))
        };
        public static List<AnchorSnap> SnapCandidates(IEnumerable<ParametricProjection.Curve2> curves,double x,double y,double tolerance)
        {
            var result=new List<AnchorSnap>();
            if(!Guard.Finite(x)||!Guard.Finite(y)||!Guard.Positive(tolerance))return result;
            var nearby=curves.Where(c=>!c.Circular&&ViewLineOverrides.HasSource(c)&&
                ViewLineOverrides.DistanceToCurve(c,x,y,out _,out _,out _)<=tolerance).GroupBy(c=>c.InstanceId);
            foreach(var group in nearby)
            {
                var list=group.OrderBy(c=>c.SourceKey,StringComparer.Ordinal).ToList();
                for(int i=0;i<list.Count;i++)for(int j=i+1;j<list.Count;j++)
                {
                    var a=list[i];var b=list[j];if(a.SourceKey==b.SourceKey)continue;
                    double ax=a.X1-a.X0,ay=a.Y1-a.Y0,bx=b.X1-b.X0,by=b.Y1-b.Y0;
                    double al=Math.Sqrt(ax*ax+ay*ay),bl=Math.Sqrt(bx*bx+by*by);
                    if(al<1e-7||bl<1e-7||Math.Abs(ax*by-ay*bx)>1e-6*al*bl)continue;
                    double ux=ax/al,uy=ay/al;
                    double separation=Math.Abs((b.X0-a.X0)*uy-(b.Y0-a.Y0)*ux);
                    if(separation<1e-6||separation>2*tolerance)continue;
                    double Project(double px,double py)=>(px-a.X0)*ux+(py-a.Y0)*uy;
                    double b0=Project(b.X0,b.Y0),b1=Project(b.X1,b.Y1);
                    double lo=Math.Max(0,Math.Min(b0,b1)),hi=Math.Min(al,Math.Max(b0,b1));
                    if(hi-lo<1e-6||Math.Abs(b1-b0)<1e-7)continue;
                    double station=Math.Max(lo,Math.Min(hi,Project(x,y)));
                    // Prefer a common end of the projected edges when clicking
                    // near it (e.g. the end of a rib against a support plate).
                    if(Math.Abs(station-lo)<=tolerance*.35)station=lo;
                    else if(Math.Abs(station-hi)<=tolerance*.35)station=hi;
                    double ta=station/al,tb=(station-b0)/(b1-b0);
                    var pa=a.At(ta);var pb=b.At(tb);
                    var p=new Point2((pa.X+pb.X)/2,(pa.Y+pb.Y)/2);
                    double d=Distance(p,x,y);if(d>tolerance)continue;
                    var anchor=Edge(a,ta);anchor.Kind=ViewAnchorKind.EdgeMidline;anchor.Secondary=Edge(b,tb);
                    if(result.Any(s=>s.Anchor.InstanceId==anchor.InstanceId&&s.Anchor.SourceKey==anchor.SourceKey&&
                        s.Anchor.Secondary.SourceKey==anchor.Secondary.SourceKey&&Distance(s.Point,p.X,p.Y)<1e-6))continue;
                    result.Add(new AnchorSnap{Anchor=anchor,Point=p,Distance=d,Label="Центр между кромками (ось детали)"});
                }
            }
            return result;
        }
        // An end-centre is a separate semantic reference, not a nearest point
        // on a single edge. It is offered for a slender, axis-aligned projected
        // rectangular plate even if the end edge coincides with a support.
        public static List<AnchorSnap> PlateEndCandidates(AssemblyMark mark,IEnumerable<ParametricProjection.Curve2> raw,double x,double y,double tolerance)
        {
            var result=new List<AnchorSnap>();
            if(mark==null||!Guard.Positive(tolerance))return result;
            var plates=new HashSet<Guid>(mark.Parts.Where(p=>p.Kind==PartKind.RectangularPlate).Select(p=>p.Id));
            var instances=new HashSet<Guid>(mark.Instances.Where(i=>plates.Contains(i.PartId)&&ArrayExclusions.IsActive(mark,i.Id)).Select(i=>i.Id));
            foreach(var group in raw.Where(c=>instances.Contains(c.InstanceId)&&ViewLineOverrides.HasSource(c)).GroupBy(c=>c.InstanceId))
            {
                var curves=group.ToList();
                if(curves.Any(c=>c.Circular||Math.Abs(c.X1-c.X0)>1e-5&&Math.Abs(c.Y1-c.Y0)>1e-5))continue;
                var pts=curves.SelectMany(c=>new[]{c.At(0),c.At(1)}).ToList();
                double minX=pts.Min(p=>p.X),maxX=pts.Max(p=>p.X),minY=pts.Min(p=>p.Y),maxY=pts.Max(p=>p.Y);
                double dx=maxX-minX,dy=maxY-minY;
                if(dx<1e-6||dy<1e-6||Math.Min(dx,dy)*3>Math.Max(dx,dy))continue;
                // Both long sides must be represented. A coincident or
                // suppressed short end does not prevent a centre reference.
                bool vertical=dy>dx;
                Func<ParametricProjection.Curve2,double,bool> side=(c,k)=>vertical
                    ?Math.Abs(c.X0-k)<1e-5&&Math.Abs(c.X1-k)<1e-5&&Math.Abs(c.Y1-c.Y0)>1e-5
                    :Math.Abs(c.Y0-k)<1e-5&&Math.Abs(c.Y1-k)<1e-5&&Math.Abs(c.X1-c.X0)>1e-5;
                if(!curves.Any(c=>side(c,vertical?minX:minY))||!curves.Any(c=>side(c,vertical?maxX:maxY)))continue;
                foreach(int sign in new[]{-1,1})
                {
                    double end=vertical?(sign<0?minY:maxY):(sign<0?minX:maxX);
                    double along=vertical?y:x,across=vertical?x:y;
                    double lo=vertical?minX:minY,hi=vertical?maxX:maxY;
                    if(Math.Abs(along-end)>tolerance||across<lo-tolerance||across>hi+tolerance)continue;
                    var p=vertical?new Point2((minX+maxX)/2,end):new Point2(end,(minY+maxY)/2);
                    result.Add(new AnchorSnap{Anchor=new ViewAnchor{Kind=ViewAnchorKind.PartExtremum,InstanceId=group.Key,Axis=vertical?1:0,Sign=sign},Point=p,Distance=Distance(p,x,y),Label="Центр торца ребра (ось детали)"});
                }
            }
            return result;
        }
        public static List<AnchorSnap> AnnotationCandidates(IList<CurveChain> displayed,IList<ParametricProjection.Curve2> raw,AssemblyMark mark,double x,double y,double tolerance,bool preferCenter,bool circlesOnly)
        {
            var result=ViewAnnotations.SnapCandidates(displayed,x,y,tolerance,preferCenter,circlesOnly,true);
            if(preferCenter||circlesOnly)return result;
            // The displayed chains can have a manually suppressed side. The
            // model's raw projection is still available for associative axes.
            foreach(var s in SnapCandidates(raw,x,y,tolerance))
                if(!result.Any(r=>r.Anchor.Kind==ViewAnchorKind.EdgeMidline&&r.Anchor.InstanceId==s.Anchor.InstanceId&&
                    r.Anchor.SourceKey==s.Anchor.SourceKey&&r.Anchor.Secondary.SourceKey==s.Anchor.Secondary.SourceKey&&Distance(r.Point,s.Point.X,s.Point.Y)<1e-6))
                    result.Add(s);
            result.AddRange(PlateEndCandidates(mark,raw,x,y,tolerance));
            return result.OrderBy(s=>s.Distance).ThenBy(s=>s.Anchor.InstanceId).ToList();
        }
        public static Point2 Resolve(ViewAnchor anchor,IList<ParametricProjection.Curve2> curves,AssemblyMark mark)
        {
            var a=Json.Copy(anchor);a.Kind=ViewAnchorKind.EdgePoint;a.Secondary=null;
            var b=ArrayAnchors.Current(mark,anchor.Secondary);
            if(b==null||a.InstanceId!=b.InstanceId)return null;
            var pa=ViewAnnotations.ResolveAnchor(a,curves,null,1,out _,null,mark);
            var pb=ViewAnnotations.ResolveAnchor(b,curves,null,1,out _,null,mark);
            if(pa==null||pb==null)return null;
            return new Point2((pa.X+pb.X)/2,(pa.Y+pb.Y)/2);
        }
    }
}
