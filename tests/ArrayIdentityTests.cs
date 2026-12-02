using System;
using System.Collections.Generic;
using System.Linq;
using KotNode.Core;
static class ArrayIdentityTests
{
    static void Check(bool value,string message){if(!value)throw new Exception(message);Console.WriteLine("PASS array identity: "+message);}
    static AssemblyMark Example()
    {
        var m=new AssemblyMark();
        var support=m.AddPart(new PartDefinition{Name="Лист",Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=1400,Width=1100,Thickness=22}},new RigidPlacement());
        var anchor=m.AddPart(new PartDefinition{Name="Анкер",Kind=PartKind.Pipe,Pipe=new PipeShape{OuterDiameter=20,Thickness=2,Length=1000}},new RigidPlacement());
        m.Parameters.Add(new MarkParameter{Name="Nx",Value=3});m.Parameters.Add(new MarkParameter{Name="Ny",Value=4});
        m.PlacementRules.Add(new PlacementRule{TargetInstanceId=anchor.Id,ExprX="200",ExprY="205",ExprZ="-10",ExprRotYDeg="30"});
        m.PlacementRules.Add(new PlacementRule{Kind=PlacementRuleKind.RectangularArray,TargetInstanceId=anchor.Id,ExprX="500",ExprY="230",ExprCount="Nx",ExprCountY="Ny"});ParametricEngine.Solve(m);return m;
    }
    public static void Run()
    {
        var m=Example();var original=ArrayAnchors.Cells(m.PlacementRules.Last());
        var raw=ParametricProjection.BuildStable(m,new RigidPlacement(),false,true).Curves;
        var plate=ViewLineOverrides.Chain(raw.Where(c=>c.InstanceId==m.Instances[0].Id));
        var corners=new[]{new Point2(0,0),new Point2(1400,0),new Point2(1400,1100),new Point2(0,1100)};
        var snaps=corners.Select(p=>ViewAnnotations.SnapAnchor(plate,p.X,p.Y,5,false,false,true)).ToList();
        Check(snaps.All(s=>s!=null),"rectangle corners have actual projection anchors");
        var dims=Enumerable.Range(0,4).Select(i=>new ViewDimension{Kind=i%2==0?ViewDimensionKind.Horizontal:ViewDimensionKind.Vertical,AnchorA=snaps[i].Anchor,AnchorB=snaps[(i+1)%4].Anchor,OffsetY=-70}).ToList();
        var last=original.Last();var chains=ViewLineOverrides.Chain(raw.Where(c=>c.InstanceId==last));
        var chain=chains.First(c=>c.Segments.Sum(s=>Math.Abs(s.X1-s.X0)+Math.Abs(s.Y1-s.Y0))>5);
        var welds=ViewWelds.CreateForChain(chain,ViewWeldStyle.Site,ViewWeldSide.Both,6,true,Guid.NewGuid());
        foreach(var count in new[]{3,2,4,1,4})
        {
            m.Parameters[1].Value=count;ParametricEngine.Solve(m);m=Json.Copy(m);
            raw=ParametricProjection.BuildStable(m,new RigidPlacement(),false,true).Curves;
            var resolved=ViewAnnotations.ResolveDimensions(dims,raw,null,20,out var missing,null,m);
            Check(missing==0&&resolved.Count==4,"all independent plate dimensions survive Ny="+count);
        }
        Check(ArrayAnchors.Cells(m.PlacementRules.Last()).SequenceEqual(original),"shrink/regrowth restores all original grid IDs");
        foreach(var counts in new[]{new[]{2,4},new[]{2,2},new[]{1,1},new[]{3,4}})
        {
            m.Parameters[0].Value=counts[0];m.Parameters[1].Value=counts[1];ParametricEngine.Solve(m);m=Json.Copy(m);
        }
        Check(ArrayAnchors.Cells(m.PlacementRules.Last()).SequenceEqual(original),"both grid axes retain slot IDs through shrink, save and regrowth");
        raw=ParametricProjection.BuildStable(m,new RigidPlacement(),false,true).Curves;
        var strokes=ViewWelds.Build(raw,welds,20,out var lost);
        Check(lost==0&&strokes.Count>0,"original weld restores on regrown anchor");
        foreach(var kind in new[]{PlacementRuleKind.LinearArray,PlacementRuleKind.CircularArray})
        {
            var single=new AssemblyMark();var seed=single.AddPart(new PartDefinition{Name="Лист",Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=20,Width=30,Thickness=8}},new RigidPlacement());
            single.PlacementRules.Add(new PlacementRule{Kind=kind,TargetInstanceId=seed.Id,ExprCount="8",ExprX="100"});ParametricEngine.Solve(single);
            var ids=ArrayAnchors.Cells(single.PlacementRules[0]);single.PlacementRules[0].ExprCount="2";ParametricEngine.Solve(single);
            single=Json.Copy(single);single.PlacementRules[0].ExprCount="8";ParametricEngine.Solve(single);
            Check(ArrayAnchors.Cells(single.PlacementRules[0]).SequenceEqual(ids),kind+" restores all original identities");
        }
        m.Parameters[1].Value=2;ParametricEngine.Solve(m);
        var family=NodeFamilyLibrary.Instantiate(new NodeFamilyTemplate{Schema=3,Name="Сетка",Mark=m},"У-02","Узел");
        family.Mark.Parameters[1].Value=4;ParametricEngine.Solve(family.Mark);
        Check(ArrayAnchors.Cells(family.Mark.PlacementRules.Last()).SequenceEqual(original),"family carries dormant array slots without adding them to current instances");
        var corrupt=Json.Copy(m);corrupt.PlacementRules.Last().DormantCells[0].InstanceId=corrupt.Instances[0].Id;
        string before=Json.Write(corrupt);bool rejected=false;try{ParametricEngine.Solve(corrupt);}catch(System.IO.InvalidDataException){rejected=true;}
        Check(rejected&&before==Json.Write(corrupt),"history collision is rejected without mutating the node");

    }
}
