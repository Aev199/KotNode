using System;
using System.Collections.Generic;
using System.Linq;
using KotNode.Core;

static class ViewCompositionTests
{
    static void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS view composition: "+name);}
    public static void Run()
    {
        var mark=new AssemblyMark();
        var anchor=mark.AddPart(new PartDefinition{Name="Anchor",Kind=PartKind.Pipe,Pipe=new PipeShape{OuterDiameter=20,Thickness=2,Length=100}},new RigidPlacement());
        mark.AddPart(new PartDefinition{Name="Occluder",Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=100,Width=100,Thickness=10}},new RigidPlacement{Origin=new Vector3(-50,-50,120)});
        var ids=new List<Guid>{anchor.PartId};
        var scene=ViewComposition.Scene(mark,ids);
        Check(scene.Parts.Count==1&&scene.Instances.Single().Id==anchor.Id,"subset preserves physical identity");
        var a=ParametricProjection.BuildStable(scene,new RigidPlacement(),false,true);
        var b=ParametricProjection.BuildStable(mark,new RigidPlacement(),false,true);
        Check(a.Curves.Any(c=>!c.Hidden)&&b.Curves.Any(c=>c.Hidden),"excluded occluder does not hide selected geometry");
        mark.Instances.Add(new PartInstance{PartId=anchor.PartId,Placement=new RigidPlacement{Origin=new Vector3(30,0,0)}});
        Check(ViewComposition.Scene(mark,Json.Copy(ids)).Instances.Count==2,"new array copies included by definition");
        scene.Parts[0].Pipe.Length=200;
        Check(mark.Parts[0].Pipe.Length==100&&mark.Instances.Count==3,"scene cannot mutate source");
        Check(object.ReferenceEquals(mark,ViewComposition.Scene(mark,null)),"legacy null means all");
        bool rejected=false;try{ViewComposition.Scene(mark,new List<Guid>());}catch(System.IO.InvalidDataException){rejected=true;}
        Check(rejected,"empty selection rejected");
        rejected=false;try{ViewComposition.Scene(mark,new List<Guid>{Guid.NewGuid()});}catch(System.IO.InvalidDataException){rejected=true;}
        Check(rejected,"deleted definition rejected");
        var parent=new RigidPlacement{Origin=new Vector3(10,20,30),AxisX=new Vector3(0,1,0),AxisY=new Vector3(0,0,1)};
        var local=ViewComposition.LocalPlane(50);
        var world=local.InParent(parent);
        Check(Math.Abs(world.Origin.X-60)<1e-8&&Math.Abs(world.Origin.Y-20)<1e-8,"local offset follows inclined axis");
        var n=world.AxisX.Cross(world.AxisY);
        var reverse=ViewComposition.LocalPlane(50,true).InParent(parent);
        Check(n.Dot(reverse.AxisX.Cross(reverse.AxisY))<-.999,"reverse observation flips normal");
        var mark=new AssemblyMark();
        var a=mark.AddPart(new PartDefinition{Name="Selected",Position="1",Kind=PartKind.RectangularPlate,
            Plate=new RectangularPlateShape{Length=10,Width=10,Thickness=1}},new RigidPlacement());
        mark.AddPart(new PartDefinition{Name="Occluder",Position="2",Kind=PartKind.RectangularPlate,
            Plate=new RectangularPlateShape{Length=30,Width=30,Thickness=1}},new RigidPlacement{Origin=new Vector3(-10,-10,2)});
        var ids=new List<Guid>{a.PartId};
        var scene=ViewComposition.Scene(mark,ids);
        Check(scene.Instances.Count==1&&mark.Instances.Count==2,"filter leaves original assembly unchanged");
        var raw=ParametricProjection.BuildStable(scene,new RigidPlacement(),false,true);
        Check(raw.Curves.Count>0&&raw.Curves.All(c=>!c.Hidden),"excluded plate cannot occlude selected plate");
        var copy=Json.Copy(a);copy.Id=Guid.NewGuid();copy.Placement.Origin.X=40;mark.Instances.Add(copy);
        Check(ViewComposition.Scene(mark,ids).Instances.Count==2,"new array instances enter selected composition");
        Check(object.ReferenceEquals(ViewComposition.Scene(mark,null),mark),"legacy composition includes entire assembly");
        scene.Parts[0].Plate.Length=99;
        Check(mark.Parts.Single(p=>p.Id==a.PartId).Plate.Length==10,"scene owns independent shape copies");
        bool rejected=false;
        try{ViewComposition.Scene(mark,new List<Guid>());}catch(System.IO.InvalidDataException){rejected=true;}
        Check(rejected,"empty selection rejected");
        rejected=false;
        try{ViewComposition.Scene(mark,new List<Guid>{Guid.NewGuid()});}catch(System.IO.InvalidDataException){rejected=true;}
        Check(rejected,"deleted selection rejected");
        Check(ViewComposition.Scene(mark,Json.Copy(ids)).Instances.Count==2,"serialized composition preserves array selection");
        parent.Origin.X=100;
        Check(Math.Abs(local.InParent(parent).Origin.X-150)<1e-8,"plane follows moved part");
    }
}
