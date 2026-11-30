using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using KotNode.Core;

static class PlateCornerTests
{
    static int checks;
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);checks++;Console.WriteLine("PASS plate corner: "+name);}
    static bool Near(double a,double b)=>Math.Abs(a-b)<1e-7;
    static void Reject(Action action,string name){bool fail=false;try{action();}catch(InvalidDataException){fail=true;}Check(fail,name);}
    static PartDefinition Example()=>new PartDefinition{Name="Ребро",Position="1",IncludeInSpec=true,Kind=PartKind.PolygonPlate,PolygonPlate=new PolygonPlateShape{Thickness=10,Outer=new List<Point2>{new Point2(0,0),new Point2(100,0),new Point2(100,80),new Point2(0,80)}}};
    static PlateCorner Cut(int vertex=1,double size=10,PlateCornerKind kind=PlateCornerKind.Chamfer)=>new PlateCorner{VertexIndex=vertex,Size=size,Kind=kind};
    public static void Run()
    {
        var part=Example();var shape=part.PolygonPlate;double full=part.UnitMassKg();
        Check(Near(shape.Contour().AreaMm2,8000)&&shape.Contour().EdgeKeys.SequenceEqual(new[]{"outer:0","outer:1","outer:2","outer:3"}),"untreated contour retains area and original edge identities");
        shape.Corners.Add(Cut());var contour=shape.Contour();
        Check(contour.Points.Count==5&&Near(shape.NetAreaMm2(),7950),"10 mm chamfer removes exact 50 mm2 triangle");
        Check(Near(part.UnitMassKg(),full-50*10*7850/1e9),"net mass follows physical corner cut");
        Check(contour.EdgeKeys.Contains("corner:1:chamfer")&&contour.EdgeKeys.Contains("outer:2")&&contour.VertexKeys.Contains("outer-v:3"),"new cut has own key and unrelated edges/vertices retain identity");
        shape.Corners[0].Kind=PlateCornerKind.RectangularRelief;contour=shape.Contour();
        Check(contour.Points.Count==6&&Near(shape.NetAreaMm2(),7900),"orthogonal relief removes exact 100 mm2 square");
        Check(contour.EdgeKeys.Contains("corner:1:relief:0")&&contour.EdgeKeys.Contains("corner:1:relief:1"),"relief sides have distinct semantic identities");
        shape.MassBasis=PlateMassBasis.BoundingRectangle;
        Check(Near(part.UnitMassKg(),full)&&AssemblyReporting.Designation(part)=="Лист 10×80×100 (заготовка)","stock mass and original blank dimensions ignore corner cuts");
        shape.MassBasis=PlateMassBasis.NetContour;shape.Outer.Reverse();shape.Corners[0].VertexIndex=2;
        Check(Near(shape.NetAreaMm2(),7900),"clockwise contour produces same physical cut and area");
        part=Example();shape=part.PolygonPlate;shape.Corners.Add(Cut(1,10));shape.Corners.Add(Cut(2,20));
        Check(Near(shape.NetAreaMm2(),7750),"multiple corners remove independent triangular areas");
        shape.Corners[1].Size=70;Reject(part.Validate,"adjacent cuts may not erase shared edge");
        part=Example();part.PolygonPlate.Corners.Add(Cut(99));Reject(part.Validate,"missing vertex rejected");
        part=Example();part.PolygonPlate.Corners.Add(Cut());part.PolygonPlate.Corners.Add(Cut());Reject(part.Validate,"duplicate corner ownership rejected");
        part=Example();part.PolygonPlate.Corners.Add(Cut(size:double.NaN));Reject(part.Validate,"nonfinite size rejected");
        part=Example();part.PolygonPlate.Corners.Add(Cut(size:0));Reject(part.Validate,"zero size rejected instead of degenerating edge identities");
        part=Example();part.PolygonPlate.Outer=new List<Point2>{new Point2(0,0),new Point2(100,0),new Point2(50,80)};part.PolygonPlate.Corners.Add(Cut(kind:PlateCornerKind.RectangularRelief));
        Reject(part.Validate,"rectangular relief requires a right angle");
        part=Example();shape=part.PolygonPlate;shape.Outer=new List<Point2>{new Point2(0,0),new Point2(100,0),new Point2(100,80),new Point2(50,80),new Point2(50,40),new Point2(0,40)};shape.Corners.Add(Cut(4));
        Reject(part.Validate,"concave corner treatment cannot add material");
        part=Example();shape=part.PolygonPlate;shape.Corners.Add(Cut(1,30));shape.RoundHoles.Add(new RoundHole{Center=new Point2(90,10),Radius=2});Reject(part.Validate,"corner cut reaching round hole rejected");
        part=Example();shape=part.PolygonPlate;shape.Corners.Add(Cut(1,30));shape.Holes.Add(new List<Point2>{new Point2(85,5),new Point2(90,5),new Point2(90,10),new Point2(85,10)});Reject(part.Validate,"corner cut reaching polygon hole rejected");
        part=Example();shape=part.PolygonPlate;shape.Corners.Add(Cut());shape.RoundHoles.Add(new RoundHole{Center=new Point2(50,40),Radius=5});
        Check(Near(shape.NetAreaMm2(),7950-25*Math.PI),"safe hole is still deducted after corner cut");
        var m=new AssemblyMark();m.AddPart(part,new RigidPlacement());Check(m.Schema==10,"adding processed plate promotes schema");
        var old=KotNode.Core.Json.Copy(m);old.Schema=9;Reject(old.Validate,"older schema cannot silently ignore treatments");
        m.Parameters.Add(new MarkParameter{Name="c",Value=15});m.Bindings.Add(new PartBinding{PartId=part.Id,Property=PlateCorners.BindingProperty(1),Formula="c"});
        ParametricEngine.Solve(m);Check(Near(m.Parts[0].PolygonPlate.Corners[0].Size,15),"corner setback follows parameter formula");
        var plan=ParametricProjection.BuildStable(m,new RigidPlacement(),false,true);
        Check(plan.Curves.Any(c=>(c.SourceKey??"").Contains("corner:1:chamfer"))&&plan.Curves.Any(c=>(c.SourceKey??"").Contains("outer:2")),"projection exposes physical cut and original edge roles");
        var editedEdge=plan.Curves.First(c=>(c.SourceKey??"").Contains("outer:2"));
        var manual=ViewLineOverrides.Create(editedEdge,ViewLineMode.Suppressed,true,Guid.NewGuid());
        var keys=plan.Curves.Select(c=>c.SourceKey).Distinct().OrderBy(k=>k).ToArray();m.Parameters[0].Value=20;ParametricEngine.Solve(m);
        var updated=ParametricProjection.BuildStable(m,new RigidPlacement(),false,true);
        Check(keys.SequenceEqual(updated.Curves.Select(c=>c.SourceKey).Distinct().OrderBy(k=>k)),"size change preserves projected source identities");
        var filtered=ViewLineOverrides.Apply(updated.Curves,new[]{manual},true,out var unmatched);
        Check(unmatched==0&&!filtered.Any(c=>c.SourceKey==editedEdge.SourceKey),"manual suppression on unrelated original edge survives corner resize");
        var section=ParametricProjection.BuildStable(m,new RigidPlacement{Origin=new Vector3(0,0,5)},true,true);
        Check(section.Sections.Count>0&&section.Curves.Any(c=>(c.SourceKey??"").Contains("corner:1:chamfer")),"section uses processed contour");
        Check(Near(AssemblyReporting.BuildMarkSpec(m).TotalMassKg,m.Parts[0].UnitMassKg())&&Near(AssemblyReporting.BuildMarkVrs(m).TotalMassKg,m.Parts[0].UnitMassKg()),"spec and steel list use same processed mass");
        var family=new NodeFamilyTemplate{Name="Фасонка",Mark=m};
        var a=NodeFamilyLibrary.Instantiate(KotNode.Core.Json.Read<NodeFamilyTemplate>(KotNode.Core.Json.Write(family)),"A",null,new Dictionary<string,double>{{"c",25}});
        var b=NodeFamilyLibrary.Instantiate(family,"B",null,new Dictionary<string,double>{{"c",30}});
        NodePlacement.PlaceFamily(a,new Vector3(10000,20000,0));ParametricEngine.Solve(a.Mark);
        Check(Near(a.Mark.Parts[0].PolygonPlate.Corners[0].Size,25)&&Near(b.Mark.Parts[0].PolygonPlate.Corners[0].Size,30),"serialized placed family instances retain independent corner parameters");
        var nodes=new DrawingNodes();nodes.Put(a.Mark);nodes.Put(b.Mark);KotNode.Core.Json.Read<DrawingNodes>(KotNode.Core.Json.Write(nodes)).Validate();Check(true,"processed families coexist in DWG registry");
        m.Parameters[0].Value=100;string before=KotNode.Core.Json.Write(m);Reject(()=>ParametricEngine.Solve(m),"oversized parameter rejected");Check(before==KotNode.Core.Json.Write(m),"failed corner solve leaves previous geometry and mass intact");
        m.Parameters[0].Value=20;m.Bindings.Add(KotNode.Core.Json.Copy(m.Bindings[0]));Reject(()=>ParametricEngine.Solve(m),"competing size formulas rejected");
        m.Bindings.RemoveAt(1);m.Parts[0].PolygonPlate.Corners.Clear();Reject(()=>ParametricEngine.Solve(m),"binding to removed corner rejected");
        Console.WriteLine(checks+" plate-corner checks passed");
    }
}
