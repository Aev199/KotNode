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
