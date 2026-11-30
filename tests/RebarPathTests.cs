using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KotNode.Core;

static class RebarPathTests
{
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS rebar path: "+message);}
    static bool Near(double a,double b)=>Math.Abs(a-b)<1e-7;
    static void Reject(Action action,string message){bool rejected=false;try{action();}catch(InvalidDataException){rejected=true;}Check(rejected,message);}
    static void RejectAtomic(AssemblyMark mark,string message)
    {string before=Json.Write(mark);Reject(()=>ParametricEngine.Solve(mark),message);Check(before==Json.Write(mark),message+" leaves the model unchanged");}
    static AssemblyMark Anchor()
    {
        var mark=new AssemblyMark();
        var part=new PartDefinition{Name="Анкер",Position="24",Material="А500С",Kind=PartKind.Rebar,IncludeInSpec=true,
            Rebar=new RebarShape{Diameter=20,Points=new List<Vector3>{new Vector3(0,0,0),new Vector3(-100,0,0),new Vector3(-966,0,-500)},BendRadii=new List<double>{90}}};
        var inst=mark.AddPart(part,new RigidPlacement());
        mark.Parameters=new List<MarkParameter>{new MarkParameter{Name="d",Value=20},new MarkParameter{Name="A",Value=30},
            new MarkParameter{Name="Head",Value=100},new MarkParameter{Name="Tail",Value=1000},
            new MarkParameter{Name="Dop",Formula="8*d"},new MarkParameter{Name="R",Formula="(Dop+d)/2"},new MarkParameter{Name="Trim",Formula="R*tan(A/2)"}};
        mark.Bindings.Add(new PartBinding{PartId=part.Id,Property="Rebar.Diameter",Formula="d"});
        mark.RebarBindings.Add(new RebarPathBinding{PartId=part.Id,Profile=RebarBendProfile.Periodic,Points=new List<RebarPointExpr>{
            new RebarPointExpr{X="0",Y="0",Z="0"},new RebarPointExpr{X="-Head-Trim",Y="0",Z="0"},
            new RebarPointExpr{X="-Head-Trim-(Tail+Trim)*cos(A)",Y="0",Z="-(Tail+Trim)*sin(A)"}},MandrelDiameters=new List<string>{"Dop"}});
        mark.PlacementRules.Add(new PlacementRule{TargetInstanceId=inst.Id,ExprX="200",ExprY="205",ExprZ="-d/2"});
        return mark;
    }
    public static void Run()
    {
        Check(Near(RebarPathFormulas.MinimumMandrel(16,RebarBendProfile.Smooth),40)&&Near(RebarPathFormulas.MinimumMandrel(20,RebarBendProfile.Smooth),80),"SP smooth profile switches at exactly 20 mm");
        Check(Near(RebarPathFormulas.MinimumMandrel(16,RebarBendProfile.Periodic),80)&&Near(RebarPathFormulas.MinimumMandrel(20,RebarBendProfile.Periodic),160),"SP periodic profile switches at exactly 20 mm");
        Reject(()=>RebarPathFormulas.MinimumMandrel(20,(RebarBendProfile)9),"unknown profile rejects");
        var mark=Anchor();ParametricEngine.Solve(mark);var shape=mark.Parts.Single().Rebar;
        Check(mark.Schema==13&&Near(shape.BendRadii.Single(),90),"mandrel D160 converts to centreline R90 for bar d20 and promotes schema");
        Check(Near(shape.CenterlineLengthMm(),1100+90*Math.PI/6),"straight lengths plus bend arc give the developed length");
        double mass=mark.Parts.Single().UnitMassKg();
        mark.Parameters.Single(p=>p.Name=="A").Value=45;ParametricEngine.Solve(mark);shape=mark.Parts.Single().Rebar;
        Check(Near(shape.Points[0].Z,0)&&Near(shape.Points[1].Z,0)&&Near(mark.Instances.Single().Placement.Origin.Z,-10),"changing bend angle leaves the horizontal weld branch under the plate");
        Check(Near(shape.CenterlineLengthMm(),1100+90*Math.PI/4)&&mark.Parts.Single().UnitMassKg()>mass,"bend angle updates length and mass");
        mark.Parameters.Single(p=>p.Name=="d").Value=32;ParametricEngine.Solve(mark);
        Check(Near(mark.Parts.Single().Rebar.BendRadii.Single(),144)&&Near(mark.Instances.Single().Placement.Origin.Z,-16),"diameter-dependent mandrel and axis depth solve together");
        var bad=Json.Copy(mark);bad.RebarBindings[0].MandrelDiameters[0]="100";RejectAtomic(bad,"undersized tooling rejects");
        bad=Json.Copy(mark);bad.RebarBindings.Add(Json.Copy(bad.RebarBindings[0]));RejectAtomic(bad,"two path controllers reject");
        bad=Json.Copy(mark);bad.RebarBindings[0].Points[2].Z="Missing";RejectAtomic(bad,"unknown coordinate parameter rejects");
        bad=Json.Copy(mark);bad.RebarBindings[0].Points[1]=Json.Copy(bad.RebarBindings[0].Points[0]);RejectAtomic(bad,"zero length segment rejects");
        bad=Json.Copy(mark);bad.RebarBindings[0].MandrelDiameters[0]="1e9";
        bad.RebarBindings[0].Points[1]=new RebarPointExpr{X="-1",Y="0",Z="0"};RejectAtomic(bad,"bend that cannot fit rejects");
        bad=Json.Copy(mark);bad.RebarBindings[0].MandrelDiameters.Clear();RejectAtomic(bad,"missing tooling formula rejects");
        var dir=Path.Combine(Path.GetTempPath(),"knot-rebar-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        try
        {
            string path=Path.Combine(dir,"anchor.knfamily.json");NodeFamilyLibrary.Save(path,new NodeFamilyTemplate{Name="Анкер",Mark=mark});
            var family=NodeFamilyLibrary.Load(path);
            var first=NodeFamilyLibrary.Instantiate(family,"A","Первый",new Dictionary<string,double>{{"A",30}});
            var second=NodeFamilyLibrary.Instantiate(family,"B","Второй",new Dictionary<string,double>{{"A",45}});
            Check(first.Mark.RebarBindings[0].Points[2].Z=="-(Tail+Trim)*sin(A)"&&first.Mark.RebarBindings[0].Profile==RebarBendProfile.Periodic,"family file preserves point formulas and bending rule");
            Check(!Near(first.Mark.Parts.Single().Rebar.Points[2].Z,second.Mark.Parts.Single().Rebar.Points[2].Z),"two family inserts retain independent bend angles");
            var old=Json.Write(first.Mark).Replace("\"Schema\":13","\"Schema\":12");
            Reject(()=>Json.Read<AssemblyMark>(old).Validate(),"path formulas cannot masquerade as a legacy schema");
        }
        finally{Directory.Delete(dir,true);}
        var frozen=Json.Copy(mark);frozen.RebarBindings.Clear();string points=Json.Write(frozen.Parts.Single().Rebar);
        frozen.Parameters.Single(p=>p.Name=="A").Value=20;ParametricEngine.Solve(frozen);
        Check(points==Json.Write(frozen.Parts.Single().Rebar),"removing path formulas retains the last shape");
        var deleted=Json.Copy(mark);var instance=deleted.Instances.Single();deleted.RemoveInstance(instance.Id);deleted.RemoveUnusedDefinition(instance.PartId);ParametricEngine.Solve(deleted);
        Check(deleted.RebarBindings.Count==0&&deleted.Bindings.Count==0,"deleting a controlled bar removes stale path and diameter bindings");
        deleted=Json.Copy(mark);deleted.RemoveMissingInstances(new Guid[0]);ParametricEngine.Solve(deleted);
        Check(deleted.RebarBindings.Count==0&&deleted.Bindings.Count==0,"native ERASE reconciliation removes stale path bindings");
        var straight=Anchor();straight.RebarBindings[0].Points[2]=new RebarPointExpr{X="-1000",Y="0",Z="0"};straight.RebarBindings[0].MandrelDiameters[0]="0";ParametricEngine.Solve(straight);
        Check(Near(straight.Parts.Single().Rebar.CenterlineLengthMm(),1000),"collinear node needs no bending mandrel");
    }
}
