using System;
using System.Collections.Generic;
using System.Linq;
using KotNode.Core;

static class PipeEndWeldTests
{
    static void Check(bool pass,string message)
    {
        if(!pass)throw new Exception(message);
        Console.WriteLine("PASS pipe end weld: "+message);
    }

    static bool Near(double a,double b,double tolerance=1e-6)=>Math.Abs(a-b)<=tolerance;

    static void CheckContact(bool top,bool inclined)
    {
        var mark=new AssemblyMark();
        var plate=mark.AddPart(new PartDefinition{Name="Опорный лист",Kind=PartKind.RectangularPlate,
            Plate=new RectangularPlateShape{Length=1600,Width=1600,Thickness=12}},
            new RigidPlacement{Origin=new Vector3(-800,-800,0)});
        var frame=new RigidPlacement{Origin=new Vector3(0,0,top?-150:-600)};
        if(inclined)
        {
            frame.AxisX=new Vector3(.8,0,-.6);
            frame.AxisY=new Vector3(0,1,0);
        }
        var pipe=mark.AddPart(new PartDefinition{Name="Труба",Kind=PartKind.Pipe,
            Pipe=new PipeShape{OuterDiameter=300,Thickness=16,Length=1000}},frame);
        mark.Schema=49;
        mark.Parameters.Add(new MarkParameter{Name="Diameter",Value=300});
        mark.Bindings.Add(new PartBinding{PartId=pipe.PartId,Property="Pipe.OuterDiameter",Formula="Diameter"});
        mark.EndPlaneLinks.Add(new EndPlaneLink{MemberInstanceId=pipe.Id,PlateInstanceId=plate.Id,
            Start=top,Face=top?PlateFace.Top:PlateFace.Bottom,OffsetFormula="0"});
        ParametricEngine.Solve(mark);

        string outside=ModelWelds.PipeEndFaceKey(top,false),inside=ModelWelds.PipeEndFaceKey(top,true);
        var singles=ModelWelds.Contact(mark,pipe.Id,plate.Id,top);
        Check(singles.Select(s=>s.FaceKey).Distinct().SequenceEqual(new[]{outside,inside})&&
            ModelWelds.Contact(mark,pipe.Id,plate.Id,!top,ModelWelds.BothPipeEndFaces).Count==0,
            "the bearing end exposes one outer and one inner contour only on the contact face");
        var path=ModelWelds.Contact(mark,pipe.Id,plate.Id,top,ModelWelds.BothPipeEndFaces);
        Check(path.First().SourceFrom==0&&path.Last().SourceTo==1&&
            path.Where(s=>s.FaceKey==outside).Last().SourceTo==.5&&path.First(s=>s.FaceKey==inside).SourceFrom==.5&&
            path.Zip(path.Skip(1),(a,b)=>a.SourceTo==b.SourceFrom).All(x=>x),
            "the joined weld reserves separate continuous source intervals");
        foreach(var segment in path)
        {
            var d=new Vector3(segment.A.X-frame.Origin.X,segment.A.Y-frame.Origin.Y,segment.A.Z-frame.Origin.Z);
            double x=d.Dot(frame.AxisX),y=d.Dot(frame.AxisY);
            var radial=new Vector3(x*frame.AxisX.X+y*frame.AxisY.X,x*frame.AxisX.Y+y*frame.AxisY.Y,x*frame.AxisX.Z+y*frame.AxisY.Z);
            bool outer=segment.FaceKey==outside;
            if(!Near(segment.A.Z,top?12:0)||!Near(Math.Sqrt(x*x+y*y),outer?150:134)||
                !Near(radial.Dot(segment.AlongPartA),0)||radial.Dot(segment.AlongPlateA)*(outer?1:-1)<=0||
                segment.AlongPartA.Z*(top?1:-1)<=0)
                throw new Exception("incorrect end weld radius, plate side, or pipe tangent");
        }
        var picture=new ViewWeldOverlay{LegMm=4,Style=ViewWeldStyle.Site,InstanceId=pipe.Id};
        var section=new RigidPlacement{AxisX=new Vector3(1,0,0),AxisY=new Vector3(0,0,1)};
        var cut=WeldSections.ModelSection(path,section,picture).ToList();
        Check(cut.Count==4&&cut.All(p=>p.Points.Count==3&&Near(p.Root.Y,top?12:0)),
            "an axial section shows two inward and two outward weld profiles");

        if(top&&!inclined)
        {
            var view=new RigidPlacement();
            var root=Guid.NewGuid();
            picture.SourceKey=ModelWelds.Source(root);
            var projected=ModelWelds.Project(path,view,false,pipe.Id,root,ModelWelds.CreateVisibility(mark,view,false)).ToList();
            var strokes=ViewWelds.Build(projected,new[]{picture},20,out int unmatched);
            Check(projected.Any(c=>!c.Hidden&&c.SourceTo<=.5)&&projected.Any(c=>!c.Hidden&&c.SourceFrom>=.5)&&
                strokes.Count>0&&unmatched==0,"both contours survive visibility and are drawn on a plan view");
        }

        var rule=new WeldConnectionRule{SourcePrimaryId=pipe.Id,SourceSecondaryId=plate.Id,
            FixedSecondaryId=plate.Id,PrimaryScope=new AnnotationScope{InstanceId=pipe.Id},
            ModelPath=new ModelWeldPath{Top=top,FaceKey=ModelWelds.BothPipeEndFaces}};
        var definition=new WeldDefinition{LegMm=4};
        rule.DefinitionId=definition.Id;
        mark.WeldDefinitions.Add(definition);
        mark.WeldConnectionRules.Add(rule);
        var original=WeldConnections.Resolve(mark,rule).Single();
        var template=new NodeFamilyTemplate{Schema=5,Name="Двусторонний шов торца трубы",Mark=mark};
        var variant=NodeFamilyLibrary.Instantiate(Json.Copy(template),"PIPE-END",null,
            new Dictionary<string,double>{{"Diameter",340}}).Mark;
        var rebuilt=WeldConnections.Resolve(variant,variant.WeldConnectionRules.Single()).Single();
        var end=rebuilt.Path[0].A;
        var delta=new Vector3(end.X-frame.Origin.X,end.Y-frame.Origin.Y,end.Z-frame.Origin.Z);
        Check(original.State==AnnotationReferenceState.Active&&rebuilt.State==AnnotationReferenceState.Active&&
            Near(Math.Sqrt(Math.Pow(delta.Dot(frame.AxisX),2)+Math.Pow(delta.Dot(frame.AxisY),2)),170),
            "a saved family keeps one rule and regenerates both contours at the new diameter");

        mark.EndPlaneLinks[0].OffsetFormula="5";
        ParametricEngine.Solve(mark);
        var gap=WeldConnections.Resolve(mark,mark.WeldConnectionRules.Single()).Single();
        Check(gap.Id==original.Id&&gap.State==AnnotationReferenceState.Dormant&&gap.Path.Count==0,
            "a positive fit-up gap temporarily suspends both weld contours");
        mark.EndPlaneLinks[0].OffsetFormula="0";
        ParametricEngine.Solve(mark);
        var restored=WeldConnections.Resolve(mark,mark.WeldConnectionRules.Single()).Single();
        Check(restored.Id==original.Id&&restored.State==AnnotationReferenceState.Active,
            "returning to contact restores the same double-sided connection");
        if(top&&inclined)
        {
            mark.Instances.Single(i=>i.Id==pipe.Id).Placement.AxisX=new Vector3(.96,0,-.28);
            ParametricEngine.Solve(mark);
            var rotated=WeldConnections.Resolve(mark,mark.WeldConnectionRules.Single()).Single();
            Check(rotated.Id==original.Id&&rotated.State==AnnotationReferenceState.Active&&
                rotated.Path.All(s=>Near(s.A.Z,12)&&Near(s.B.Z,12))&&
                !Near(rotated.Path[0].A.X,original.Path[0].A.X),
                "changing the pipe angle recomputes both contours on the same support face");
        }
        if(!top&&inclined)
        {
            mark.Parts.Single(p=>p.Id==plate.PartId).Plate.Length=1300;
            ParametricEngine.Solve(mark);
            var clipped=WeldConnections.Resolve(mark,mark.WeldConnectionRules.Single()).Single();
            Check(clipped.State==AnnotationReferenceState.Active&&clipped.Path.Any(s=>s.FaceKey==outside)&&
                clipped.Path.Any(s=>s.FaceKey==inside)&&clipped.Path.Count<restored.Path.Count&&
                clipped.Path.All(s=>s.A.X<=500.00001&&s.B.X<=500.00001),
                "the weld is clipped to the plate boundary while retaining both contour identities");
        }
    }

    public static void Run()
    {
        CheckContact(true,false);
        CheckContact(true,true);
        CheckContact(false,true);
    }
}
