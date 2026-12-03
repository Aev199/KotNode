using System;
using System.Collections.Generic;
using System.Linq;
namespace KotNode.Core
{
    // Intersection of two semantic straight edges; no stored world coordinate
    // and no fallback to a nearby unrelated edge after geometry changes.
    public static class ViewIntersections
    {
        static bool Cross(ParametricProjection.Curve2 a,ParametricProjection.Curve2 b,out Point2 point,out double ta,out double tb)
        {
            point=null;ta=tb=0;
            double ax=a.X1-a.X0,ay=a.Y1-a.Y0,bx=b.X1-b.X0,by=b.Y1-b.Y0,det=ax*by-ay*bx;
            if(Math.Abs(det)<1e-9*Math.Sqrt((ax*ax+ay*ay)*(bx*bx+by*by)))return false;
            double qx=b.X0-a.X0,qy=b.Y0-a.Y0;
            ta=(qx*by-qy*bx)/det;tb=(qx*ay-qy*ax)/det;
            if(!Guard.Finite(ta)||!Guard.Finite(tb)||ta< -1e-7||ta>1+1e-7||tb< -1e-7||tb>1+1e-7)return false;
            point=new Point2(a.X0+ax*ta,a.Y0+ay*ta);return true;
        }
        static ViewAnchor Edge(ParametricProjection.Curve2 c,double t)=>new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=c.InstanceId,SourceKey=c.SourceKey,Param=Math.Max(0,Math.Min(1,c.SourceFrom+(c.SourceTo-c.SourceFrom)*t))};
        public static AnchorSnap Snap(IEnumerable<ParametricProjection.Curve2> curves,double x,double y,double tolerance,ViewAnchor primary=null)
            =>SnapCandidates(curves,x,y,tolerance,primary).FirstOrDefault();
        public static List<AnchorSnap> SnapCandidates(IEnumerable<ParametricProjection.Curve2> curves,double x,double y,double tolerance,ViewAnchor primary=null)
        {
            var near=curves.Where(c=>!c.Circular&&ViewLineOverrides.HasSource(c)&&
                ViewLineOverrides.DistanceToCurve(c,x,y,out _,out _,out _)<=tolerance).ToList();
            var result=new List<AnchorSnap>();
            for(int i=0;i<near.Count;i++)for(int j=i+1;j<near.Count;j++)
            {
                var a=near[i];var b=near[j];if(a.InstanceId==b.InstanceId&&a.SourceKey==b.SourceKey)continue;
                if(primary!=null)
                {
                    if(b.InstanceId==primary.InstanceId&&b.SourceKey==primary.SourceKey){var swap=a;a=b;b=swap;}
                    if(a.InstanceId!=primary.InstanceId||a.SourceKey!=primary.SourceKey)continue;
                }
                if(!Cross(a,b,out var p,out var ta,out var tb))continue;
                double d=Math.Sqrt((p.X-x)*(p.X-x)+(p.Y-y)*(p.Y-y));if(d>tolerance)continue;
                var anchor=Edge(a,ta);anchor.Kind=ViewAnchorKind.EdgeIntersection;anchor.Secondary=Edge(b,tb);
                if(result.Any(s=>s.Anchor.InstanceId==anchor.InstanceId&&s.Anchor.SourceKey==anchor.SourceKey&&
                    s.Anchor.Secondary.InstanceId==anchor.Secondary.InstanceId&&s.Anchor.Secondary.SourceKey==anchor.Secondary.SourceKey&&
                    Math.Abs(s.Point.X-p.X)+Math.Abs(s.Point.Y-p.Y)<1e-6))continue;
                result.Add(new AnchorSnap{Anchor=anchor,Point=p,Distance=d,Label="Пересечение кромок"});
            }
            return result.OrderBy(s=>s.Distance).ToList();
        }
        public static Point2 Resolve(ViewAnchor anchor,IList<ParametricProjection.Curve2> curves,AssemblyMark mark)
        {
            var second=ArrayAnchors.Current(mark,anchor.Secondary);if(second==null)return null;
            if(anchor.AllowExtension)
            {
                var first=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=anchor.InstanceId,SourceKey=anchor.SourceKey,Param=anchor.Param};
                return WeldSections.TryCorner(first,second,curves,out var corner,out _,out _,true)?corner:null;
            }
            Point2 best=null;double score=double.PositiveInfinity;
            foreach(var a in curves.Where(c=>!c.Circular&&c.InstanceId==anchor.InstanceId&&c.SourceKey==anchor.SourceKey))
            foreach(var b in curves.Where(c=>!c.Circular&&c.InstanceId==second.InstanceId&&c.SourceKey==second.SourceKey))
            {
                if(!Cross(a,b,out var p,out var ta,out var tb))continue;
                double distance=Math.Abs(a.SourceFrom+(a.SourceTo-a.SourceFrom)*ta-anchor.Param)+Math.Abs(b.SourceFrom+(b.SourceTo-b.SourceFrom)*tb-second.Param);
                if(distance<score){score=distance;best=p;}
            }
            return best;
        }
        public static ViewAnchor Upgrade(ViewAnchor anchor,IList<ParametricProjection.Curve2> curves,AssemblyMark mark)
        {
            // Only an exact old intersection can be promoted automatically. An
            // intentional interior point remains an interior point.
            if(anchor==null||anchor.Kind!=ViewAnchorKind.EdgePoint||anchor.Param<1e-7||anchor.Param>1-1e-7||anchor.ArrayRuleId!=Guid.Empty)return anchor;
            var point=ViewAnnotations.ResolveAnchor(anchor,curves,null,1,out _,null,mark);if(point==null)return anchor;
            var snap=Snap(curves,point.X,point.Y,1e-5,anchor);return snap?.Anchor??anchor;
        }
    }
}
