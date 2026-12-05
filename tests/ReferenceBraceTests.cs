using System;
using System.Linq;
using KotNode.Core;

static class ReferenceBraceTests
{
    static void Check(bool pass,string message)
    {
        if(!pass)throw new Exception(message);
        Console.WriteLine("PASS reference brace: "+message);
    }

    static bool Near(double a,double b)=>Math.Abs(a-b)<1e-6;

    static void CheckStack(AssemblyMark mark,string[] profiles)
    {
        var rows=mark.Instances.Select(i=>(Instance:i,Part:mark.Parts.Single(p=>p.Id==i.PartId)))
            .Where(row=>row.Part.Kind==PartKind.IBeam).ToList();
        double width=rows.Sum(row=>row.Part.IBeam.Width),z=-width/2;
        Check(rows.Select(row=>row.Part.IBeam.Profile).SequenceEqual(profiles)&&rows.All(row=>
        {
            var beam=row.Part.IBeam;var origin=row.Instance.Placement.Origin;
            bool matches=Near(origin.Y+beam.Height/2,0)&&Near(origin.Z-beam.Width/2,z);
            z+=beam.Width;
            return matches;
        }),"ordered profiles stay in contact and their front flanges align");
    }

    public static void Run()
    {
        foreach(var preset in new[]{(Id:4,Count:2,Profile:"55Б1",Mass:335.90),
            (Id:5,Count:3,Profile:"50Б1",Mass:213.94),(Id:6,Count:3,Profile:"55Б1",Mass:311.25)})
        {
            var f=NodeFamilyLibrary.CreateReferenceBrace(preset.Id);
            f.Validate();
            CheckStack(f.Mark,Enumerable.Repeat(preset.Profile,preset.Count).ToArray());
            Check(f.Mark.Instances.Count(i=>f.Mark.Parts.Any(p=>p.Id==i.PartId&&p.IncludeInSpec))==15&&
                Math.Abs(AssemblyReporting.BuildMarkSpec(f.Mark).TotalMassKg-preset.Mass)<.015,
                "reference assembly includes one sheet, six gussets, eight ribs and the scheduled stock mass");
            using(WeldConnections.BeginReadBatch(f.Mark))
                Check(f.Mark.WeldConnectionRules.All(rule=>WeldConnections.Resolve(f.Mark,rule).Single().State==AnnotationReferenceState.Active),
                    "all predefined tube and gusset welds resolve in the reference geometry");
        }

        var profiles=new[]{"10Б1","55Б1",BeamCatalog.Profiles().Last(),"50Б1"};
        var template=NodeFamilyLibrary.CreateReferenceBrace(5,profiles);
        var variant=NodeFamilyLibrary.Instantiate(Json.Copy(template),"MIX",null);
        CheckStack(variant.Mark,profiles);

        var beam=variant.Mark.Parts.Where(p=>p.Kind==PartKind.IBeam).Last();
        var replacement=Json.Copy(beam);
        profiles[profiles.Length-1]="70Ш1";
        replacement.IBeam=BeamCatalog.Create("70Ш1",beam.IBeam.Length);
        variant.Mark.ReplaceDefinition(beam.Id,replacement);
        ParametricEngine.Solve(variant.Mark);
        CheckStack(variant.Mark,profiles);
        var upper=variant.Mark.Parts.Single(p=>p.Name=="Ребро пояса, верхнее").PolygonPlate;
        var lower=variant.Mark.Parts.Single(p=>p.Name=="Ребро пояса, нижнее").PolygonPlate;
        Check(Near(upper.BlankLength,replacement.IBeam.Height-12)&&Near(lower.BlankLength,
            variant.Mark.Parts.First(p=>p.Kind==PartKind.IBeam).IBeam.Height-12)&&
            template.Mark.Parts.Where(p=>p.Kind==PartKind.IBeam).Last().IBeam.Profile=="50Б1",
            "editing one row updates its ribs and preserves the saved family");
        var plan=variant.Views.First();
        var curves=ParametricProjection.BuildStable(variant.Mark,plan.Frame,false,true);
        Check(ViewAnnotations.ResolveAnchor(plan.Dimensions[0].AnchorA,curves.Curves,null,20,out _,mark:variant.Mark)!=null&&
            ViewAnnotations.ResolveAnchor(plan.Dimensions[0].AnchorB,curves.Curves,null,20,out _,mark:variant.Mark)!=null,
            "the plan dimension resolves on the rebuilt support sheet");
    }
}
