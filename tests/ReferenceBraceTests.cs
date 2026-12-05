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

    static void CheckObliqueBraces()
    {
        foreach(var preset in new[]{(Id:10,Rows:2,Stations:4,Angle:45,Mass:310.91),
            (Id:11,Rows:4,Stations:5,Angle:40,Mass:357.82),(Id:12,Rows:2,Stations:4,Angle:40,Mass:239.98)})
        {
            var family=NodeFamilyLibrary.CreateReferenceBrace(preset.Id);
            family.Validate();
            var mark=family.Mark;
            var tube=mark.Instances.Single(i=>mark.Parts.Single(p=>p.Id==i.PartId).Name=="Труба распорки");
            var axis=tube.Placement.AxisX.Cross(tube.Placement.AxisY);
            Check(mark.Parts.Count(p=>p.Kind==PartKind.IBeam)==preset.Rows&&Near(Math.Atan2(axis.Y,axis.X)*180/Math.PI,preset.Angle)&&
                mark.PlateFits.Count==3*preset.Rows&&mark.Instances.Count(i=>mark.Parts.Any(p=>p.Id==i.PartId&&p.IncludeInSpec))==7+2*preset.Stations,
                "oblique preset includes the correct stack, rib pattern, contact angle and wall supports");
            Check(Math.Abs(AssemblyReporting.BuildMarkSpec(mark).TotalMassKg-preset.Mass)<.02,
                "scheduled stock mass excludes contextual guard-wall components");
            var states=mark.WeldConnectionRules.SelectMany(rule=>WeldConnections.Resolve(mark,rule)).Select(r=>r.State).ToList();
            Check(states.Count==7&&states.All(state=>state==AnnotationReferenceState.Active),
                "pipe end and both groups of gusset welds resolve at the preset angle");
        }

        var template=NodeFamilyLibrary.CreateReferenceBrace(10,new[]{"50Б1","70Ш1","55Б1"});
        var familyCopy=NodeFamilyLibrary.Instantiate(Json.Copy(template),"MIX-OBLIQUE",null,
            new System.Collections.Generic.Dictionary<string,double>{{"Alpha",35},{"Beta",10},{"Wall_D",760},{"Wall_pitch",1200}});
        var variant=familyCopy.Mark;
        CheckStack(variant,new[]{"50Б1","70Ш1","55Б1"});
        foreach(var fit in variant.PlateFits)
        {
            var shelf=variant.Instances.Single(i=>i.Id==fit.TargetInstanceId);
            var wall=variant.Instances.Single(i=>i.Id==fit.LeftInstanceId);
            var shape=variant.Parts.Single(p=>p.Id==shelf.PartId).PolygonPlate;
            var beam=variant.Instances.Single(i=>i.Id==fit.RightInstanceId);
            var beamShape=variant.Parts.Single(p=>p.Id==beam.PartId).IBeam;
            var perimeter=shape.Contour();
            Check(perimeter.Points.Where((_,i)=>perimeter.EdgeKeys[i]=="outer:3").All(p=>
            {
                var pt=shelf.Placement.ToWorld(new Vector3(p.X,p.Y,0));
                return Near(Math.Sqrt(Math.Pow(pt.X-wall.Placement.Origin.X,2)+Math.Pow(pt.Y-wall.Placement.Origin.Y,2)),380);
            })&&Near(shelf.Placement.ToWorld(new Vector3(shape.Outer[1].X,0,0)).Y,-beamShape.Height),
                "the fitted shelf tracks both resized wall pipe and the specific rear flange");
        }
        Check(variant.WeldConnectionRules.SelectMany(rule=>WeldConnections.Resolve(variant,rule))
                .All(w=>w.State==AnnotationReferenceState.Active),
            "the pipe-end and gusset contacts remain active after changing both angles");
        var panel=variant.Parts.Single(p=>p.Name=="Опорный лист");
        Check(panel.Plate.Length>=720/Math.Sin(35*Math.PI/180)&&template.Mark.Parameters.Single(p=>p.Name=="Wall_D").Value==630,
            "changes in the variant do not propagate to the saved family");

        variant.Parameters.Single(p=>p.Name=="Shelf_width").Value=900;
        var before=Json.Write(variant);
        bool rejected=false;
        try{ParametricEngine.Solve(variant);}catch(System.IO.InvalidDataException){rejected=true;}
        Check(rejected&&Json.Write(variant)==before,"an overwide cut is rejected without a partial rebuild");
    }

    public static void Run()
    {
        CheckObliqueBraces();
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
