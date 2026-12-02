using System;
using System.Collections.Generic;
using System.Linq;
using KotNode.Core;
static class LeaderAndSnapTests
{
    static void Check(bool value,string message){if(!value)throw new Exception(message);Console.WriteLine("PASS leader/snap: "+message);}
    public static void Run()
    {
        var mark=new AssemblyMark();var plate=mark.AddPart(new PartDefinition{Name="Лист",Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=400,Width=400,Thickness=10}},new RigidPlacement());
        var raw=ParametricProjection.BuildStable(mark,new RigidPlacement(),false,true).Curves;
        var weld=ViewWelds.CreateForChain(ViewLineOverrides.Chain(raw).First(),ViewWeldStyle.Site,ViewWeldSide.Left,6,true,Guid.NewGuid()).First();
        var leader=new ViewLeader{Kind=ViewLeaderKind.Weld,Target=new ViewAnchor{Kind=ViewAnchorKind.WeldMidpoint,WeldId=weld.Id},FullWeldLabel=true,WeldDesignation="Н1-Рш",WeldStandard="ГОСТ 14098-91"};
        Check(ViewAnnotations.FormatLeaderText(leader,mark,new[]{weld})=="Н1-Рш-◺6\\PГОСТ 14098-91","existing leaders still show the leg by default");
        leader.HideWeldLeg=true;leader=Json.Copy(leader);
        Check(ViewAnnotations.FormatLeaderText(leader,mark,new[]{weld})=="Н1-Рш\\PГОСТ 14098-91","hidden leg leaves designation and standard without dangling separator");
        Check(weld.LegMm==6,"hiding the label does not alter weld geometry or size");
        weld.LegMm=8;Check(ViewAnnotations.FormatLeaderText(leader,mark,new[]{weld})=="Н1-Рш\\PГОСТ 14098-91","hidden leg remains hidden after a weld size edit");
        leader.HideWeldLeg=false;Check(ViewAnnotations.FormatLeaderText(leader,mark,new[]{weld}).Contains("◺8"),"showing the leg again uses its current value");
        leader.HideWeldLeg=true;leader.FullWeldLabel=false;
        Check(ViewAnnotations.FormatLeaderText(leader,mark,new[]{weld})=="Н1-Рш","compact hidden-leg leader retains the designation");
        var oldJson=Json.Write(leader).Replace("\"HideWeldLeg\":true,","");
        Check(!Json.Read<ViewLeader>(oldJson).HideWeldLeg,"older saved leaders retain the old display default");
        var a=Guid.NewGuid();var b=Guid.NewGuid();
        var overlap=new[]{new ParametricProjection.Curve2{InstanceId=a,SourceKey="edge",X0=0,Y0=0,X1=100,Y1=0},new ParametricProjection.Curve2{InstanceId=b,SourceKey="edge",X0=0,Y0=0,X1=100,Y1=0}};
        var candidates=ViewAnnotations.SnapCandidates(ViewLineOverrides.Chain(overlap),0,0,5,false,false,true);
        Check(candidates.Count==2&&candidates.Select(c=>c.Anchor.InstanceId).Distinct().Count()==2,"coincident objects remain separately selectable");
        var selected=candidates.Single(c=>c.Anchor.InstanceId==b).Anchor;
        Check(ViewAnnotations.ResolveAnchor(selected,new[]{overlap[1]},null,20,out _)!=null&&ViewAnnotations.ResolveAnchor(selected,new[]{overlap[0]},null,20,out _)==null,"selected object is retained rather than replaced by a coincident neighbour");
        overlap[1].X0=overlap[1].X1=50;overlap[1].Y0=-100;overlap[1].Y1=100;
        candidates=ViewAnnotations.SnapCandidates(ViewLineOverrides.Chain(overlap),50,0,5,false,false,true);
        Check(candidates.Any(c=>c.Anchor.Kind==ViewAnchorKind.EdgeIntersection)&&candidates.Count(c=>c.Anchor.Kind!=ViewAnchorKind.EdgeIntersection)==2,"cross-part intersection and independent edge anchors are distinct options");
        candidates=ViewAnnotations.SnapCandidates(ViewLineOverrides.Chain(overlap.Take(1)),0,0,5,false,false,true);
        Check(candidates.Count==1,"unambiguous click retains the single-object workflow");
        Check(ViewAnnotations.SnapCandidates(ViewLineOverrides.Chain(overlap),1000,1000,5).Count==0,"no candidates outside snapping tolerance");
    }
}
