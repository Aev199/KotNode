using System;
using System.Collections.Generic;
using System.Linq;
using KotNode.Core;
static class DraftingToolsTests
{
    static void Check(bool yes,string what){if(!yes)throw new Exception(what);Console.WriteLine("PASS drafting tools: "+what);}
    internal static void Run()
    {
        var mark=new AssemblyMark();
        mark.AddPart(new PartDefinition{Name="Лист",Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=400,Width=400,Thickness=10}},new RigidPlacement());
        var raw=ParametricProjection.BuildStable(mark,new RigidPlacement(),false,true).Curves;
        var chain=ViewLineOverrides.Chain(raw).First(c=>!c.Hidden);
        var w=ViewWelds.CreateForChain(chain,ViewWeldStyle.Site,ViewWeldSide.Left,6,false,Guid.NewGuid()).First();
        var other=Json.Copy(w);other.Id=Guid.NewGuid();other.Style=ViewWeldStyle.Factory;other.IsHidden=true;
        var linked=Json.Copy(w);linked.Id=Guid.NewGuid();
        WeldCatalog.Register(mark,w);linked.DefinitionId=w.DefinitionId;WeldCatalog.Register(mark,linked);WeldCatalog.Register(mark,other);
        var all=new List<ViewWeldOverlay>{w,linked,other};
        var id=WeldGroups.Join(mark,all,new[]{w.Id,other.Id},"k8",8,ViewWeldStyle.Site);
        Check(all.All(x=>x.DefinitionId==id)&&other.IsHidden&&!w.IsHidden,"join includes linked sections and preserves per-view visibility");
        WeldCatalog.Set(mark,id,10,ViewWeldStyle.Factory);
        Check(all.Select(x=>WeldCatalog.Effective(mark,x)).All(x=>x.LegMm==10&&x.Style==ViewWeldStyle.Factory),"one edit updates the shared type and leg");
        Check(WeldGroups.RemovalIds(all,w.Id,false).SetEquals(new[]{w.Id}),"selected deletion leaves other group members intact");
        Check(WeldGroups.RemovalIds(all,w.Id,true).SetEquals(all.Select(x=>x.Id)),"group deletion includes remote presentations");
        var roundtrip=Json.Copy(all);var markCopy=Json.Copy(mark);
        Check(roundtrip[2].IsHidden&&roundtrip.All(x=>WeldCatalog.Effective(markCopy,x).LegMm==10),"visibility and groups survive JSON roundtrip");
        foreach(var style in new[]{ViewWeldStyle.Factory,ViewWeldStyle.Site})
        {
            var visible=Json.Copy(w);visible.DefinitionId=Guid.Empty;visible.Style=style;visible.IsHidden=false;
            var hidden=Json.Copy(visible);hidden.IsHidden=true;
            var a=ViewWelds.Build(raw,new[]{visible},20,out _);var b=ViewWelds.Build(raw,new[]{hidden},20,out _);
            Check(b.Count>0&&b.Count<a.Count&&b.All(s=>s.Hidden),style+" hidden presentation retains its glyphs with group gaps");
            Check(style!=ViewWeldStyle.Site||b.Count%2==0,"hidden site marks remain complete paired crosses");
        }
        var legacy=Json.Copy(w);legacy.DefinitionId=Guid.Empty;legacy.Style=ViewWeldStyle.Hidden;
        var migrated=WeldCatalog.Effective(mark,legacy);
        Check(migrated.Style==ViewWeldStyle.Factory&&migrated.IsHidden,"legacy Hidden retains its factory meaning");
        var instance=mark.Instances[0].Id;
        var curves=new List<ParametricProjection.Curve2>{
            new ParametricProjection.Curve2{InstanceId=instance,SourceKey="a",X0=0,Y0=0,X1=100,Y1=0,SourceFrom=0,SourceTo=1},
            new ParametricProjection.Curve2{InstanceId=instance,SourceKey="b",X0=0,Y0=0,X1=100,Y1=100,SourceFrom=0,SourceTo=1}};
        ViewAnchor Anchor(string key,double t)=>new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=instance,SourceKey=key,Param=t};
        var dim=new ViewDimension{Kind=ViewDimensionKind.Angular,Vertex=Anchor("a",0),AnchorA=Anchor("a",1),AnchorB=Anchor("b",1),OffsetX=50,OffsetY=20};
        var resolved=ViewAnnotations.ResolveDimensions(new[]{dim},curves,null,20,out var lost,null,mark).Single();
        double Angle(ResolvedDimension d)=>Math.Atan2(d.B.Y-d.Center.Y,d.B.X-d.Center.X)-Math.Atan2(d.A.Y-d.Center.Y,d.A.X-d.Center.X);
        Check(lost==0&&Math.Abs(Angle(resolved)-Math.PI/4)<1e-8,"semantic three-point angle resolves 45 degrees");
        curves[1].Y1=50;
        resolved=ViewAnnotations.ResolveDimensions(new[]{dim},curves,null,20,out lost,null,mark).Single();
        Check(Math.Abs(Angle(resolved)-Math.Atan(.5))<1e-8&&resolved.LinePoint.X==50,"angle updates after geometry change while arc offset stays fixed");
        curves.RemoveAt(1);
        Check(ViewAnnotations.ResolveDimensions(new[]{dim},curves,null,20,out lost,null,mark).Count==0&&lost==1,"missing ray hides angle without retargeting it");
        var br=new ViewBreak{A=Anchor("a",0),B=Anchor("a",1)};
        var points=ViewBreaks.Build(br,curves,mark);
        Check(points.First().X==0&&Math.Abs(points.Last().X-100)<1e-8&&points.Any(p=>p.Y>0)&&points.Any(p=>p.Y<0),"S-shaped break meets both anchors and has opposite lobes");
        curves[0].X1=200;
        Check(Math.Abs(ViewBreaks.Build(Json.Copy(br),curves,mark).Last().X-200)<1e-8,"break follows resized geometry after serialization");
        var leader=Json.Copy(new ViewLeader{HasArrowOverride=true,ArrowBlockHandle="1AB"});
        Check(leader.HasArrowOverride&&leader.ArrowBlockHandle=="1AB","native arrow override survives serialization");
        var before=mark.WeldDefinitions.Count;bool rejected=false;other.EndSectionAnchor=Anchor("a",0);
        try{WeldGroups.Join(mark,all,new[]{other.Id},"Invalid",8,ViewWeldStyle.Site);}catch(System.IO.InvalidDataException){rejected=true;}
        Check(rejected&&mark.WeldDefinitions.Count==before,"tee profile cannot join a leg group; failed operation leaves definitions intact");
    }
}
