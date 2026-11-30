using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using KotNode.Core;

static class EndPlaneLinkTests
{
    static int checks;
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);checks++;Console.WriteLine("PASS end link: "+message);}
    static bool Near(double a,double b)=>Math.Abs(a-b)<1e-7;
    static void Reject(Action action,string message){bool fail=false;try{action();}catch(InvalidDataException){fail=true;}Check(fail,message);}
    static AssemblyMark Example(bool beam=false)
    {
        var mark=new AssemblyMark();
        var member=beam?new PartDefinition{Name="Балка",Position="1",IncludeInSpec=true,Kind=PartKind.IBeam,IBeam=BeamCatalog.Create("30Б2",1000)}:
            new PartDefinition{Name="Труба",Position="1",IncludeInSpec=true,Kind=PartKind.Pipe,Pipe=new PipeShape{OuterDiameter=100,Thickness=5,Length=1000}};
        var source=mark.AddPart(member,new RigidPlacement());
        var plate=mark.AddPart(new PartDefinition{Name="Опора",Position="2",IncludeInSpec=true,Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=500,Width=400,Thickness=20}},new RigidPlacement{Origin=new Vector3(-200,-200,900)});
        mark.EndPlaneLinks.Add(new EndPlaneLink{MemberInstanceId=source.Id,PlateInstanceId=plate.Id,Face=PlateFace.Bottom});
        ParametricEngine.Solve(mark);return mark;
    }
    public static void Run()
    {
        foreach(bool beam in new[]{false,true})
        {
            var mark=Example(beam);var source=mark.Instances[0];var part=mark.Parts[0];var plate=mark.Instances[1];
            double mass=part.UnitMassKg();
            Check(mark.Schema==7&&Near(MemberEndCuts.Intercept(part,false),900),part.Kind+" end follows bottom plane");
            mark.EndPlaneLinks[0].Face=PlateFace.Top;mark.Parts[1].Plate.Thickness=30;ParametricEngine.Solve(mark);part=mark.Parts[0];
            Check(Near(MemberEndCuts.Intercept(part,false),930),part.Kind+" top follows plate thickness");
            mark.EndPlaneLinks[0].Face=PlateFace.Bottom;
            mark.Instances[1].Placement=new RigidPlacement{Origin=new Vector3(0,0,900),AxisX=new Vector3(Math.Cos(Math.PI/6),0,-Math.Sin(Math.PI/6))};
            ParametricEngine.Solve(mark);part=mark.Parts[0];
            Check(Near(MemberEndCuts.Z(part,false,20,0),900-20*Math.Tan(Math.PI/6)),part.Kind+" rotated support creates oblique cut");
            Check(Near(part.UnitMassKg(),mass),part.Kind+" stock mass unaffected by linked cut");
            mark.Parameters.Add(new MarkParameter{Name="Gap",Value=10});mark.EndPlaneLinks[0].OffsetFormula="Gap";
            ParametricEngine.Solve(mark);part=mark.Parts[0];
            Check(Near(MemberEndCuts.Intercept(part,false),900-10/Math.Cos(Math.PI/6)),part.Kind+" normal offset formula follows plane orientation");
            mark.Instances[1].Placement.Origin.Z=2000;var before=Json.Write(mark);
            Reject(()=>ParametricEngine.Solve(mark),part.Kind+" plane outside stock rejected");
            Check(before==Json.Write(mark),part.Kind+" failed solve is atomic");
        }
        var m=Example();var memberId=m.Instances[0].Id;
        var snapshot=Json.Write(m);Reject(()=>m.CopyInstance(memberId),"shared-definition copy of linked member rejected");Check(snapshot==Json.Write(m),"copy rejection is atomic");
        var duplicate=Json.Copy(m.EndPlaneLinks[0]);duplicate.Id=Guid.NewGuid();m.EndPlaneLinks.Add(duplicate);
        Reject(()=>ParametricEngine.Solve(m),"multiple planes on same end rejected");m.EndPlaneLinks.RemoveAt(1);
        m.Bindings.Add(new PartBinding{PartId=m.Parts[0].Id,Property="EndCuts.End.OffsetMm",Formula="10"});
        Reject(()=>ParametricEngine.Solve(m),"manual cut formula conflicts with linked plane");m.Bindings.Clear();
        m.EndPlaneLinks[0].PlateInstanceId=Guid.NewGuid();Reject(()=>ParametricEngine.Solve(m),"orphan reference rejected");
        m=Example();m.EndPlaneLinks[0].Face=(PlateFace)99;Reject(()=>ParametricEngine.Solve(m),"unknown face rejected");
        m=Example();m.EndPlaneLinks[0].MemberInstanceId=m.Instances[1].Id;Reject(()=>ParametricEngine.Solve(m),"self reference rejected");
        // Placement rules must finish before deriving cuts; old cuts must not block shrink.
        m=Example();m.Parameters.Add(new MarkParameter{Name="L",Value=800});
        m.Bindings.Add(new PartBinding{PartId=m.Parts[0].Id,Property="Pipe.Length",Formula="L"});
        m.PlacementRules.Add(new PlacementRule{TargetInstanceId=m.Instances[1].Id,ExprZ="L-100"});
        ParametricEngine.Solve(m);Check(Near(MemberEndCuts.Intercept(m.Parts[0],false),700),"placements resolve before cuts and stale cuts do not block resize");
        var family=new NodeFamilyTemplate{Name="Связанный подкос",Mark=m};
        var a=NodeFamilyLibrary.Instantiate(Json.Read<NodeFamilyTemplate>(Json.Write(family)),"A",null,new Dictionary<string,double>{{"L",900}});
        var b=NodeFamilyLibrary.Instantiate(family,"B",null,new Dictionary<string,double>{{"L",950}});
        NodePlacement.PlaceFamily(a,new Vector3(10000,20000,0));ParametricEngine.Solve(a.Mark);
        Check(Near(MemberEndCuts.Intercept(a.Mark.Parts[0],false),800)&&Near(MemberEndCuts.Intercept(b.Mark.Parts[0],false),850),"family serialization and placement retain independent links");
        var nodes=new DrawingNodes();nodes.Put(a.Mark);nodes.Put(b.Mark);Json.Read<DrawingNodes>(Json.Write(nodes)).Validate();Check(true,"linked families coexist in DWG registry");
        m=Example();double cut=MemberEndCuts.Intercept(m.Parts[0],false);m.RemoveMissingInstances(new[]{m.Instances[0].Id});m.Validate();
        Check(m.EndPlaneLinks.Count==0&&Near(MemberEndCuts.Intercept(m.Parts[0],false),cut),"erased support unlinks and freezes last cut without orphan deadlock");
        var rectangular=new PartDefinition{Name="Лист",Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=500,Width=400,Thickness=20}};
        Check(Near(EndPlaneLinks.FacePlane(rectangular,PlateFace.XMax).Origin.X,500)&&Near(EndPlaneLinks.FacePlane(rectangular,PlateFace.YMax).Origin.Y,400),"side planes follow plate dimensions");
        foreach(PlateFace face in EndPlaneLinks.SupportedFaces(rectangular))EndPlaneLinks.FacePlane(rectangular,face).Validate();Check(true,"all six face frames are orthonormal");
        m=Example();m.EndPlaneLinks[0].Face=PlateFace.XMax;
        m.Instances[1].Placement=new RigidPlacement{Origin=new Vector3(0,0,400),AxisX=new Vector3(0,0,1),AxisY=new Vector3(0,1,0)};
        m.Parts[1].Plate.Length=550;ParametricEngine.Solve(m);
        Check(Near(MemberEndCuts.Intercept(m.Parts[0],false),950),"side-face cut follows plate length and orientation");
        m=Example();var left=m.AddPart(new PartDefinition{Name="Начальная опора",Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=500,Width=400,Thickness=20}},new RigidPlacement{Origin=new Vector3(0,0,100)});
        m.EndPlaneLinks.Add(new EndPlaneLink{MemberInstanceId=m.Instances[0].Id,PlateInstanceId=left.Id,Start=true,Face=PlateFace.Bottom});
        ParametricEngine.Solve(m);m.Instances[1].Placement.Origin.Z=250;m.Instances[2].Placement.Origin.Z=200;
        ParametricEngine.Solve(m);
        Check(Near(MemberEndCuts.Intercept(m.Parts[0],true),200)&&Near(MemberEndCuts.Intercept(m.Parts[0],false),250),"both ends validate final combination rather than stale opposite cut");
        var blank=new PartDefinition{Name="Заготовка",Kind=PartKind.PolygonPlate,PolygonPlate=new PolygonPlateShape{Thickness=10,MassBasis=PlateMassBasis.BoundingRectangle,Outer=new List<Point2>{new Point2(0,0),new Point2(100,0),new Point2(0,100)}}};
        m.AddPart(blank,new RigidPlacement());ParametricEngine.Solve(m);Check(m.Schema==7,"plate blank accounting never downgrades linked mark schema");
        m=Example();var poly=m.Parts[1];poly.Kind=PartKind.PolygonPlate;poly.Plate=null;
        poly.PolygonPlate=new PolygonPlateShape{Thickness=25,Outer=new List<Point2>{new Point2(0,0),new Point2(500,0),new Point2(0,500)}};
        m.EndPlaneLinks[0].Face=PlateFace.Top;ParametricEngine.Solve(m);
        Check(Near(MemberEndCuts.Intercept(m.Parts[0],false),925),"polygon plate thickness plane supported");
        m.EndPlaneLinks[0].Face=PlateFace.XMax;Reject(()=>ParametricEngine.Solve(m),"polygon bounding box is not misrepresented as a physical side face");
        var old=Example();old.Schema=6;Reject(old.Validate,"older schema cannot silently drop plane links");
        Console.WriteLine(checks+" end-plane link checks passed");
    }
}
