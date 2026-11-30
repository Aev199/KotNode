using System;
using System.Linq;
using KotNode.Core;

static class ContourEdgeTests
{
    static int checks;
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);checks++;Console.WriteLine("PASS exact contour: "+message);}
    static Point2 P(double x,double y)=>new Point2(x,y);
    static ContourEdge Arc(double x,double y,double r,double start,double sweep)
        =>ContourEdge.Create(P(x+r*Math.Cos(start),y+r*Math.Sin(start)),P(x+r*Math.Cos(start+sweep),y+r*Math.Sin(start+sweep)),Math.Tan(sweep/4));
    public static void Run()
    {
        var q=Arc(0,0,1,0,Math.PI/2);
        var second=Arc(1,0,1,100*Math.PI/180,160*Math.PI/180);
        var hit=ContourEdge.Intersections(q,second);
        Check(hit.Count==1&&Math.Abs(hit[0].X-.5)<1e-7&&Math.Abs(hit[0].Y-Math.Sqrt(3)/2)<1e-7,"arc-arc interior intersection matches analytic circle solution");
        Check(ContourEdge.Intersections(q,Arc(3,0,1,Math.PI/2,Math.PI/2)).Count==0,"separate circles have no intersections");
        Check(ContourEdge.Intersections(q,Arc(.1,0,.1,0,Math.PI/2)).Count==0,"contained circle has no false intersection");
        var a=Arc(0,0,1,-Math.PI/4,Math.PI/2);var b=Arc(2,0,1,3*Math.PI/4,Math.PI/2);
        hit=ContourEdge.Intersections(a,b);
        Check(hit.Count==1&&Math.Abs(hit[0].X-1)<1e-7&&Math.Abs(hit[0].Y)<1e-7,"arc-arc tangency yields one contact");
        hit=ContourEdge.Intersections(q,Arc(0,0,1,Math.PI/4,Math.PI/2));
        Check(hit.Count==2,"coincident arcs expose both overlap endpoints");
        hit=ContourEdge.Intersections(q,Arc(0,0,1,Math.PI/2,Math.PI/2));
        Check(hit.Count==1,"adjacent same-circle arcs share only one endpoint");
        var top=Arc(0,0,1,Math.PI/4,Math.PI/2);
        Check(ContourEdge.Intersections(top,ContourEdge.Create(P(-2,1),P(2,1))).Count==1,"line-arc tangent detected exactly");
        Check(ContourEdge.Intersections(top,ContourEdge.Create(P(-2,1.000001),P(2,1.000001))).Count==0,"line just outside circle is not a false crossing");
        Check(ContourEdge.Intersections(top,ContourEdge.Create(P(-2,.999999),P(2,.999999))).Count==2,"near-tangent secant retains both intersections");
        Check(ContourEdge.Intersections(q,ContourEdge.Create(P(2,0),P(3,0))).Count==0,"infinite-line solution outside finite segment rejected");
        Check(Math.Abs(q.DistanceTo(P(-1,0))-Math.Sqrt(2))<1e-7,"distance outside arc angular interval uses endpoint");
        Check(Math.Abs(q.DistanceTo(P(Math.Sqrt(2),Math.Sqrt(2)))-1)<1e-7,"distance inside arc interval uses circle radius");
        Check(top.CrossesRay(P(-2,.5))==false&&top.CrossesRay(P(0,.9))&&top.CrossesRay(P(2,.9))==false,"ray parity handles both branches around arc extremum");
        var clockwise=Arc(0,0,1,3*Math.PI/4,-Math.PI/2);
        Check(clockwise.CrossesRay(P(0,.9))&&clockwise.CrossesRay(P(-2,.9))==false,"clockwise ray parity matches reversed geometric arc");
        var first=ContourEdge.Create(P(0,0),P(2,0));
        Check(ContourEdge.Intersections(first,ContourEdge.Create(P(1,0),P(3,0))).Count==2,"overlapping straight edges expose overlap endpoints");
        Check(ContourEdge.Intersections(first,ContourEdge.Create(P(2,0),P(3,0))).Count==1,"adjacent straight edges share one endpoint");
        Console.WriteLine(checks+" exact-contour checks passed");
    }
}
