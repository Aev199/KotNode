using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KotNode.Core;

static class PlacementArrayTests
{
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS grid: "+name);}
    static bool Near(double a,double b)=>Math.Abs(a-b)<1e-6;
    static void Reject(Action action,string name){bool rejected=false;try{action();}catch(InvalidDataException){rejected=true;}Check(rejected,name);}
    static AssemblyMark Example()
    {
        var m=new AssemblyMark();
        var support=m.AddPart(new PartDefinition{Name="Закладная",Position="1",Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=1400,Width=1100,Thickness=22}},new RigidPlacement());
        var anchor=m.AddPart(new PartDefinition{Name="Анкер",Position="2",IncludeInSpec=true,Kind=PartKind.Pipe,Pipe=new PipeShape{OuterDiameter=20,Thickness=2,Length=200}},new RigidPlacement());
        m.Parameters.AddRange(new[]{new MarkParameter{Name="B",Value=1100,Group="Закладная"},new MarkParameter{Name="Nx",Value=3,Group="Анкеры"},new MarkParameter{Name="Ny",Value=4,Group="Анкеры"}});
        m.PlacementRules.Add(new PlacementRule{TargetInstanceId=anchor.Id,ReferenceInstanceId=support.Id,ExprX="200",ExprY="(B-690)/2",ExprZ="-10",ExprRotYDeg="30"});
        m.PlacementRules.Add(new PlacementRule{Kind=PlacementRuleKind.RectangularArray,TargetInstanceId=anchor.Id,ReferenceInstanceId=support.Id,ExprX="500",ExprY="230",ExprCount="Nx",ExprCountY="Ny"});
        return m;
    }
    public static void Run()
    {
        var m=Example();var report=ParametricEngine.Solve(m);
        Check(m.Instances.Count==13&&report.AddedInstances.Count==11&&m.Schema==14,"3x4 grid and source counted once");
        Check(m.Specification().Single(s=>s.Position=="2").Count==12,"twelve anchors in specification");
        var grid=m.PlacementRules.Last();var ids=grid.GeneratedInstanceIds.ToArray();var source=m.Instances[1];
        Check(m.Instances.Count(i=>Near(i.Placement.Origin.X,1200))==4&&m.Instances.Count(i=>Near(i.Placement.Origin.Y,895))==3,"500x230 grid extents");
        var saved=Json.Read<AssemblyMark>(Json.Write(m));ParametricEngine.Solve(saved);
        Check(saved.PlacementRules.Last().GeneratedInstanceIds.SequenceEqual(ids),"JSON preserves identities");
        m.Parameters[0].Value+=100;ParametricEngine.Solve(m);Check(Near(m.Instances[1].Placement.Origin.Y,255),"base resize follows centering expression");
        var cell=Json.Copy(m.Instances.Single(i=>i.Id==ids[2]).Placement);
        m.Parameters[1].Value=4;ParametricEngine.Solve(m);
        var after=m.Instances.Single(i=>i.Id==ids[2]).Placement;
        Check(m.Instances.Count==17&&Near(cell.Origin.X,after.Origin.X)&&Near(cell.Origin.Y,after.Origin.Y),"column growth preserves logical cell identity");
        m.Parameters[1].Value=3;report=ParametricEngine.Solve(m);
        Check(report.RemovedInstances.Count==4&&m.PlacementRules.Last().GeneratedInstanceIds.SequenceEqual(ids),"shrink removes only last column");
        m.Instances[0].Placement=new RigidPlacement{Origin=new Vector3(100,200,300),AxisX=new Vector3(0,1,0),AxisY=new Vector3(0,0,1)};
        ParametricEngine.Solve(m);source=m.Instances[1];var child=m.Instances.Single(i=>i.Id==ids[0]);
        Check(Near(child.Placement.Origin.Y-source.Placement.Origin.Y,500)&&Near(child.Placement.Origin.X,source.Placement.Origin.X),"grid follows rotated support");
        Check(Json.Write(child.Placement.AxisX)==Json.Write(source.Placement.AxisX)&&Json.Write(child.Placement.AxisY)==Json.Write(source.Placement.AxisY),"copies preserve inclined anchor axes");
        var family=NodeFamilyLibrary.Instantiate(new NodeFamilyTemplate{Name="Сетка",Mark=m},"GRID",null,new Dictionary<string,double>{{"Ny",2}});
        Check(family.Mark.Instances.Count==7&&m.Instances.Count==13&&family.Mark.Parameters[0].Group=="Закладная","family copies keep groups and independent parameters");
        foreach(double n in new[]{0,1.5,201}){var bad=Json.Copy(m);bad.Parameters[1].Value=n;string before=Json.Write(bad);Reject(()=>ParametricEngine.Solve(bad),"invalid count "+n);Check(before==Json.Write(bad),"count rejection is atomic");}
        var tooMany=Json.Copy(m);tooMany.Parameters[1].Value=200;Reject(()=>ParametricEngine.Solve(tooMany),"combined grid count limit");
        var old=Json.Copy(m);old.Schema=13;Reject(old.Validate,"old schema cannot drop grid");
        m=Example();m.PlacementRules.Last().Kind=PlacementRuleKind.LinearArray;m.PlacementRules.Last().ExprY="0";ParametricEngine.Solve(m);
        var root=m.PlacementRules.Last();var row=new[]{root.TargetInstanceId}.Concat(root.GeneratedInstanceIds).ToArray();
        foreach(var id in row)m.PlacementRules.Add(new PlacementRule{Kind=PlacementRuleKind.LinearArray,TargetInstanceId=id,ReferenceInstanceId=m.Instances[0].Id,ExprY="230",ExprCount="Ny"});
        ParametricEngine.Solve(m);var geometry=m.Instances.ToDictionary(i=>i.Id,i=>Json.Write(i.Placement));
        PlacementArrays.ConvertToGrid(m,root.Id);ParametricEngine.Solve(m);
        Check(m.PlacementRules.Count==2&&m.PlacementRules.Last().Kind==PlacementRuleKind.RectangularArray,"merge four rules to one grid");
        Check(m.Instances.All(i=>geometry[i.Id]==Json.Write(i.Placement)),"conversion preserves all anchors, locations and axes");
        string snapshot=Json.Write(m);Reject(()=>PlacementArrays.ConvertToGrid(m,m.PlacementRules[0].Id),"unsupported merge rejected");Check(snapshot==Json.Write(m),"merge rejection is atomic");
        Check(PlacementArrays.Remove(m,root.Id).Count==11&&m.Instances.Count==2&&m.PlacementRules.Count==1,"array removal keeps source and removes copies");ParametricEngine.Solve(m);
        var p=new MarkParameter{Name="Bend_trim",Label="Поправка гиба",Formula="10"};p.Group=ParameterGroups.Suggest(p);
        Check(p.Group=="Анкеры"&&ParameterGroups.Matches(p,"Анкеры","ГИБА",2)&&!ParameterGroups.Matches(p,"Анкеры","",1),"group, search and calculated filter");
        p=Json.Read<MarkParameter>("{\"Name\":\"L_base\",\"Value\":1400}");Check(ParameterGroups.Suggest(p)=="Закладная деталь","legacy parameters receive group suggestions");
    }
}
