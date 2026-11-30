using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using KotNode.Core;

static class BeamSupportLinkTests
{
    static int checks;
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);checks++;Console.WriteLine("PASS beam support: "+message);}
    static double Dot(Vector3 a,Vector3 b)=>a.X*b.X+a.Y*b.Y+a.Z*b.Z;
    static Vector3 Cross(Vector3 a,Vector3 b)=>new Vector3(a.Y*b.Z-a.Z*b.Y,a.Z*b.X-a.X*b.Z,a.X*b.Y-a.Y*b.X);
    static bool Near(double a,double b)=>Math.Abs(a-b)<1e-7;
    static void Reject(Action action,string message){bool rejected=false;try{action();}catch(InvalidDataException){rejected=true;}Check(rejected,message);}
    static PartDefinition Support()=>new PartDefinition{Name="Опорный двутавр",Kind=PartKind.IBeam,
        IBeam=new IBeamShape{Height=400,Width=200,WebThickness=10,FlangeThickness=20,Length=1500,RootRadius=12}};
    static AssemblyMark Example(PlateFace face,bool sourceBeam=false)
    {
        var m=new AssemblyMark();
        var part=sourceBeam?new PartDefinition{Name="Распорка",Position="1",IncludeInSpec=true,Kind=PartKind.IBeam,IBeam=BeamCatalog.Create("30Б2",1200)}:
            new PartDefinition{Name="Распорка",Position="1",IncludeInSpec=true,Kind=PartKind.Pipe,Pipe=new PipeShape{OuterDiameter=100,Thickness=5,Length=1200}};
        var source=m.AddPart(part,new RigidPlacement());
        bool web=face==PlateFace.BeamWebPositive||face==PlateFace.BeamWebNegative;
        var target=m.AddPart(Support(),new RigidPlacement{Origin=new Vector3(0,0,700),AxisX=web?new Vector3(0,0,1):new Vector3(1,0,0),AxisY=web?new Vector3(0,1,0):new Vector3(0,0,1)});
        m.EndPlaneLinks.Add(new EndPlaneLink{MemberInstanceId=source.Id,PlateInstanceId=target.Id,Face=face});
        ParametricEngine.Solve(m);return m;
    }
    public static void Run()
    {
        var faces=new[]{PlateFace.BeamUpperOuter,PlateFace.BeamLowerOuter,PlateFace.BeamUpperInner,PlateFace.BeamLowerInner,PlateFace.BeamWebPositive,PlateFace.BeamWebNegative};
        double[] offsets={200,-200,180,-180,5,-5};
        var normals=new[]{new Vector3(0,1,0),new Vector3(0,-1,0),new Vector3(0,-1,0),new Vector3(0,1,0),new Vector3(1,0,0),new Vector3(-1,0,0)};
        Check(EndPlaneLinks.SupportedFaces(Support()).SequenceEqual(faces),"beam offers only six actual flange/web planes");
        for(int f=0;f<faces.Length;f++)
        {
            var face=faces[f];var plane=EndPlaneLinks.FacePlane(Support(),face);plane.Validate();
            Check(Near(Dot(Cross(plane.AxisX,plane.AxisY),normals[f]),1),face+" outward normal");
            Check(Near(f<4?plane.Origin.Y:plane.Origin.X,offsets[f]),face+" uses physical surface coordinate");
            foreach(bool beam in new[]{false,true})
            {
                var m=Example(face,beam);double mass=m.Parts[0].UnitMassKg();
                Check(m.Schema==8&&Near(MemberEndCuts.Intercept(m.Parts[0],false),700+offsets[f]),face+" cuts "+m.Parts[0].Kind+" at support surface");
                m.Parameters.Add(new MarkParameter{Name="gap",Value=10});m.EndPlaneLinks[0].OffsetFormula="gap";ParametricEngine.Solve(m);
                double sign=f<4?normals[f].Y:normals[f].X;
                Check(Near(MemberEndCuts.Intercept(m.Parts[0],false),700+offsets[f]+10*sign),face+" signed normal offset");
                Check(Near(m.Parts[0].UnitMassKg(),mass),face+" preserves source stock mass");
            }
        }
        var mark=Example(PlateFace.BeamUpperInner);mark.Parts[1].IBeam=BeamCatalog.Create("40Ш2",1500);
        ParametricEngine.Solve(mark);var b=mark.Parts[1].IBeam;
        Check(Near(MemberEndCuts.Intercept(mark.Parts[0],false),700+b.Height/2-b.FlangeThickness),"profile replacement follows height and flange thickness");
        mark=Example(PlateFace.BeamWebNegative);mark.Parts[1].IBeam.WebThickness=18;ParametricEngine.Solve(mark);
        Check(Near(MemberEndCuts.Intercept(mark.Parts[0],false),691),"web plane follows web thickness");
        // Arbitrary placement: compare solved source end points with the world plane.
        mark=Example(PlateFace.BeamUpperOuter);
        mark.Instances[1].Placement=new RigidPlacement{Origin=new Vector3(0,0,650),AxisX=new Vector3(Math.Cos(.3),0,-Math.Sin(.3)),AxisY=new Vector3(Math.Sin(.3),0,Math.Cos(.3))};
        ParametricEngine.Solve(mark);
        var p=EndPlaneLinks.FacePlane(mark.Parts[1],PlateFace.BeamUpperOuter).InParent(mark.Instances[1].Placement);
        var n=Cross(p.AxisX,p.AxisY);
        foreach(var xy in new[]{new Point2(0,0),new Point2(25,10),new Point2(-25,-10)})
        {
            var point=new Vector3(xy.X,xy.Y,MemberEndCuts.Z(mark.Parts[0],false,xy.X,xy.Y));
            Check(Near(Dot(n,new Vector3(point.X-p.Origin.X,point.Y-p.Origin.Y,point.Z-p.Origin.Z)),0),"rotated support plane matches solved end point");
        }
        var family=new NodeFamilyTemplate{Name="Примыкание к двутавру",Mark=mark};
        var first=NodeFamilyLibrary.Instantiate(Json.Read<NodeFamilyTemplate>(Json.Write(family)),"A",null,null);
        var second=NodeFamilyLibrary.Instantiate(family,"B",null,null);
        NodePlacement.PlaceFamily(first,new Vector3(20000,10000,0));ParametricEngine.Solve(first.Mark);
        double before=MemberEndCuts.Intercept(first.Mark.Parts[0],false);
        second.Mark.Parts[1].IBeam.Height=450;ParametricEngine.Solve(second.Mark);
        Check(Near(before,MemberEndCuts.Intercept(first.Mark.Parts[0],false))&&!Near(before,MemberEndCuts.Intercept(second.Mark.Parts[0],false)),"serialized placed families retain independent beam links");
        var nodes=new DrawingNodes();nodes.Put(first.Mark);nodes.Put(second.Mark);Json.Read<DrawingNodes>(Json.Write(nodes)).Validate();Check(true,"two beam-linked families coexist in drawing registry");
        mark=Example(PlateFace.BeamWebPositive);mark.Schema=7;Reject(mark.Validate,"0.3.3 schema cannot silently read beam links");
        mark=Example(PlateFace.BeamUpperOuter);mark.EndPlaneLinks[0].Face=PlateFace.Top;Reject(()=>ParametricEngine.Solve(mark),"plate face alias rejected on beam");
        mark=Example(PlateFace.BeamUpperOuter);mark.Instances[1].Placement=new RigidPlacement();var snapshot=Json.Write(mark);
        Reject(()=>ParametricEngine.Solve(mark),"support plane parallel to source axis rejected");Check(snapshot==Json.Write(mark),"invalid support orientation leaves model unchanged");
        mark=Example(PlateFace.BeamUpperInner);mark.Parts[1].IBeam.FlangeThickness=250;Reject(()=>ParametricEngine.Solve(mark),"invalid target profile rejected before constructing plane");
        mark=Example(PlateFace.BeamUpperOuter);mark.Parts[1].IBeam=null;Reject(()=>ParametricEngine.Solve(mark),"missing target shape yields model error rather than null exception");
        mark=Example(PlateFace.BeamUpperOuter);mark.EndPlaneLinks.Clear();ParametricEngine.Solve(mark);Check(mark.Schema==8,"removing beam links never downgrades schema");
        var plate=new PartDefinition{Name="Лист",Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=200,Width=200,Thickness=20}};
        Reject(()=>EndPlaneLinks.FacePlane(plate,PlateFace.BeamUpperOuter),"beam surface enum rejected on plate");
        Console.WriteLine(checks+" beam-support checks passed");
    }
}
