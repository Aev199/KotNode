using System;
using System.Collections.Generic;
using System.Linq;
using KotNode.Core;
static class AngularLineDimensionTests
{
    static void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS two-line angle: "+name);}
    static double Acute(ResolvedDimension d)
    {
        var ax=d.LineAEnd.X-d.LineAStart.X;var ay=d.LineAEnd.Y-d.LineAStart.Y;
        var bx=d.LineBEnd.X-d.LineBStart.X;var by=d.LineBEnd.Y-d.LineBStart.Y;
        return Math.Atan2(Math.Abs(ax*by-ay*bx),Math.Abs(ax*bx+ay*by));
    }
    internal static void Run()
    {
        var m=new AssemblyMark{Schema=33};
        var bar=m.AddPart(new PartDefinition{Name="Анкер",Kind=PartKind.Rebar,Rebar=new RebarShape{Diameter=20,
            BendRadii=new List<double>{90},Points=new List<Vector3>{new Vector3(0,0,0),new Vector3(-120,0,0),new Vector3(-986,0,-500)}}},new RigidPlacement{Origin=new Vector3(300,200,-10)});
        var plate=m.AddPart(new PartDefinition{Name="Пластина",Kind=PartKind.RectangularPlate,
            Plate=new RectangularPlateShape{Length=2000,Width=2000,Thickness=12}},new RigidPlacement());
        ParametricEngine.Solve(m);
        var frame=new RigidPlacement{AxisX=new Vector3(1,0,0),AxisY=new Vector3(0,0,1)};
        List<ParametricProjection.Curve2> Project()=>ParametricProjection.BuildStable(m,frame,false,true).Curves;
        var curves=Project();
        var slope=curves.First(c=>c.InstanceId==bar.Id&&c.SourceKey.Contains("sil:seg:1:"));
        var support=curves.Where(c=>c.InstanceId==plate.Id&&!c.Circular&&Math.Abs(c.Y1-c.Y0)<1e-6).OrderByDescending(ViewLineOverrides.CurveLength).First();
        ViewAnchor Edge(ParametricProjection.Curve2 c)=>new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=c.InstanceId,SourceKey=c.SourceKey,Param=(c.SourceFrom+c.SourceTo)/2};
        var dim=new ViewDimension{Kind=ViewDimensionKind.Angular,AngularByLines=true,AnchorA=Edge(slope),AnchorB=Edge(support),OffsetX=80,OffsetY=-60};
        var resolved=ViewAnnotations.ResolveDimensions(new[]{Json.Copy(dim)},curves,null,20,out var lost,null,m).Single();
        Check(lost==0&&Math.Abs(Acute(resolved)-Math.Atan2(500,866))<1e-6,"bent anchor and plate resolve about 30 degrees without a vertex anchor");
        m.Parts.Single(p=>p.Kind==PartKind.Rebar).Rebar.Points[2]=new Vector3(-986,0,-866);ParametricEngine.Solve(m);
        curves=Project();resolved=ViewAnnotations.ResolveDimensions(new[]{dim},curves,null,20,out lost,null,m).Single();
        Check(lost==0&&Math.Abs(Acute(resolved)-Math.PI/4)<1e-6,"same edge references follow anchor inclination to 45 degrees");
        Check(Math.Abs(resolved.LinePoint.X-resolved.Center.X-80)<1e-6&&Math.Abs(resolved.LinePoint.Y-resolved.Center.Y+60)<1e-6,
            "arc offset follows the recomputed virtual vertex");
        curves.RemoveAll(c=>c.InstanceId==plate.Id);
        Check(ViewAnnotations.ResolveDimensions(new[]{dim},curves,null,20,out lost,null,m).Count==0&&lost==1,"missing plate edge does not retarget the angle");
        var id=Guid.NewGuid();
        var first=new ParametricProjection.Curve2{InstanceId=id,SourceKey="first",X0=0,Y0=0,X1=100,Y1=0};
        var second=new ParametricProjection.Curve2{InstanceId=id,SourceKey="second",X0=200,Y0=100,X1=300,Y1=200};
        curves=new List<ParametricProjection.Curve2>{first,second};
        dim=new ViewDimension{Kind=ViewDimensionKind.Angular,AngularByLines=true,AnchorA=Edge(first),AnchorB=Edge(second),OffsetX=25,OffsetY=20};
        resolved=ViewAnnotations.ResolveDimensions(new[]{dim},curves,null,20,out lost).Single();
        Check(lost==0&&Math.Abs(resolved.Center.X-100)<1e-6&&Math.Abs(resolved.Center.Y)<1e-6,"disjoint lines intersect on their extensions");
        dim.AnchorA.Param=1;
        Check(ViewAnnotations.ResolveDimensions(new[]{dim},curves,null,20,out lost).Count==1&&lost==0,"click at the virtual vertex still defines a line direction");
        second.Y1=second.Y0;
        Check(ViewAnnotations.ResolveDimensions(new[]{dim},curves,null,20,out lost).Count==0&&lost==1,"parallel lines give an unresolved angle");
        second.Y1=200;second.Circular=true;second.Radius=100;second.Sweep=1;
        Check(ViewAnnotations.ResolveDimensions(new[]{dim},curves,null,20,out lost).Count==0&&lost==1,"circular bend is not silently treated as a straight edge");
        second.Circular=false;
        curves.Add(new ParametricProjection.Curve2{InstanceId=id,SourceKey="second",X0=300,Y0=200,X1=320,Y1=250,SourceFrom=.5});
        Check(ViewAnnotations.ResolveDimensions(new[]{dim},curves,null,20,out lost).Count==0&&lost==1,"noncollinear faceted bend cannot become a tangent by accident");
    }
}
