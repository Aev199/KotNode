using System;
using System.Collections.Generic;
using System.Linq;
using KotNode.Core;
static class ArrayExclusionTests
{
    static void Check(bool v,string name){if(!v)throw new Exception(name);Console.WriteLine("PASS array exclusions: "+name);}
    internal static void Run()
    {
        var mark=new AssemblyMark();
        var support=new PartDefinition{Name="Опорный лист",Position="1",IncludeInSpec=true,Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=1000,Width=1000,Thickness=20}};
        mark.AddPart(support,new RigidPlacement());
        var gusset=new PartDefinition{Name="Косынка",Position="2",IncludeInSpec=true,Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=100,Width=100,Thickness=10}};
        mark.AddPart(gusset,new RigidPlacement{Origin=new Vector3(450,0,20)});
        // Keep the stable seed identity even when its visible placement is excluded.
        var source=mark.Instances.Single(i=>i.PartId==gusset.Id);
        var rule=new PlacementRule{Kind=PlacementRuleKind.CircularArray,TargetInstanceId=source.Id,ExprCount="8",ExprAngleDeg="45"};mark.PlacementRules.Add(rule);
        ParametricEngine.Solve(mark);
        var cells=ArrayAnchors.Cells(rule);rule=mark.PlacementRules.Single(r=>r.Id==rule.Id);cells=ArrayAnchors.Cells(rule);
        var original=mark.Instances.ToDictionary(i=>i.Id,i=>Json.Copy(i.Placement));
        ArrayExclusions.Set(mark,cells[0],true);ArrayExclusions.Set(mark,cells[4],true);
        ParametricEngine.Solve(mark);rule=mark.PlacementRules.Single(r=>r.Id==rule.Id);
        Check(ArrayAnchors.Cells(rule).SequenceEqual(cells),"all eight slot identities survive exclusion including the seed");
        Check(mark.Specification().Single(r=>r.PartId==gusset.Id).Count==6,"only six gussets enter the specification");
        Check(mark.Instances.All(i=>Math.Abs(i.Placement.Origin.X-original[i.Id].Origin.X)<1e-8&&Math.Abs(i.Placement.Origin.Y-original[i.Id].Origin.Y)<1e-8),"remaining gussets retain the original 45 degree positions");
        mark.Parts.Single(p=>p.Id==support.Id).Plate.Length=800;ParametricEngine.Solve(mark);
        var active=mark.Instances.Where(i=>i.PartId==gusset.Id&&ArrayExclusions.IsActive(mark,i.Id)).ToList();
        double MaxX(PartInstance i)=>new[]{-50.0,50.0}.SelectMany(x=>new[]{-50.0,50.0}.Select(y=>Math.Abs(i.Placement.ToWorld(new Vector3(x,y,0)).X))).Max();
        Check(active.All(i=>MaxX(i)<400)&&MaxX(mark.Instances.Single(i=>i.Id==cells[0]))>400,"reduced support fits all active gussets; excluded side gussets are outside and ignored");
        var scene=ViewComposition.Scene(mark,null);
        Check(scene.Instances.Count(i=>i.PartId==gusset.Id)==6&&!scene.Instances.Any(i=>i.Id==cells[0]),"excluded geometry does not enter the solved view scene");
        var projection=ParametricProjection.BuildStable(mark,new RigidPlacement(),false,true);
        Check(projection.Curves.All(c=>c.InstanceId!=cells[0]&&c.InstanceId!=cells[4]),"direct projections also omit excluded parts and their occlusion");
        var point=new ViewAnchor{Kind=ViewAnchorKind.PartExtremum,InstanceId=cells[0],Axis=0,Sign=1};
        var role=ArrayAnchors.Bind(point,rule,ArrayAnchorRole.Cell,ArrayAnchorRole.Cell,0,0);
        Check(ArrayAnchors.Current(mark,point)==null&&ArrayAnchors.Current(mark,role)==null,"direct and array-role annotation references remain dormant on excluded cells");
        var saved=Json.Copy(mark);ArrayExclusions.Set(saved,cells[0],false);ParametricEngine.Solve(saved);
        Check(saved.Specification().Single(r=>r.PartId==gusset.Id).Count==7&&ArrayAnchors.Current(saved,role)!=null,"restoring a cell restores the same ID, role anchor and quantity after serialization");
        var shrunk=Json.Copy(mark);var array=shrunk.PlacementRules.Single(r=>r.Id==rule.Id);array.ExprCount="3";ParametricEngine.Solve(shrunk);
        array=shrunk.PlacementRules.Single(r=>r.Id==rule.Id);array.ExprCount="8";ParametricEngine.Solve(shrunk);
        array=shrunk.PlacementRules.Single(r=>r.Id==rule.Id);
        Check(ArrayExclusions.ExcludedIds(shrunk).Contains(ArrayAnchors.Cells(array)[4]),"out-of-range exclusion is retained through shrink and regrowth");
        var grid=Json.Copy(mark);array=grid.PlacementRules.Single(r=>r.Id==rule.Id);array.ExcludedCells.Clear();array.Kind=PlacementRuleKind.RectangularArray;array.ExprCount="3";array.ExprCountY="2";array.ExprX="100";array.ExprY="100";ParametricEngine.Solve(grid);
        array=grid.PlacementRules.Single(r=>r.Id==rule.Id);array.ExcludedCells=ArrayExclusions.Parse("3:2",true);ParametricEngine.Solve(grid);
        array=grid.PlacementRules.Single(r=>r.Id==rule.Id);array.ExprCount="4";ParametricEngine.Solve(grid);
        array=grid.PlacementRules.Single(r=>r.Id==rule.Id);
        Check(ArrayExclusions.ExcludedIds(grid).Contains(ArrayAnchors.Cells(array)[6]),"grid exclusions follow column/row coordinates when grid width changes");
        var family=new NodeFamilyTemplate{Name="Исключения",Mark=Json.Copy(mark)};
        var instanced=NodeFamilyLibrary.Instantiate(family,"У-02","Узел");
        Check(instanced.Mark.Specification().Single(r=>r.PartId==gusset.Id).Count==6,"family instantiation preserves exclusions and quantities");
        var activeRule=saved.PlacementRules.Single(r=>r.Id==rule.Id);
        var corner=new ViewAnchor{Kind=ViewAnchorKind.EdgeIntersection,InstanceId=cells[0],SourceKey="edge1",Param=.5,
            Secondary=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=cells[0],SourceKey="edge2",Param=.5}};
        var last=ArrayAnchors.Bind(corner,activeRule,ArrayAnchorRole.Last,ArrayAnchorRole.Cell,0,0);
        var current=ArrayAnchors.Current(saved,last);
        Check(current!=null&&current.InstanceId==current.Secondary.InstanceId&&current.InstanceId==ArrayAnchors.Cells(activeRule).Last(),"both edges of an intersection follow an array-role reference together");
        var oldReader=Json.Copy(mark);oldReader.Schema=20;bool rejected=false;try{oldReader.Validate();}catch(System.IO.InvalidDataException){rejected=true;}
        Check(rejected,"old model version cannot silently accept exclusions");
    }
}
