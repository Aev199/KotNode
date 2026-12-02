using System;
using System.Collections.Generic;
using KotNode.Core;
static class IntersectionAnchorTests
{
    static void Check(bool v,string name){if(!v)throw new Exception(name);Console.WriteLine("PASS intersection anchor: "+name);}
    internal static void Run()
    {
        var primary=Guid.NewGuid();var second=Guid.NewGuid();
        var a=new ParametricProjection.Curve2{InstanceId=primary,SourceKey="slope",X0=0,Y0=1000,X1=1000,Y1=500};
        var b=new ParametricProjection.Curve2{InstanceId=second,SourceKey="rib",X0=600,Y0=0,X1=600,Y1=1200};
        var curves=new List<ParametricProjection.Curve2>{a,b};
        var snap=ViewAnnotations.SnapAnchor(ViewLineOverrides.Chain(curves),600.2,700.1,15,false,false,true);
        Check(snap?.Anchor.Kind==ViewAnchorKind.EdgeIntersection,"a near corner click picks the semantic intersection rather than an arbitrary fraction");
        a.Y1=300;
        var p=ViewAnnotations.ResolveAnchor(Json.Copy(snap.Anchor),curves,null,20,out _);
        Check(Math.Abs(p.X-600)<1e-8&&Math.Abs(p.Y-580)<1e-8,"dimension attachment follows the moved intersection when brace angle changes");
        b.X0=b.X1=700;
        p=ViewAnnotations.ResolveAnchor(snap.Anchor,curves,null,20,out _);
        Check(Math.Abs(p.X-700)<1e-8&&Math.Abs(p.Y-510)<1e-8,"both supporting edges remain associative");
        curves.Remove(b);
        Check(ViewAnnotations.ResolveAnchor(snap.Anchor,curves,null,20,out _)==null,"missing secondary edge does not teleport the dimension to a nearby endpoint");
        curves.Add(b);a.Y1=500;b.X0=b.X1=600;
        var old=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=primary,SourceKey="slope",Param=.6};
        var upgraded=ViewIntersections.Upgrade(old,curves,null);
        Check(upgraded.Kind==ViewAnchorKind.EdgeIntersection,"exact existing intersection can be upgraded before changing parameters");
        old.Param=.4;
        Check(ViewIntersections.Upgrade(old,curves,null).Kind==ViewAnchorKind.EdgePoint,"an intentional interior point is never guessed to be a corner");
        var partial=a.Piece(0,.2);
        Check(ViewAnnotations.ResolveAnchor(old,new[]{partial},null,20,out _)==null,"absent parameter range is unresolved instead of clamped to a different point");
    }
}
