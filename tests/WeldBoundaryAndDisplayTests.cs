using System;
using System.Collections.Generic;
using System.Linq;
using KotNode.Core;
static class WeldBoundaryAndDisplayTests
{
    static void Check(bool value,string message){if(!value)throw new Exception(message);Console.WriteLine("PASS weld boundary/display: "+message);}
    static ParametricProjection.Curve2 Line(Guid id,string key,double x0,double y0,double x1,double y1)=>new ParametricProjection.Curve2{InstanceId=id,SourceKey=key,X0=x0,Y0=y0,X1=x1,Y1=y1,SourceFrom=0,SourceTo=1};
    public static void Run()
    {
        var support=Guid.NewGuid();var rib=Guid.NewGuid();
        var edge=Line(support,"support",0,0,1000,0);var limit=Line(rib,"rib",600,-100,600,100);
        var raw=new List<ParametricProjection.Curve2>{edge,limit};
        var weld=new ViewWeldOverlay{InstanceId=support,SourceKey="support",From=0,To=.6,LegMm=6,EndBoundary=new WeldBoundary{Edge=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=rib,SourceKey="rib",Param=.5}}};
        ViewWelds.Validate(weld);
        Check(WeldBounds.TryResolve(weld,raw,null,out var current)&&Math.Abs(current.To-.6)<1e-8,"end resolves to the selected transverse rib");
        var original=Json.Write(weld);limit.X0=limit.X1=800;
        Check(WeldBounds.TryResolve(weld,raw,null,out current)&&Math.Abs(current.To-.8)<1e-8,"moving the rib lengthens the fragment");
        var strokes=ViewWelds.Build(raw,new[]{weld},20,out var lost);
        Check(lost==0&&strokes.Count>0&&strokes.Max(s=>Math.Max(s.X0,s.X1))<=800.01,"actual weld strokes use the moving limit");
        limit.X0=limit.X1=300;
        Check(WeldBounds.TryResolve(weld,raw,null,out current)&&Math.Abs(current.To-.3)<1e-8,"moving the rib back trims the fragment");
        Check(Json.Write(weld)==original,"resolution never overwrites the saved binding or original range");
        weld.EndBoundary.ClearanceMm=10;
        Check(WeldBounds.TryResolve(weld,raw,null,out current)&&Math.Abs(current.To-.29)<1e-8,"clearance is ten physical mm inward from the intersection");
        raw.Remove(limit);Check(ViewWelds.Build(raw,new[]{weld},20,out lost).Count==0&&lost==1,"missing limit hides the weld rather than reverting to the old fraction");
        raw.Add(limit);limit.X0=limit.X1=1200;Check(!WeldBounds.TryResolve(weld,raw,null,out _),"limit beyond the physical edge stays unresolved");
        limit.X0=limit.X1=300;weld=Json.Copy(weld);
        Check(WeldBounds.TryResolve(weld,raw,null,out current)&&Math.Abs(current.To-.29)<1e-8,"restoring the rib reconnects a serialized binding");
        var start=Line(Guid.NewGuid(),"start",100,-100,100,100);raw.Add(start);
        weld.StartBoundary=new WeldBoundary{Edge=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=start.InstanceId,SourceKey="start",Param=.5},ClearanceMm=20};
        Check(WeldBounds.TryResolve(weld,raw,null,out current)&&Math.Abs(current.From-.12)<1e-8&&Math.Abs(current.To-.29)<1e-8,"both ends can follow separate parts with independent clearances");
        weld.StartBoundary.ClearanceMm=300;Check(!WeldBounds.TryResolve(weld,raw,null,out _),"crossed/consumed intervals do not generate reversed welds");
        var circle=new ParametricProjection.Curve2{InstanceId=support,SourceKey="circle",Circular=true,X0=0,Y0=0,Radius=100,Start=0,Sweep=2*Math.PI,SourceFrom=0,SourceTo=1};
        var crossing=Line(rib,"rib",0,-200,0,200);
        var curved=new ViewWeldOverlay{InstanceId=support,SourceKey="circle",EndBoundary=new WeldBoundary{Edge=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=rib,SourceKey="rib",Param=.75}}};
        Check(WeldBounds.TryResolve(curved,new[]{circle,crossing},null,out current)&&Math.Abs(current.To-.25)<1e-8,"arc/line limit selects the intersection near the picked point");
        curved.EndBoundary.Edge.Param=.5;
        Check(!WeldBounds.TryResolve(curved,new[]{circle,crossing},null,out _),"equally plausible intersections are unresolved rather than guessed");
        var scene=new AssemblyMark();
        var basePlate=scene.AddPart(new PartDefinition{Name="Опорный лист",Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=1000,Width=200,Thickness=10}},new RigidPlacement());
        var crossRib=scene.AddPart(new PartDefinition{Name="Поперечное ребро",Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=10,Width=200,Thickness=10}},new RigidPlacement{Origin=new Vector3(300,-100,20)});
        var projected=ParametricProjection.BuildStable(scene,new RigidPlacement(),false,true).Curves;
        var sourceSnap=ViewAnnotations.SnapAnchor(ViewLineOverrides.Chain(projected.Where(c=>c.InstanceId==basePlate.Id)),100,0,5);
        var targetSnap=ViewAnnotations.SnapAnchor(ViewLineOverrides.Chain(projected.Where(c=>c.InstanceId==crossRib.Id)),300,0,5);
        var bound=new ViewWeldOverlay{InstanceId=basePlate.Id,SourceKey=sourceSnap.Anchor.SourceKey,From=0,To=1,EndBoundary=new WeldBoundary{Edge=targetSnap.Anchor}};
        Check(WeldBounds.TryResolve(bound,projected,scene,out current)&&Math.Abs(current.To-.3)<1e-6,"boundary resolves actual semantic projected plate edges");
        scene.Instances.Single(i=>i.Id==crossRib.Id).Placement.Origin.X=650;
        projected=ParametricProjection.BuildStable(scene,new RigidPlacement(),false,true).Curves;
        Check(WeldBounds.TryResolve(bound,projected,scene,out current)&&Math.Abs(current.To-.65)<1e-6,"real rebuilt rib projection moves the saved weld endpoint");
        var patch=new WeldCutPatch{WeldId=weld.Id,Root=new Point2(500,300),Points=new List<Point2>{new Point2(500,300),new Point2(506,300),new Point2(500,306)}};
        weld.MinimumSectionSizePaperMm=1.2;
        var display=WeldSections.Display(new[]{patch},new[]{weld},20).Single();
        Check(Math.Abs(display.Points[1].X-524)<1e-8&&display.Points[0].X==500&&display.Points[0].Y==300,"6 mm triangle at 1:20 is displayed as 1.2 paper mm with fixed root");
        Check(patch.Points[1].X==506&&weld.LegMm==6,"physical patch and actual weld leg remain unchanged");
        weld.MinimumSectionSizePaperMm=0;
        Check(WeldSections.Display(new[]{patch},new[]{weld},20,1.2).Single().Points[1].X==506,"per-weld physical mode overrides a node paper minimum");
        weld.MinimumSectionSizePaperMm=null;
        Check(WeldSections.Display(new[]{patch},new[]{weld},10,1.2).Single().Points[1].X==512,"node minimum follows the annotation scale");
        Check(WeldSections.Display(new[]{patch},new[]{weld},2,1.2).Single().Points[1].X==506,"large physical triangles are never reduced");
        var mark=new AssemblyMark{Schema=25,WeldSectionMinimumPaperMm=1.2};mark.Validate();
        Check(Json.Copy(mark).WeldSectionMinimumPaperMm==1.2,"node display setting survives serialization");
        var family=new NodeFamilyTemplate{Schema=3,Name="Привязки шва",Mark=mark,Views=new List<FamilyViewTemplate>{new FamilyViewTemplate{Welds=new List<ViewWeldOverlay>{weld}}}};
        var copy=NodeFamilyLibrary.Instantiate(family,"У-2","Узел");
        Check(copy.Views[0].Welds[0].EndBoundary.Edge.InstanceId==rib&&copy.Mark.WeldSectionMinimumPaperMm==1.2,"family preserves boundary references and paper minimum");
    }
}
