using System;
using System.Collections.Generic;
using System.Linq;

namespace KotNode.Core
{
    // Exact line or minor circular arc. Used for area, bounds and intersection checks.
    internal sealed class ContourEdge
    {
        internal Point2 A,B,Center;
        internal double Radius,Start,Sweep;
        internal bool Arc=>Center!=null;
        const double E=PolygonChecks.Eps;
        internal static double Cross(Point2 a,Point2 b)=>a.X*b.Y-a.Y*b.X;
        internal static double Distance(Point2 a,Point2 b)=>PolygonChecks.Distance(a,b);
        internal static ContourEdge Create(Point2 a,Point2 b,double bulge=0)
        {
            Guard.Require(PolygonChecks.ValidPoint(a)&&PolygonChecks.ValidPoint(b)&&Distance(a,b)>E&&Guard.Finite(bulge),"Вырожденный участок обработанного контура.");
            var edge=new ContourEdge{A=a,B=b};
            if(Math.Abs(bulge)<1e-14)return edge;
            double factor=(1-bulge*bulge)/(4*bulge);
            edge.Center=new Point2((a.X+b.X)/2-(b.Y-a.Y)*factor,(a.Y+b.Y)/2+(b.X-a.X)*factor);
            edge.Radius=Distance(a,b)*(1+bulge*bulge)/(4*Math.Abs(bulge));
            edge.Start=Math.Atan2(a.Y-edge.Center.Y,a.X-edge.Center.X);edge.Sweep=4*Math.Atan(bulge);
            Guard.Require(PolygonChecks.ValidPoint(edge.Center)&&Guard.Positive(edge.Radius)&&Math.Abs(edge.Sweep)<Math.PI,"Недопустимая дуга скругления.");
            return edge;
        }
        static double Mod(double a){double tau=2*Math.PI;return (a%tau+tau)%tau;}
        internal bool HasAngle(double angle)
        {
            double t=Sweep>=0?Mod(angle-Start):Mod(Start-angle);
            if(t>2*Math.PI-E/Radius)t=0;
            return t<=Math.Abs(Sweep)+E/Radius;
        }
        internal Point2 PointAt(double t)
        {
            if(t==0)return A;if(t==1)return B;
            return Arc?new Point2(Center.X+Radius*Math.Cos(Start+Sweep*t),Center.Y+Radius*Math.Sin(Start+Sweep*t)):
                new Point2(A.X+(B.X-A.X)*t,A.Y+(B.Y-A.Y)*t);
        }
        internal double DistanceTo(Point2 p)
        {
            if(Arc)
            {
                double angle=Math.Atan2(p.Y-Center.Y,p.X-Center.X);
                if(HasAngle(angle))return Math.Abs(Distance(p,Center)-Radius);
                return Math.Min(Distance(p,A),Distance(p,B));
            }
            double dx=B.X-A.X,dy=B.Y-A.Y,t=Math.Max(0,Math.Min(1,((p.X-A.X)*dx+(p.Y-A.Y)*dy)/(dx*dx+dy*dy)));
            return Distance(p,PointAt(t));
        }
        internal IEnumerable<Point2> Extrema()
        {
            yield return A;yield return B;
            if(Arc)foreach(double angle in new[]{0.0,Math.PI/2,Math.PI,3*Math.PI/2})
                if(HasAngle(angle))yield return new Point2(Center.X+Radius*Math.Cos(angle),Center.Y+Radius*Math.Sin(angle));
        }
        internal bool CrossesRay(Point2 p)
        {
            if(!Arc)return (A.Y>p.Y)!=(B.Y>p.Y)&&p.X<(B.X-A.X)*(p.Y-A.Y)/(B.Y-A.Y)+A.X;
            var cuts=new List<double>{0,1};
            foreach(double angle in new[]{Math.PI/2,3*Math.PI/2})
                if(HasAngle(angle))
                {
                    double delta=Sweep>0?Mod(angle-Start):-Mod(Start-angle);
                    double t=delta/Sweep;if(t>1e-12&&t<1-1e-12)cuts.Add(t);
                }
            cuts.Sort();bool odd=false;
            for(int i=0;i<cuts.Count-1;i++)
            {
                var a=PointAt(cuts[i]);var b=PointAt(cuts[i+1]);
                if((a.Y>p.Y)==(b.Y>p.Y))continue;
                double dy=p.Y-Center.Y,dx=Math.Sqrt(Math.Max(0,Radius*Radius-dy*dy));
                double sign=Math.Cos(Start+Sweep*(cuts[i]+cuts[i+1])/2)>=0?1:-1;
                if(Center.X+sign*dx>p.X)odd=!odd;
            }
            return odd;
        }
        internal static List<Point2> Intersections(ContourEdge a,ContourEdge b)
        {
            var result=new List<Point2>();
            Action<Point2> add=p=>{if(!result.Any(q=>Distance(p,q)<=E))result.Add(p);};
            if(!a.Arc&&!b.Arc)
            {
                var r=new Point2(a.B.X-a.A.X,a.B.Y-a.A.Y);var s=new Point2(b.B.X-b.A.X,b.B.Y-b.A.Y);
                var d=new Point2(b.A.X-a.A.X,b.A.Y-a.A.Y);double den=Cross(r,s);
                if(Math.Abs(den)<=E*Math.Max(Distance(a.A,a.B),Distance(b.A,b.B)))
                {
                    foreach(var p in new[]{a.A,a.B,b.A,b.B})if(a.DistanceTo(p)<=E&&b.DistanceTo(p)<=E)add(p);
                }
                else
                {
                    double t=Cross(d,s)/den,u=Cross(d,r)/den;
                    double ta=E/Distance(a.A,a.B),tb=E/Distance(b.A,b.B);
                    if(t>=-ta&&t<=1+ta&&u>=-tb&&u<=1+tb)add(a.PointAt(Math.Max(0,Math.Min(1,t))));
                }
                return result;
            }
            if(!a.Arc||!b.Arc)
            {
                var line=a.Arc?b:a;var arc=a.Arc?a:b;
                double dx=line.B.X-line.A.X,dy=line.B.Y-line.A.Y,l2=dx*dx+dy*dy;
                double t=((arc.Center.X-line.A.X)*dx+(arc.Center.Y-line.A.Y)*dy)/l2;
                var foot=line.PointAt(t);double disc=arc.Radius*arc.Radius-Math.Pow(Distance(foot,arc.Center),2);
                if(disc< -E*(2*arc.Radius+E))return result;
                double dt=Math.Sqrt(Math.Max(0,disc)/l2),tol=E/Math.Sqrt(l2);
                foreach(double u in new[]{t-dt,t+dt})if(u>=-tol&&u<=1+tol)
                {
                    var p=line.PointAt(Math.Max(0,Math.Min(1,u)));
                    if(arc.HasAngle(Math.Atan2(p.Y-arc.Center.Y,p.X-arc.Center.X)))add(p);
                }
                return result;
            }
            double distance=Distance(a.Center,b.Center);
            if(distance<=E)
            {
                if(Math.Abs(a.Radius-b.Radius)<=E)foreach(var p in new[]{a.A,a.B,b.A,b.B})
                    if(a.DistanceTo(p)<=E&&b.DistanceTo(p)<=E)add(p);
                return result;
            }
            if(distance>a.Radius+b.Radius+E||distance<Math.Abs(a.Radius-b.Radius)-E)return result;
            double along=(a.Radius*a.Radius-b.Radius*b.Radius+distance*distance)/(2*distance);
            double h2=a.Radius*a.Radius-along*along;
            if(h2< -E*(2*a.Radius+E))return result;
            double vx=(b.Center.X-a.Center.X)/distance,vy=(b.Center.Y-a.Center.Y)/distance;
            double h=Math.Sqrt(Math.Max(0,h2));
            foreach(double sign in new[]{-1.0,1.0})
            {
                var p=new Point2(a.Center.X+along*vx-sign*h*vy,a.Center.Y+along*vy+sign*h*vx);
                if(a.HasAngle(Math.Atan2(p.Y-a.Center.Y,p.X-a.Center.X))&&b.HasAngle(Math.Atan2(p.Y-b.Center.Y,p.X-b.Center.X)))add(p);
            }
            return result;
        }
    }
}
