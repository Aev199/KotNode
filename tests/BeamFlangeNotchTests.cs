using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using KotNode.Core;

static class BeamFlangeNotchTests
{
    static int checks;
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);checks++;Console.WriteLine("PASS flange notch: "+text);}
    static bool Near(double a,double b,double tolerance=1e-7)=>Math.Abs(a-b)<tolerance;
    static void Reject(Action action,string text){bool bad=false;try{action();}catch(InvalidDataException){bad=true;}Check(bad,text);}
    static PartDefinition Beam(double root=0)=>new PartDefinition{Name="Двутавр",Position="1",IncludeInSpec=true,Kind=PartKind.IBeam,IBeam=new IBeamShape{Height=200,Width=120,WebThickness=8,FlangeThickness=10,RootRadius=root,Length=1000}};
    static BeamFlangeNotch Notch(BeamWing wing=BeamWing.UpperPositive,bool start=true,double offset=100,double length=200,double width=20)=>new BeamFlangeNotch{Wing=wing,FromStart=start,Offset=offset,Length=length,Width=width};
    static AssemblyMark Mark(PartDefinition part){var mark=new AssemblyMark();mark.AddPart(part,new RigidPlacement());return mark;}
    static double Area(ParametricProjection.Result result)=>result.Sections.Sum(s=>s.Loops.Sum(loop=>Math.Abs(loop.Sum(c=>c.X0*c.Y1-c.X1*c.Y0))/2));
    static ParametricProjection.Result Section(AssemblyMark m,double z)=>ParametricProjection.BuildStable(m,new RigidPlacement{Origin=new Vector3(0,0,z)},true,true);
    public static void Run()
    {
        foreach(BeamWing wing in Enum.GetValues(typeof(BeamWing)))foreach(bool start in new[]{true,false})
        {
            var part=Beam();double mass=part.UnitMassKg();var cut=Notch(wing,start);part.FlangeNotches.Add(cut);var mark=Mark(part);
            double z=start?200:800;
            Check(mark.Schema==12&&Near(part.UnitMassKg(),mass),wing+" "+start+" schema and uncut stock mass");
            Check(Near(Area(Section(mark,z)),3640),wing+" "+start+" cross section removes only selected wing strip");
            Check(Near(Area(Section(mark,500)),3840),wing+" "+start+" unaffected cross section remains full profile");
            var zones=BeamFlangeNotches.Zones(part);Check(zones.Count==3&&zones[1].Active.Count==1,wing+" "+start+" local interval represented by three zones");
        }
        var beam=Beam();var notch=Notch(offset:0);beam.FlangeNotches.Add(notch);var m=Mark(beam);
        Check(Near(Area(Section(m,100)),3640)&&Near(Area(Section(m,300)),3840),"notch can start at nominal flat end");
        beam=Beam();notch=Notch(start:false,offset:0);beam.FlangeNotches.Add(notch);m=Mark(beam);
        Check(Near(Area(Section(m,900)),3640),"notch can finish at nominal flat end");
        beam=Beam();notch=Notch();beam.FlangeNotches.Add(notch);m=Mark(beam);
        Check(Near(Area(Section(m,100)),3840)&&Near(Area(Section(m,300)),3640),"section exactly at shoulder uses retained-side limit without duplicate loops");
        var sideFrame=new RigidPlacement{AxisX=new Vector3(0,0,1),AxisY=new Vector3(1,0,0)};
        var view=ParametricProjection.BuildStable(m,sideFrame,false,true);
        string role="notch:"+notch.Id.ToString("N");
        Check(view.Curves.Any(c=>(c.SourceKey??"").Contains(role+":tip:"))&&view.Curves.Any(c=>(c.SourceKey??"").Contains(role+":shoulder")),"view exposes longitudinal notch tips and shoulder semantic edges");
        Check(!view.Curves.Any(c=>Near(c.X0,100)&&Near(c.X1,100)&&Math.Min(c.Y0,c.Y1)<-40&&Math.Max(c.Y0,c.Y1)>40),"zone boundary is not drawn across untouched flange width");
        var overrideEdge=view.Curves.First(c=>(c.SourceKey??"").Contains(role+":tip:"));var edit=ViewLineOverrides.Create(overrideEdge,ViewLineMode.Suppressed,true,Guid.NewGuid());
        m.Parameters.Add(new MarkParameter{Name="Lcut",Value=250});m.Bindings.Add(new PartBinding{PartId=beam.Id,Property=BeamFlangeNotches.BindingPrefix(notch.Id)+"Length",Formula="Lcut"});ParametricEngine.Solve(m);
        var resized=ParametricProjection.BuildStable(m,sideFrame,false,true);var filtered=ViewLineOverrides.Apply(resized.Curves,new[]{edit},true,out var missing);
        Check(missing==0&&!filtered.Any(c=>c.SourceKey==overrideEdge.SourceKey),"manual notch-side edit survives changed length");
        Check(Near(AssemblyReporting.BuildMarkSpec(m).TotalMassKg,beam.UnitMassKg())&&Near(AssemblyReporting.BuildMarkVrs(m).TotalMassKg,beam.UnitMassKg()),"spec and VRS count nominal beam stock without notch deduction");
        var arbitrary=ParametricProjection.BuildStable(m,RigidPlacement.FromThreePoints(new Vector3(0,0,220),new Vector3(1,0,221),new Vector3(0,1,220)),true,true);
        Check(arbitrary.Sections.Count>0&&arbitrary.Sections.All(s=>s.Loops.All(loop=>loop.Count>=3)),"arbitrary oblique section through notch remains closed");
        beam=Beam(8);beam.FlangeNotches.Add(Notch());m=Mark(beam);
        Check(Near(Area(Section(m,200)),beam.IBeam.AreaMm2()-200,3.5),"root fillets survive free-wing notch");
        beam=Beam();beam.FlangeNotches.Add(Notch());beam.FlangeNotches.Add(Notch(BeamWing.LowerNegative,offset:150));m=Mark(beam);
        Check(Near(Area(Section(m,200)),3440),"overlapping longitudinal intervals on different wings combine correctly");
        beam=Beam();beam.FlangeNotches.Add(Notch(offset:.1+.2,length:200));beam.FlangeNotches.Add(Notch(BeamWing.LowerNegative,offset:.3,length:200));m=Mark(beam);
        Check(BeamFlangeNotches.Zones(beam).Count==3&&Section(m,100).Sections.Count==1,"nearly equal floating-point boundaries do not create microscopic zones");
        beam=Beam();beam.EndCuts=new MemberEndTreatment{Start=new PlanarEndCut{AngleXDeg=10},End=new PlanarEndCut{AngleXDeg=-10}};beam.FlangeNotches.Add(Notch(offset:200));m=new AssemblyMark{Schema=3};m.AddPart(beam,new RigidPlacement());
        Check(Near(Area(Section(m,300)),3640)&&Section(m,5).Sections.Count>0,"local notch combines with distant planar end cuts");
        beam.FlangeNotches[0].Offset=0;Reject(beam.Validate,"notch intersecting oblique end cut rejected");
        beam=Beam(8);beam.FlangeNotches.Add(Notch(width:49));Reject(beam.Validate,"notch cannot reach root fillet or web");
        beam=Beam();beam.FlangeNotches.Add(Notch(offset:900,length:200));Reject(beam.Validate,"notch outside stock length rejected");
        beam=Beam();beam.FlangeNotches.Add(Notch());beam.FlangeNotches.Add(Notch(offset:250));Reject(beam.Validate,"overlapping notches on same wing rejected");
        beam=Beam();beam.FlangeNotches.Add(Notch());beam.FlangeNotches.Add(Notch(offset:300));Reject(beam.Validate,"touching same-wing notches rejected");
        beam=Beam();beam.FlangeNotches.Add(Notch(width:double.NaN));Reject(beam.Validate,"nonfinite notch width rejected");
        var pipe=new PartDefinition{Name="Труба",Kind=PartKind.Pipe,Pipe=new PipeShape{OuterDiameter=100,Thickness=5,Length=1000},FlangeNotches=new List<BeamFlangeNotch>{Notch()}};Reject(pipe.Validate,"flange notch cannot be attached to pipe");
        beam=Beam();notch=Notch();beam.FlangeNotches.Add(notch);m=Mark(beam);var old=Json.Copy(m);old.Schema=11;Reject(old.Validate,"old schema cannot silently ignore local notch");
        m.Parameters.Add(new MarkParameter{Name="W",Value=15});m.Bindings.Add(new PartBinding{PartId=beam.Id,Property=BeamFlangeNotches.BindingPrefix(notch.Id)+"Width",Formula="W"});
        var family=new NodeFamilyTemplate{Name="Подрезанный двутавр",Mark=m};
        var a=NodeFamilyLibrary.Instantiate(Json.Read<NodeFamilyTemplate>(Json.Write(family)),"A",null,new Dictionary<string,double>{{"W",10}});
        var b=NodeFamilyLibrary.Instantiate(family,"B",null,new Dictionary<string,double>{{"W",30}});NodePlacement.PlaceFamily(a,new Vector3(10000,20000,0));ParametricEngine.Solve(a.Mark);
        Check(Near(a.Mark.Parts[0].FlangeNotches[0].Width,10)&&Near(b.Mark.Parts[0].FlangeNotches[0].Width,30),"serialized placed families keep independent notch widths");
        var nodes=new DrawingNodes();nodes.Put(a.Mark);nodes.Put(b.Mark);Json.Read<DrawingNodes>(Json.Write(nodes)).Validate();Check(true,"notched families coexist in drawing registry");
        m.Parameters[0].Value=100;var before=Json.Write(m);Reject(()=>ParametricEngine.Solve(m),"oversized width formula rejected");Check(before==Json.Write(m),"failed notch solve is atomic");
        beam=Beam();notch=Notch();beam.FlangeNotches.Add(notch);m=Mark(beam);
        var reverse=new RigidPlacement{Origin=new Vector3(0,0,100),AxisY=new Vector3(0,-1,0)};
        Check(Near(Area(ParametricProjection.BuildStable(m,reverse,true,true)),3640),"reversed boundary section takes material from opposite retained side");
        Check(Near(Area(ParametricProjection.Build(m,new RigidPlacement{Origin=new Vector3(0,0,200)},true,true)),3640),"legacy projection entry point also honors local notches");
        beam=Beam();m=Mark(beam);var angle=new RigidPlacement{AxisX=new Vector3(0,0,1),AxisY=new Vector3(Math.Sqrt(.5),Math.Sqrt(.5),0)};
        var original=ParametricProjection.BuildStable(m,angle,false,true);
        var oldEdge=original.Curves.First(c=>(c.SourceKey??"").EndsWith("vertex:0"));var suppress=ViewLineOverrides.Create(oldEdge,ViewLineMode.Suppressed,true,Guid.NewGuid());
        var changed=Json.Copy(m.Parts[0]);changed.FlangeNotches.Add(Notch());m.ReplaceDefinition(changed.Id,changed);
        var altered=ParametricProjection.BuildStable(m,angle,false,true);var applied=ViewLineOverrides.Apply(altered.Curves,new[]{suppress},true,out missing);
        Check(missing==0&&!applied.Any(c=>c.SourceKey==oldEdge.SourceKey),"manual edit of untouched original edge survives adding notch zones");
        beam=Beam();notch=Notch(start:false,offset:50);beam.FlangeNotches.Add(notch);m=Mark(beam);
        m.Parameters.Add(new MarkParameter{Name="L",Value=1200});m.Bindings.Add(new PartBinding{PartId=beam.Id,Property="IBeam.Length",Formula="L"});ParametricEngine.Solve(m);
        Check(Near(BeamFlangeNotches.Start(m.Parts[0].IBeam,m.Parts[0].FlangeNotches[0]),950),"end-referenced notch follows changed stock length");
        var duplicate=Json.Copy(m.Bindings[0]);duplicate.Property=BeamFlangeNotches.BindingPrefix(notch.Id)+"Width";duplicate.Formula="10";m.Bindings.Add(duplicate);m.Bindings.Add(Json.Copy(duplicate));
        Reject(()=>ParametricEngine.Solve(m),"multiple formula owners for same notch dimension rejected");
        beam=Beam();beam.FlangeNotches.Add(Notch());beam.FlangeNotches.Add(Json.Copy(beam.FlangeNotches[0]));Reject(beam.Validate,"duplicate notch identity rejected");
        beam=Beam(8);m=Mark(beam);var full=ParametricProjection.BuildStable(m,sideFrame,false,true);
        var rootKeys=full.Curves.Select(c=>c.SourceKey).Where(k=>k!=null&&k.Contains("fillet:")&&k.Contains(":v:")).Distinct().ToArray();
        changed=Json.Copy(m.Parts[0]);changed.FlangeNotches.Add(Notch(width:46));changed.FlangeNotches.Add(Notch(BeamWing.LowerPositive,width:46));m.ReplaceDefinition(changed.Id,changed);
        altered=ParametricProjection.BuildStable(m,sideFrame,false,true);
        Check(rootKeys.Length>0&&rootKeys.All(k=>altered.Curves.Any(c=>c.SourceKey==k)),"root-fillet silhouette keys do not shift with notched profile centroid");
        beam=Beam();beam.EndCuts=new MemberEndTreatment{End=new PlanarEndCut{AngleXDeg=10}};beam.FlangeNotches.Add(Notch(offset:0));m=new AssemblyMark{Schema=3};m.AddPart(beam,new RigidPlacement());
        Check(Near(Area(Section(m,100)),3640),"cut at opposite end does not forbid notch at unchanged flat start");
        beam=Beam();beam.EndCuts=new MemberEndTreatment{Start=new PlanarEndCut()};beam.FlangeNotches.Add(Notch(offset:0));m=new AssemblyMark{Schema=3};m.AddPart(beam,new RigidPlacement());
        Check(Near(Area(Section(m,100)),3640),"zero-angle zero-offset treatment does not block flat-end notch");
        Console.WriteLine(checks+" beam-flange notch checks passed");
    }
}
