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
        var thinRib=new[]{
            new ParametricProjection.Curve2{InstanceId=a,SourceKey="left",X0=48,Y0=-100,X1=48,Y1=0,SourceTo=1},
            new ParametricProjection.Curve2{InstanceId=a,SourceKey="right",X0=52,Y0=-100,X1=52,Y1=0,SourceTo=1},
            new ParametricProjection.Curve2{InstanceId=b,SourceKey="plate",X0=0,Y0=0,X1=100,Y1=0,SourceTo=1}};
        var ribChoices=ViewAnnotations.SnapCandidates(ViewLineOverrides.Chain(thinRib),50,0,6,false,false,true);
        Check(ribChoices.Count(c=>c.Anchor.Kind==ViewAnchorKind.EdgePoint&&c.Anchor.InstanceId==a)==2,"both edges of one thin rib remain selectable");
        Check(ribChoices.Count(c=>c.Anchor.Kind==ViewAnchorKind.EdgeIntersection)==2,"both rib-to-plate intersections remain selectable");
        Check(ribChoices.Any(c=>c.Anchor.Kind==ViewAnchorKind.EdgePoint&&c.Anchor.InstanceId==b),"plate edge is a separate option");
        var center=ribChoices.Single(c=>c.Anchor.Kind==ViewAnchorKind.EdgeMidline);
        Check(Math.Abs(center.Point.X-50)<1e-8&&Math.Abs(center.Point.Y)<1e-8,"rib end centre is selectable as a separate virtual anchor");
        ViewAnnotations.ValidateAnchor(center.Anchor);
        var restored=Json.Copy(center.Anchor);
        var resized=thinRib.Select(c=>Json.Copy(c)).ToArray();
        resized[0].X0=resized[0].X1=46;resized[1].X0=resized[1].X1=64;
        Check(Math.Abs(ViewAnnotations.ResolveAnchor(restored,resized,null,20,out _).X-55)<1e-8,"centre follows asymmetric thickness and displacement changes after roundtrip");
        Check(ViewAnnotations.ResolveAnchor(restored,resized.Where(c=>c.SourceKey!="right"),null,20,out _)==null,"missing second edge never silently rebinds to another object");
        var mid=ViewAnnotations.SnapCandidates(ViewLineOverrides.Chain(thinRib),50,-40,6,false,false,true).Single(c=>c.Anchor.Kind==ViewAnchorKind.EdgeMidline);
        Check(Math.Abs(mid.Point.X-50)<1e-8&&Math.Abs(mid.Point.Y+40)<1e-8,"centre is available along the rib not only at its end");
        var pickRight=ribChoices.Single(c=>c.Anchor.Kind==ViewAnchorKind.EdgePoint&&c.Anchor.SourceKey=="right");
        thinRib[1].X0=thinRib[1].X1=70;
        Check(Math.Abs(ViewAnnotations.ResolveAnchor(pickRight.Anchor,thinRib,null,20,out _).X-70)<1e-6,"chosen right rib edge remains associative after movement");
    }
}
