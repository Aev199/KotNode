using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KotNode.Core;

static class PolygonFormulaTests
{
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS polygon formulas: "+message);}
    static void RejectUnchanged(AssemblyMark mark,string message)
    {
        string before=Json.Write(mark);bool rejected=false;
        try{ParametricEngine.Solve(mark);}catch(InvalidDataException){rejected=true;}
        Check(rejected&&before==Json.Write(mark),message);
    }
    public static void Run()
    {
        var mark=new AssemblyMark{Code="ПК-ФП",Name="Опора подкоса"};
        var rib=new PartDefinition{Name="Ребро",Position="20",Kind=PartKind.PolygonPlate,IncludeInSpec=true,
            PolygonPlate=new PolygonPlateShape{Thickness=20,Outer=new List<Point2>{new Point2(0,0),new Point2(1300,0),new Point2(1300,690),new Point2(550,952)},
                RoundHoles=new List<RoundHole>{new RoundHole{Center=new Point2(1000,100),Radius=10}}}};
        mark.AddPart(rib,new RigidPlacement());
        mark.Parameters=new List<MarkParameter>{new MarkParameter{Name="Alpha",Value=30},new MarkParameter{Name="H",Value=1100},new MarkParameter{Name="L",Value=1300}};
        var binding=new PolygonBinding{PartId=rib.Id,Outer=new List<VertexExpr>{
            new VertexExpr{ExprX="0",ExprY="0"},new VertexExpr{ExprX="L",ExprY="0"},
            new VertexExpr{ExprX="L",ExprY="690"},new VertexExpr{ExprX="H*sin(Alpha)",ExprY="H*cos(Alpha)"}}};
        mark.PolygonBindings.Add(binding);ParametricEngine.Solve(mark);
        var a=mark.Parts.Single().PolygonPlate.Outer[3];
        Check(Math.Abs(a.X-550)<1e-8&&Math.Abs(a.Y-1100*Math.Cos(Math.PI/6))<1e-8,"rib contact edge follows 30 degree brace angle");
        double mass30=mark.Parts.Single().UnitMassKg();
        mark.Parameters.Single(p=>p.Name=="Alpha").Value=45;ParametricEngine.Solve(mark);
        var b=mark.Parts.Single().PolygonPlate.Outer[3];
        Check(Math.Abs(b.X-b.Y)<1e-8&&Math.Abs(b.X-1100/Math.Sqrt(2))<1e-8,"changing angle reshapes the rib instead of only rotating it");
        Check(Math.Abs(mark.Parts.Single().UnitMassKg()-mass30)>1&&mark.Parts.Single().PolygonPlate.RoundHoles.Count==1,"mass recalculates and unbound holes remain");
        var dir=Path.Combine(Path.GetTempPath(),"knot-contour-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        try
        {
            var path=Path.Combine(dir,"rib.knfamily.json");
            NodeFamilyLibrary.Save(path,new NodeFamilyTemplate{Name="Опора подкоса",Mark=mark});
            var family=NodeFamilyLibrary.Load(path);
            var first=NodeFamilyLibrary.Instantiate(family,"A","Первый",new Dictionary<string,double>{{"Alpha",30}});
            var second=NodeFamilyLibrary.Instantiate(family,"B","Второй",new Dictionary<string,double>{{"Alpha",45}});
            Check(first.Mark.PolygonBindings.Single().Id==binding.Id&&first.Mark.PolygonBindings.Single().Outer[3].ExprX=="H*sin(Alpha)","family roundtrip retains binding IDs and expressions");
            Check(Math.Abs(first.Mark.Parts.Single().PolygonPlate.Outer[3].X-550)<1e-8&&Math.Abs(second.Mark.Parts.Single().PolygonPlate.Outer[3].X-1100/Math.Sqrt(2))<1e-8,"independent family inserts solve different contour angles");
        }
        finally{Directory.Delete(dir,true);}
        var invalid=Json.Copy(mark);invalid.PolygonBindings.Add(Json.Copy(invalid.PolygonBindings.Single()));
        RejectUnchanged(invalid,"duplicate contour controllers reject without mutating the mark");
        invalid=Json.Copy(mark);invalid.PolygonBindings[0].Outer.RemoveRange(0,2);
        RejectUnchanged(invalid,"incomplete contour rejects instead of silently retaining old shape");
        invalid=Json.Copy(mark);invalid.PolygonBindings[0].Outer[3].ExprX="MissingParameter";
        RejectUnchanged(invalid,"unknown formula parameter leaves the mark unchanged");
        invalid=Json.Copy(mark);invalid.PolygonBindings[0].Outer[3].ExprX="L";invalid.PolygonBindings[0].Outer[3].ExprY="0";
        RejectUnchanged(invalid,"degenerate contour leaves the mark unchanged");
        mark.PolygonBindings.Clear();var geometry=Json.Write(mark.Parts.Single().PolygonPlate.Outer);
        mark.Parameters.Single(p=>p.Name=="Alpha").Value=20;ParametricEngine.Solve(mark);
        Check(geometry==Json.Write(mark.Parts.Single().PolygonPlate.Outer),"removing a contour binding freezes the last applied outline");
    }
}
