using System;
using System.Collections.Generic;
using System.Linq;
namespace KotNode.Core
{
    public sealed class WeldBoundary
    {
        public ViewAnchor Edge { get; set; }
        public bool ExtendEdge { get; set; }
        // Positive clearance is measured inward along the weld, in model mm.
        public double ClearanceMm { get; set; }
    }
    public static class WeldBounds
    {
        const double E=1e-7;
        public static void Validate(WeldBoundary boundary)
        {
            if(boundary==null)return;
            ViewAnnotations.ValidateAnchor(boundary.Edge);
            Guard.Require(boundary.Edge.Kind==ViewAnchorKind.EdgePoint&&Guard.Finite(boundary.ClearanceMm)&&boundary.ClearanceMm>=0&&boundary.ClearanceMm<=10000,"Граница шва требует кромки и неотрицательного отступа до 10000 мм.");
        }
        static bool Parameter(ParametricProjection.Curve2 c,Point2 p,out double t,bool extend=false)
        {
            t=0;
            if(!c.Circular)
            {
                double x=c.X1-c.X0,y=c.Y1-c.Y0,len=x*x+y*y;if(len<E*E)return false;
                t=((p.X-c.X0)*x+(p.Y-c.Y0)*y)/len;
                if(Math.Abs((p.X-c.X0)*y-(p.Y-c.Y0)*x)>E*Math.Sqrt(len))return false;
            }
            else
            {
                if(c.Radius<=E||Math.Abs(c.Sweep)<=E)return false;
                double angle=Math.Atan2(p.Y-c.Y0,p.X-c.X0),d=(angle-c.Start)*Math.Sign(c.Sweep);
                d=(d%(2*Math.PI)+2*Math.PI)%(2*Math.PI);t=d/Math.Abs(c.Sweep);
                if(Math.Abs(Math.Sqrt((p.X-c.X0)*(p.X-c.X0)+(p.Y-c.Y0)*(p.Y-c.Y0))-c.Radius)>E)return false;
            }
            return extend&&!c.Circular||t>=-E&&t<=1+E;
        }
        static IEnumerable<Point2> Intersections(ParametricProjection.Curve2 a,ParametricProjection.Curve2 b)
        {
            if(!a.Circular&&!b.Circular)
            {
                double ax=a.X1-a.X0,ay=a.Y1-a.Y0,bx=b.X1-b.X0,by=b.Y1-b.Y0,det=ax*by-ay*bx;
                if(Math.Abs(det)<=E*Math.Sqrt((ax*ax+ay*ay)*(bx*bx+by*by)))yield break;
                double qx=b.X0-a.X0,qy=b.Y0-a.Y0,t=(qx*by-qy*bx)/det;
                yield return new Point2(a.X0+ax*t,a.Y0+ay*t);yield break;
            }
            if(a.Circular&&b.Circular)
            {
                double dx=b.X0-a.X0,dy=b.Y0-a.Y0,d=Math.Sqrt(dx*dx+dy*dy);
                if(d<=E||d>a.Radius+b.Radius+E||d<Math.Abs(a.Radius-b.Radius)-E)yield break;
                double x=(a.Radius*a.Radius-b.Radius*b.Radius+d*d)/(2*d),h2=a.Radius*a.Radius-x*x;if(h2< -E)yield break;
                double h=Math.Sqrt(Math.Max(0,h2)),px=a.X0+x*dx/d,py=a.Y0+x*dy/d;
                yield return new Point2(px-h*dy/d,py+h*dx/d);
                if(h>E)yield return new Point2(px+h*dy/d,py-h*dx/d);yield break;
            }
            var line=a.Circular?b:a;var circle=a.Circular?a:b;
            double vx=line.X1-line.X0,vy=line.Y1-line.Y0,ox=line.X0-circle.X0,oy=line.Y0-circle.Y0;
            double aa=vx*vx+vy*vy,bb=2*(vx*ox+vy*oy),cc=ox*ox+oy*oy-circle.Radius*circle.Radius,disc=bb*bb-4*aa*cc;
            if(aa<=E*E||disc< -E)yield break;
            double root=Math.Sqrt(Math.Max(0,disc));
            foreach(double t in new[]{(-bb-root)/(2*aa),(-bb+root)/(2*aa)})yield return new Point2(line.X0+vx*t,line.Y0+vy*t);
        }
        static bool Boundary(WeldBoundary boundary,IList<ParametricProjection.Curve2> source,IList<ParametricProjection.Curve2> curves,AssemblyMark mark,out double value,out string reason)
        {
            value=0;reason=null;var edge=ArrayAnchors.Current(mark,boundary.Edge);if(edge==null){reason="Ограничивающий элемент отсутствует.";return false;}
            var limits=curves.Where(c=>c.InstanceId==edge.InstanceId&&c.SourceKey==edge.SourceKey).ToList();
            if(limits.Count==0){reason="Ограничивающая кромка отсутствует на исходном виде.";return false;}
            var hits=new List<Tuple<double,double>>();
            foreach(var a in source)
            foreach(var b in limits)
            foreach(var p in Intersections(a,b))
            {
                if(!Parameter(a,p,out var ta)||!Parameter(b,p,out var tb,boundary.ExtendEdge))continue;
                double x=a.SourceFrom+(a.SourceTo-a.SourceFrom)*ta,y=b.SourceFrom+(b.SourceTo-b.SourceFrom)*tb;
                if(!hits.Any(h=>Math.Abs(h.Item1-x)<E&&Math.Abs(h.Item2-y)<E))hits.Add(Tuple.Create(x,y));
            }
            var sorted=hits.OrderBy(h=>Math.Abs(h.Item2-edge.Param)).ToList();if(sorted.Count==0){reason=boundary.ExtendEdge?"Продолжение выбранной кромки не пересекает исходную кромку в её физических пределах.":"Ограничивающая кромка не пересекает участок исходной кромки. Для ребра, не доходящего до неё, включите продолжение кромки.";return false;}
            if(sorted.Count>1&&Math.Abs(Math.Abs(sorted[0].Item2-edge.Param)-Math.Abs(sorted[1].Item2-edge.Param))<E){reason="Несколько равнозначных пересечений: укажите кромку ближе к нужному пересечению.";return false;}
            value=sorted[0].Item1;return true;
        }
        public static WeldBoundary LogicalBoundary(ViewWeldOverlay weld,bool start)
            =>start!=weld.ReverseBoundaryLabels?weld.StartBoundary:weld.EndBoundary;
        public static void SetLogicalBoundary(ViewWeldOverlay weld,bool start,WeldBoundary boundary)
        {if(start!=weld.ReverseBoundaryLabels)weld.StartBoundary=boundary;else weld.EndBoundary=boundary;}
        public static double SourceParameter(CurveChain chain,double parameter)
        {
            double at=parameter*chain.TotalLength,done=0;
            foreach(var curve in chain.Segments)
            {
                double length=ViewLineOverrides.CurveLength(curve);
                if(at<=done+length+E&&length>E)return curve.SourceFrom+(curve.SourceTo-curve.SourceFrom)*Math.Max(0,Math.Min(1,(at-done)/length));
                done+=length;
            }
            return chain.Segments.Last().SourceTo;
        }
        public static bool TryResolve(ViewWeldOverlay weld,IList<ParametricProjection.Curve2> curves,AssemblyMark mark,out ViewWeldOverlay resolved)
            =>TryResolve(weld,curves,mark,out resolved,out _);
        public static bool TryResolve(ViewWeldOverlay weld,IList<ParametricProjection.Curve2> curves,AssemblyMark mark,out ViewWeldOverlay resolved,out string reason)
        {
            resolved=weld;reason=null;if(weld.StartBoundary==null&&weld.EndBoundary==null)return true;
            var source=curves.Where(c=>c.InstanceId==weld.InstanceId&&c.SourceKey==weld.SourceKey).ToList();if(source.Count==0){reason="Исходная кромка шва отсутствует на виде.";return false;}
            double from=weld.From,to=weld.To;
            if(weld.StartBoundary!=null&&!Boundary(weld.StartBoundary,source,curves,mark,out from,out reason))return false;
            if(weld.EndBoundary!=null&&!Boundary(weld.EndBoundary,source,curves,mark,out to,out reason))return false;
            var unit=source.Select(c=>new{Length=ViewLineOverrides.CurveLength(c),Span=Math.Abs(c.SourceTo-c.SourceFrom)}).FirstOrDefault(p=>p.Span>E&&p.Length>E);
            if(unit==null){reason="Невозможно измерить исходную кромку.";return false;}double length=unit.Length/unit.Span;
            from+=(weld.StartBoundary?.ClearanceMm??0)/length;to-=(weld.EndBoundary?.ClearanceMm??0)/length;
            if(from< -E||to>1+E||to-from<=E){reason="Границы перепутаны или отступы поглощают участок. Поменяйте порядок начала/конца или уменьшите отступы.";return false;}
            resolved=Json.Copy(weld);resolved.From=Math.Max(0,from);resolved.To=Math.Min(1,to);
            // A resolved copy can cross view planes; its source-view references
            // must not be evaluated a second time against a different projection.
            resolved.StartBoundary=null;resolved.EndBoundary=null;return true;
        }
    }
}
