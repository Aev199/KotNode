using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using KotNode.Core;

static class PlateBlankTests
{
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS plate blank: "+message);}
    static bool Near(double a,double b)=>Math.Abs(a-b)<1e-8;
    static void Reject(Action action,string message){bool fail=false;try{action();}catch(InvalidDataException){fail=true;}Check(fail,message);}
    public static void Run()
    {
        var part=new PartDefinition{Name="Ребро",Position="7",IncludeInSpec=true,Kind=PartKind.PolygonPlate,
            PolygonPlate=new PolygonPlateShape{Thickness=12,Outer=new List<Point2>{new Point2(0,0),new Point2(530,0),new Point2(530,300),new Point2(0,100)},
                RoundHoles=new List<RoundHole>{new RoundHole{Center=new Point2(100,40),Radius=5}}}};
        double net=(106000-Math.PI*25)*12*7850/1e9;
        Check(Near(part.UnitMassKg(),net),"legacy default retains contour and hole deduction");
        var mark=new AssemblyMark();mark.AddPart(part,new RigidPlacement());
        string geometry=Json.Write(ParametricProjection.BuildStable(mark,new RigidPlacement(),false,true));
        var replacement=Json.Copy(part);replacement.PolygonPlate.MassBasis=PlateMassBasis.BoundingRectangle;
        mark.ReplaceDefinition(part.Id,replacement);part=mark.Parts.Single();
        Check(mark.Schema==6,"definition edit promotes schema and preserves old-reader rejection");
        Check(Near(part.UnitMassKg(),14.9778),"RD 12x300x530 stock weighs 14.98 kg before rounding");
        Check(geometry==Json.Write(ParametricProjection.BuildStable(mark,new RigidPlacement(),false,true)),"accounting change leaves projected geometry and source keys unchanged");
        Check(AssemblyReporting.Designation(part)=="Лист 12×300×530 (заготовка)","designation matches stock dimensions");
        var grown=Json.Copy(part);grown.PolygonPlate.Outer[2].Y=350;
        Check(Near(grown.UnitMassKg(),17.4741),"automatic stock follows contour growth");
        mark.CopyInstance(mark.Instances.Single().Id);
        Check(Near(AssemblyReporting.BuildMarkSpec(mark).TotalMassKg,29.9556)&&Near(AssemblyReporting.BuildMarkVrs(mark).TotalMassKg,29.9556),"spec and steel list count stock once per instance");
        var old=Json.Copy(mark);old.Schema=4;Reject(old.Validate,"older schema cannot silently carry stock accounting");
        var sentinel=Json.Copy(mark);sentinel.Schema=5;Reject(sentinel.Validate,"multi-node sentinel remains unreadable as a mark");
        part.PolygonPlate.MassBasis=PlateMassBasis.ExplicitRectangle;
        part.PolygonPlate.BlankLength=550;part.PolygonPlate.BlankWidth=320;
        Check(Near(part.UnitMassKg(),16.5792),"explicit blank includes specified allowances");
        mark.Parameters.Add(new MarkParameter{Name="B",Value=560});
        mark.Bindings.Add(new PartBinding{PartId=part.Id,Property="PolygonPlate.BlankLength",Formula="B"});
        ParametricEngine.Solve(mark);
        Check(Near(mark.Parts.Single().UnitMassKg(),16.88064),"stock dimensions follow parameter formulas");
        var family=new NodeFamilyTemplate{Name="Ребро РД",Mark=mark};
        var dir=Path.Combine(Path.GetTempPath(),"knot-blank-"+Guid.NewGuid());Directory.CreateDirectory(dir);
        try
        {
            var path=Path.Combine(dir,"blank.knfamily.json");NodeFamilyLibrary.Save(path,family);
            var loaded=NodeFamilyLibrary.Load(path);
            var first=NodeFamilyLibrary.Instantiate(loaded,"У-1",null,new Dictionary<string,double>{{"B",600}});
            var second=NodeFamilyLibrary.Instantiate(loaded,"У-2",null,new Dictionary<string,double>{{"B",580}});
            NodePlacement.PlaceFamily(first,new Vector3(10000,20000,0));
            var nodes=new DrawingNodes();nodes.Put(first.Mark);nodes.Put(second.Mark);
            var restored=Json.Read<DrawingNodes>(Json.Write(nodes));restored.Validate();
            Check(Near(restored.Nodes[0].Parts.Single().UnitMassKg(),18.0864)&&Near(restored.Nodes[1].Parts.Single().UnitMassKg(),17.48352),"family save/load and independent placed nodes retain their own stock parameters");
        }
        finally{Directory.Delete(dir,true);}
        mark.Parameters.Single().Value=500;var before=Json.Write(mark);
        Reject(()=>ParametricEngine.Solve(mark),"parameter shrink below contour rejected");
        Check(before==Json.Write(mark),"failed solve leaves model and previous mass intact");
        var badWidth=Json.Copy(part);badWidth.PolygonPlate.BlankWidth=299;Reject(badWidth.Validate,"blank narrower than contour rejected");
        var untouched=new AssemblyMark();untouched.AddPart(Json.Copy(replacement),new RigidPlacement());
        var baseline=Json.Write(untouched);Reject(()=>untouched.ReplaceDefinition(badWidth.Id,badWidth),"invalid definition replacement rejected");
        Check(baseline==Json.Write(untouched),"failed replacement preserves original definition and schema");
        var bad=Json.Copy(part);bad.PolygonPlate.BlankLength=double.NaN;Reject(bad.Validate,"NaN stock dimension rejected");
        bad=Json.Copy(part);bad.PolygonPlate.MassBasis=(PlateMassBasis)99;Reject(bad.Validate,"unknown accounting mode rejected");
        var add=new AssemblyMark();add.AddPart(part,new RigidPlacement());Check(add.Schema==6,"new stock-accounted part promotes schema on insertion");
    }
}
