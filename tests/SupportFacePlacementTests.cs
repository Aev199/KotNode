using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using KotNode.Core;

static class SupportFacePlacementTests
{
    static int checks;
    static void Check(bool ok,string msg){if(!ok)throw new Exception(msg);checks++;Console.WriteLine("PASS surface placement: "+msg);}
    static bool Near(double a,double b)=>Math.Abs(a-b)<1e-7;
    static void Reject(Action action,string msg){bool rejected=false;try{action();}catch(InvalidDataException){rejected=true;}Check(rejected,msg);}
    static PartDefinition Plate(string name,double t=10)=>new PartDefinition{Name=name,Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=200,Width=150,Thickness=t}};
    static AssemblyMark Example()
    {
        var m=new AssemblyMark();var support=m.AddPart(Plate("Опора",20),new RigidPlacement());
        var target=m.AddPart(Plate("Ребро"),new RigidPlacement());
        m.PlacementRules.Add(new PlacementRule{Kind=PlacementRuleKind.OnSupportFace,TargetInstanceId=target.Id,ReferenceInstanceId=support.Id,SupportFace=PlateFace.Top,ExprX="40",ExprY="30",ExprZ="5"});
        ParametricEngine.Solve(m);return m;
    }
    public static void Run()
    {
        var m=Example();var placed=m.Instances[1].Placement;
        Check(m.Schema==9&&Near(placed.Origin.X,40)&&Near(placed.Origin.Y,30)&&Near(placed.Origin.Z,25),"target origin uses tangent X/Y and normal gap");
        m.Parts[0].Plate.Thickness=30;ParametricEngine.Solve(m);
        Check(Near(m.Instances[1].Placement.Origin.Z,35),"placement follows support thickness");
        m.PlacementRules[0].SupportFace=PlateFace.Bottom;ParametricEngine.Solve(m);
        Check(Near(m.Instances[1].Placement.Origin.Z,-5)&&Near(m.Instances[1].Placement.Origin.Y,-30)&&Near(m.Instances[1].Placement.AxisY.Y,-1),"bottom frame reverses tangent Y and outward normal consistently");
        m=Example();m.Parameters.Add(new MarkParameter{Name="a",Value=12});m.PlacementRules[0].ExprX="2*a";m.PlacementRules[0].ExprZ="a";m.PlacementRules[0].ExprRotXDeg="90";
        ParametricEngine.Solve(m);placed=m.Instances[1].Placement;
        Check(Near(placed.Origin.X,24)&&Near(placed.Origin.Z,32)&&Near(placed.AxisY.Z,1),"offsets and rib orientation follow formulas");
        m.Instances[0].Placement=new RigidPlacement{Origin=new Vector3(100,200,300),AxisX=new Vector3(0,1,0),AxisY=new Vector3(0,0,1)};
        ParametricEngine.Solve(m);placed=m.Instances[1].Placement;
        Check(Near(placed.Origin.X,132)&&Near(placed.Origin.Y,224)&&Near(placed.Origin.Z,330),"support frame rotates offsets and normal into world coordinates");
        // Deliberately store rules in reverse dependency order.
        m=Example();var root=m.Instances[0];var cap=m.Instances[1];m.PlacementRules[0].ExprZ="800";
        m.PlacementRules.Add(new PlacementRule{Kind=PlacementRuleKind.OffsetFromPart,TargetInstanceId=root.Id,ExprZ="100"});
        var pipe=m.AddPart(new PartDefinition{Name="Подкос",Kind=PartKind.Pipe,Pipe=new PipeShape{OuterDiameter=100,Thickness=5,Length=1200}},new RigidPlacement());
        m.EndPlaneLinks.Add(new EndPlaneLink{MemberInstanceId=pipe.Id,PlateInstanceId=cap.Id,Face=PlateFace.Bottom});
        ParametricEngine.Solve(m);
        Check(Near(m.Instances[1].Placement.Origin.Z,920)&&Near(MemberEndCuts.Intercept(m.Parts[2],false),920),"parent placements resolve before surface placement and dependent end cuts");
        var rib=m.AddPart(Plate("Второе ребро"),new RigidPlacement());
        m.PlacementRules.Insert(0,new PlacementRule{Kind=PlacementRuleKind.OnSupportFace,TargetInstanceId=rib.Id,ReferenceInstanceId=cap.Id,SupportFace=PlateFace.Top});
        ParametricEngine.Solve(m);Check(Near(m.Instances[3].Placement.Origin.Z,930),"surface placement chain is sorted by dependencies");
        var saved=Json.Write(m);m.PlacementRules.Add(new PlacementRule{Kind=PlacementRuleKind.OnSupportFace,TargetInstanceId=root.Id,ReferenceInstanceId=rib.Id,SupportFace=PlateFace.Top});
        // Remove the original root positioning rule to test a cycle rather than duplicate ownership.
        m.PlacementRules.RemoveAll(r=>r.Kind==PlacementRuleKind.OffsetFromPart);var before=Json.Write(m);
        Reject(()=>ParametricEngine.Solve(m),"cyclic surface placement rejected");Check(before==Json.Write(m),"cycle rejection leaves geometry and metadata intact");
        m=Json.Read<AssemblyMark>(saved);m.PlacementRules.Add(Json.Copy(m.PlacementRules[0]));m.PlacementRules.Last().Id=Guid.NewGuid();
        Reject(()=>ParametricEngine.Solve(m),"two rules cannot position same target");
        m=Example();m.PlacementRules[0].ReferenceInstanceId=Guid.Empty;Reject(()=>ParametricEngine.Solve(m),"world frame is not a support surface");
        m=Example();m.PlacementRules[0].ReferenceInstanceId=m.Instances[1].Id;Reject(()=>ParametricEngine.Solve(m),"self support rejected");
        m=Example();m.PlacementRules[0].SupportFace=PlateFace.BeamUpperOuter;Reject(()=>ParametricEngine.Solve(m),"wrong surface type rejected");
        m=Example();m.PlacementRules[0].ExprZ="unknown";before=Json.Write(m);Reject(()=>ParametricEngine.Solve(m),"unknown offset parameter rejected");Check(before==Json.Write(m),"failed offset evaluation is atomic");
        m=Example();m.Schema=8;Reject(m.Validate,"old schema cannot silently drop surface rule");
        m=Example();m.Parameters.Add(new MarkParameter{Name="t",Value=20});m.Bindings.Add(new PartBinding{PartId=m.Parts[0].Id,Property="Plate.Thickness",Formula="t"});
        var family=new NodeFamilyTemplate{Name="Ребро на опоре",Mark=m};
        var first=NodeFamilyLibrary.Instantiate(Json.Read<NodeFamilyTemplate>(Json.Write(family)),"A",null,new Dictionary<string,double>{{"t",30}});
        var second=NodeFamilyLibrary.Instantiate(family,"B",null,new Dictionary<string,double>{{"t",50}});
        NodePlacement.PlaceFamily(first,new Vector3(10000,20000,0));ParametricEngine.Solve(first.Mark);
        Check(Near(first.Mark.Instances[1].Placement.Origin.Z,35)&&Near(first.Mark.Instances[1].Placement.Origin.X,10040)&&Near(second.Mark.Instances[1].Placement.Origin.Z,55),"serialized families keep independent parameters and layout origins");
        var nodes=new DrawingNodes();nodes.Put(first.Mark);nodes.Put(second.Mark);Json.Read<DrawingNodes>(Json.Write(nodes)).Validate();Check(true,"surface-bound families coexist in drawing registry");
        m=Example();var last=Json.Copy(m.Instances[1].Placement);m.RemoveMissingInstances(new[]{m.Instances[1].Id});m.Validate();ParametricEngine.Solve(m);
        Check(m.PlacementRules.Count==0&&Near(m.Instances[0].Placement.Origin.Z,last.Origin.Z),"erased support freezes target placement and removes dangling rule");
        m=Example();m.RemoveInstance(m.Instances[1].Id);m.Validate();Check(m.PlacementRules.Count==0,"explicit target deletion removes surface rule");
        foreach(var face in EndPlaneLinks.SupportedFaces(new PartDefinition{Kind=PartKind.IBeam}))
        {
            m=Example();m.Parts[0].Kind=PartKind.IBeam;m.Parts[0].Plate=null;m.Parts[0].IBeam=BeamCatalog.Create("30Б2",1000);m.PlacementRules[0].SupportFace=face;
            ParametricEngine.Solve(m);m.Instances[1].Placement.Validate();Check(m.Schema==9,face+" supports plate placement with valid orientation");
        }
        m=Example();var seed=m.Instances[1];
        m.PlacementRules.Insert(0,new PlacementRule{Kind=PlacementRuleKind.LinearArray,TargetInstanceId=seed.Id,ExprX="100",ExprCount="3"});
        ParametricEngine.Solve(m);var array=m.PlacementRules.Single(r=>r.Kind==PlacementRuleKind.LinearArray);var generated=array.GeneratedInstanceIds.ToArray();
        Check(generated.Length==2&&m.Instances.Where(i=>i.PartId==seed.PartId).All(i=>Near(i.Placement.Origin.Z,25)),"array waits for surface-bound source placement");
        m.Parts[0].Plate.Thickness=40;ParametricEngine.Solve(m);array=m.PlacementRules.Single(r=>r.Kind==PlacementRuleKind.LinearArray);
        Check(generated.SequenceEqual(array.GeneratedInstanceIds)&&m.Instances.Where(i=>i.PartId==seed.PartId).All(i=>Near(i.Placement.Origin.Z,45)),"array follows surface resize while preserving instance IDs");
        Console.WriteLine(checks+" support-face placement checks passed");
    }
}
