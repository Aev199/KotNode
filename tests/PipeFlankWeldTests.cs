using System;
using System.Collections.Generic;
using System.Linq;
using KotNode.Core;

static class PipeFlankWeldTests
{
    static void Check(bool pass,string message)
    {
        if(!pass)throw new Exception(message);
        Console.WriteLine("PASS pipe flank weld: "+message);
    }

    public static void Run()
    {
        var mark=new AssemblyMark{Schema=50};
        var pipe=mark.AddPart(new PartDefinition{Name="Труба",Kind=PartKind.Pipe,
            Pipe=new PipeShape{OuterDiameter=300,Thickness=8,Length=900}},new RigidPlacement
            {
                Origin=new Vector3(0,0,8),AxisX=new Vector3(0,1,0),AxisY=new Vector3(0,0,1)
            });
        var plate=mark.AddPart(new PartDefinition{Name="Косынка",Kind=PartKind.PolygonPlate,
            PolygonPlate=new PolygonPlateShape
            {
                Thickness=16,
                Outer=new List<Point2>{new Point2(50,149),new Point2(850,149),new Point2(750,260),new Point2(150,260)},
                Holes=new List<List<Point2>>{new List<Point2>{new Point2(420,149.2),new Point2(460,149.2),
                    new Point2(460,157),new Point2(420,157)}}
            }},new RigidPlacement());
        const string side=ModelWelds.PositivePipeFlank;
        var path=ModelWelds.Contact(mark,pipe.Id,plate.Id,true,side);
        Check(path.Count==4&&path.All(s=>Math.Abs(s.A.Y-Math.Sqrt(22500-64))<1e-7&&s.AlongPlate.Y>.999)&&
            path.Take(2).All(s=>s.A.Z==0&&s.SourceTo<.5&&s.AlongPart.Z<0)&&
            path.Skip(2).All(s=>s.A.Z==16&&s.SourceFrom>.5&&s.AlongPart.Z>0)&&
            ModelWelds.Contact(mark,pipe.Id,plate.Id,true,ModelWelds.NegativePipeFlank).Count==0,
            "each face receives its own exact generator and contour clipping");
        Check(Math.Abs(path[0].B.X-420)<1e-7&&Math.Abs(path[1].A.X-460)<1e-7,
            "an opening interrupts the seams without shifting their stations");

        var trimmed=Json.Copy(mark);
        var tube=trimmed.Parts.Single(p=>p.Id==pipe.PartId);
        tube.EndCuts=new MemberEndTreatment
        {
            Start=new PlanarEndCut{AngleYDeg=30,OffsetMm=100},
            End=new PlanarEndCut{AngleXDeg=-12,OffsetMm=100}
        };
        var cropped=ModelWelds.Contact(trimmed,pipe.Id,plate.Id,true,side);
        Check(cropped.Count==4&&cropped.All(s=>
            s.A.X>=MemberEndCuts.Z(tube,true,s.A.Y,s.A.Z-8)-1e-7&&
            s.B.X<=MemberEndCuts.Z(tube,false,s.B.Y,s.B.Z-8)+1e-7)&&
            Math.Abs(cropped[0].A.X-cropped[2].A.X)>8&&cropped[1].B.X<850,
            "oblique end cuts trim each longitudinal generator at its own actual point");

        var cut=new RigidPlacement{Origin=new Vector3(300,0,0),AxisX=new Vector3(0,1,0),AxisY=new Vector3(0,0,1)};
        var picture=new ViewWeldOverlay{LegMm=6,InstanceId=pipe.Id,Style=ViewWeldStyle.Site};
        var patches=WeldSections.ModelSection(path,cut,picture).ToList();
        Check(patches.Count==2&&patches.Min(p=>p.Root.Y)==0&&patches.Max(p=>p.Root.Y)==16,
            "transverse section shows both weld profiles at the gusset faces");

        var definition=new WeldDefinition{LegMm=6};
        mark.WeldDefinitions.Add(definition);
        var rule=new WeldConnectionRule{SourcePrimaryId=pipe.Id,SourceSecondaryId=plate.Id,
            FixedSecondaryId=plate.Id,DefinitionId=definition.Id,PrimaryScope=new AnnotationScope{InstanceId=pipe.Id},
            ModelPath=new ModelWeldPath{Top=true,FaceKey=side}};
        mark.WeldConnectionRules.Add(rule);
        mark.Parameters.Add(new MarkParameter{Name="Diameter",Value=300});
        mark.Bindings.Add(new PartBinding{PartId=pipe.PartId,Property="Pipe.OuterDiameter",Formula="Diameter"});
        var original=WeldConnections.Resolve(mark,rule).Single();
        var template=Json.Copy(new NodeFamilyTemplate{Schema=5,Name="Косынка на трубе",Mark=mark});
        var variant=NodeFamilyLibrary.Instantiate(template,"GUSSET",null,new Dictionary<string,double>{{"Diameter",340}}).Mark;
        var resized=WeldConnections.Resolve(variant,variant.WeldConnectionRules.Single()).Single();
        Check(original.State==AnnotationReferenceState.Active&&resized.State==AnnotationReferenceState.Active&&
            resized.Path.Count==2&&resized.Path.All(s=>Math.Abs(s.A.Y-Math.Sqrt(28900-64))<1e-7),
            "both faces rebuild when the tube diameter changes in a saved family");

        mark.Parameters[0].Value=290;
        ParametricEngine.Solve(mark);
        var gap=WeldConnections.Resolve(mark,mark.WeldConnectionRules.Single()).Single();
        Check(gap.Id==original.Id&&gap.State==AnnotationReferenceState.Dormant,"a physical gap hides the paired weld");
        mark.Parameters[0].Value=300;
        ParametricEngine.Solve(mark);
        var restored=WeldConnections.Resolve(mark,mark.WeldConnectionRules.Single()).Single();
        Check(restored.Id==original.Id&&restored.State==AnnotationReferenceState.Active,
            "closing the gap restores the same weld");
    }
}
