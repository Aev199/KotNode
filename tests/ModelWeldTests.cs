using System;
using System.Linq;
using System.Collections.Generic;
using KotNode.Core;

static class ModelWeldTests
{
    static void Check(bool condition,string message)
    {if(!condition)throw new Exception(message);Console.WriteLine("PASS model weld: "+message);}

    public static void Run()
    {
        var mark=new AssemblyMark{Schema=32};
        var plate=mark.AddPart(new PartDefinition{Name="Плита",Kind=PartKind.RectangularPlate,
            Plate=new RectangularPlateShape{Length=4000,Width=4000,Thickness=12}},new RigidPlacement{
            Origin=new Vector3(-2000,-2000,0)});
        var bar=mark.AddPart(new PartDefinition{Name="Анкер",Kind=PartKind.Rebar,
            Rebar=new RebarShape{Diameter=20,Points=new List<Vector3>{new Vector3(0,0,-80),new Vector3(0,0,80)}}},new RigidPlacement());
        var array=new PlacementRule{Kind=PlacementRuleKind.RectangularArray,TargetInstanceId=bar.Id,
            ExprX="100",ExprY="100",ExprCount="10",ExprCountY="10"};
        mark.PlacementRules.Add(array);ParametricEngine.Solve(mark);
        var ring=ModelWelds.Contact(mark,bar.Id,plate.Id,true);
        Check(ring.Count>=16&&ring.All(s=>Math.Abs(s.A.Z-12)<1e-6)&&ring.Select(s=>s.FaceKey).Distinct().Count()==1,
            "one closed anchor contact on chosen plate face");
        Check(ModelWelds.Project(ring,new RigidPlacement(),false,bar.Id,Guid.NewGuid()).Count()==ring.Count,
            "contact projects from a different elevation");
        var def=new WeldDefinition();mark.WeldDefinitions.Add(def);
        var rule=new WeldConnectionRule{SourcePrimaryId=bar.Id,SourceSecondaryId=plate.Id,FixedSecondaryId=plate.Id,
            DefinitionId=def.Id,PrimaryScope=new AnnotationScope{Kind=AnnotationScopeKind.Array,ArrayRuleId=array.Id},
            ModelPath=new ModelWeldPath{Top=true,FaceKey=ring[0].FaceKey}};
        mark.WeldConnectionRules.Add(rule);
        Func<List<WeldConnection>> active=()=>WeldConnections.Resolve(mark,rule).Where(c=>c.State==AnnotationReferenceState.Active).ToList();
        var last=active().Single(c=>c.SlotKey=="9:9").Id;
        rule.SuppressedSlots.Add("1:1");
        foreach(var size in new[]{new[]{3,4},new[]{1,1},new[]{6,5},new[]{10,10},new[]{11,10}})
        {
            mark.PlacementRules[0].ExprCount=size[0].ToString();mark.PlacementRules[0].ExprCountY=size[1].ToString();ParametricEngine.Solve(mark);
            Check(active().Count==size[0]*size[1]-(size[0]>1?1:0),"resized physical weld count");
        }
        Check(active().Single(c=>c.SlotKey=="9:9").Id==last,"returned cell keeps logical identity");
        rule.PrimaryScope.SliceKind=ArraySliceKind.Perimeter;
        Check(active().Count==38,"perimeter follows current 11 by 10 array");
        var saved=Json.Copy(mark);saved.Validate();
        saved.Instances.Single(i=>i.Id==plate.Id).Placement.Origin.Z=900;
        Check(WeldConnections.Resolve(saved,saved.WeldConnectionRules[0]).Any(c=>c.State==AnnotationReferenceState.Lost),
            "moving the support away reports lost contact");

        var rib=mark.AddPart(new PartDefinition{Name="Ребро",Kind=PartKind.RectangularPlate,
            Plate=new RectangularPlateShape{Length=80,Width=40,Thickness=8}},new RigidPlacement{
            Origin=new Vector3(0,0,12),AxisX=new Vector3(1,0,0),AxisY=new Vector3(0,0,1)});
        var sides=ModelWelds.Contact(mark,rib.Id,plate.Id,true)
            .Where(s=>Math.Abs(s.B.X-s.A.X)>79).ToList();
        var cut=new RigidPlacement{Origin=new Vector3(40,0,0),AxisX=new Vector3(0,1,0),AxisY=new Vector3(0,0,1)};
        var patches=WeldSections.ModelSection(sides,cut,new ViewWeldOverlay{LegMm=6}).ToList();
        Check(patches.Count==2&&patches.All(p=>p.Points.Count==3),"section crosses both rib toes as independent triangles");
        Check(sides.Count==2&&sides[0].FaceKey!=sides[1].FaceKey,"opposite sides of a rib are independently selectable");
    }
}
