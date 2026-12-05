using System;
using System.Collections.Generic;
using System.Linq;
namespace KotNode.Core
{
    public static class ViewAngularLines
    {
        // Select a semantic straight edge, never a facet of a bend or circle.
        public static bool Straight(ViewAnchor anchor,IList<ParametricProjection.Curve2> curves,AssemblyMark mark,
            out ViewAnchor effective,out Point2 origin,out Point2 direction)
        {
            effective=ArrayAnchors.Current(mark,anchor);origin=direction=null;
            if(effective==null||effective.Kind!=ViewAnchorKind.EdgePoint)return false;
            var current=effective;
            var source=curves.Where(c=>c.InstanceId==current.InstanceId&&c.SourceKey==current.SourceKey).ToList();
            if(source.Count==0||source.Any(c=>c.Circular)||!WeldSections.TryLocalFrame(effective,source,out origin,out direction))return false;
            var p=origin;var u=direction;
            return source.All(c=>new[]{c.At(0),c.At(1)}.All(q=>Math.Abs((q.X-p.X)*u.Y-(q.Y-p.Y)*u.X)<1e-5));
        }
        public static bool Resolve(ViewAnchor first,ViewAnchor second,IList<ParametricProjection.Curve2> curves,AssemblyMark mark,
            out Point2 center,out Point2 a,out Point2 b)
        {
            center=a=b=null;
            if(!Straight(first,curves,mark,out var ea,out var p,out var u)||
               !Straight(second,curves,mark,out var eb,out var q,out var v)||
               ea.InstanceId==eb.InstanceId&&ea.SourceKey==eb.SourceKey)return false;
            double det=u.X*v.Y-u.Y*v.X;if(Math.Abs(det)<1e-6)return false;
            double t=((q.X-p.X)*v.Y-(q.Y-p.Y)*v.X)/det;
            center=new Point2(p.X+t*u.X,p.Y+t*u.Y);
            if(!Guard.Finite(center.X)||!Guard.Finite(center.Y))return false;
            a=RayPoint(ea,p,center,curves);b=RayPoint(eb,q,center,curves);
            return true;
        }
        public static void Ends(ViewAnchor anchor,IList<ParametricProjection.Curve2> curves,AssemblyMark mark,out Point2 start,out Point2 end)
        {
            start=end=null;
            if(!Straight(anchor,curves,mark,out var effective,out var p,out var u))return;
            var points=curves.Where(c=>c.InstanceId==effective.InstanceId&&c.SourceKey==effective.SourceKey)
                .SelectMany(c=>new[]{c.At(0),c.At(1)}).OrderBy(q=>(q.X-p.X)*u.X+(q.Y-p.Y)*u.Y).ToList();
            start=points.First();end=points.Last();
        }
        static Point2 RayPoint(ViewAnchor anchor,Point2 selected,Point2 center,IList<ParametricProjection.Curve2> curves)
        {
            double Distance(Point2 p)=>(p.X-center.X)*(p.X-center.X)+(p.Y-center.Y)*(p.Y-center.Y);
            if(Distance(selected)>1e-8)return selected;
            return curves.Where(c=>c.InstanceId==anchor.InstanceId&&c.SourceKey==anchor.SourceKey)
                .SelectMany(c=>new[]{c.At(0),c.At(1)}).OrderByDescending(Distance).First();
        }

    }
}
