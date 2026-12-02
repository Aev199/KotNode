using System;
using System.Collections.Generic;
using System.Linq;
using KotNode.Core;

static class AnnotationLifecycleTests
{
    static void Check(bool condition,string message)
    {if(!condition)throw new Exception(message);Console.WriteLine("PASS annotation lifecycle: "+message);}
    static ViewAnchor Anchor(Guid id,string edge="edge",double t=.5)
        =>new ViewAnchor{InstanceId=id,SourceKey=edge,Param=t};
    static List<ParametricProjection.Curve2> Curves(AssemblyMark mark)
        =>mark.Instances.Where(i=>ArrayExclusions.IsActive(mark,i.Id)).Select((i,n)=>
            new ParametricProjection.Curve2{InstanceId=i.Id,SourceKey="edge",SourceFrom=0,SourceTo=1,X0=n*100,Y0=0,X1=n*100+40,Y1=0}).ToList();

    public static void Run()
    {
        foreach(bool pipe in new[]{false,true})
        {
            var mark=new AssemblyMark();
            var support=mark.AddPart(new PartDefinition{Name="Опора",Kind=PartKind.RectangularPlate,
                Plate=new RectangularPlateShape{Length=1500,Width=1500,Thickness=20}},new RigidPlacement());
            var part=pipe?new PartDefinition{Name="Анкер",Kind=PartKind.Pipe,Pipe=new PipeShape{OuterDiameter=20,Thickness=2,Length=500}}
                :new PartDefinition{Name="Ребро",Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=100,Width=80,Thickness=8}};
            var seed=mark.AddPart(part,new RigidPlacement());
            mark.PlacementRules.Add(new PlacementRule{Kind=PlacementRuleKind.RectangularArray,TargetInstanceId=seed.Id,ExprX="100",ExprY="100",ExprCount="10",ExprCountY="10"});
            ParametricEngine.Solve(mark);
            var rule=mark.PlacementRules.Last();var original=ArrayAnchors.Cells(rule);
            var view=new FamilyViewTemplate();
            foreach(var id in original)
            {
                view.Dimensions.Add(new ViewDimension{AnchorA=Anchor(id),AnchorB=Anchor(support.Id),OffsetY=77,TextOffsetX=12,TextOffsetY=13,TextOverride="ручной"});
                view.Welds.Add(new ViewWeldOverlay{InstanceId=id,SourceKey="edge"});
                view.Axes.Add(new ViewAxisMark{Center=Anchor(id)});
                view.SectionCallouts.Add(new ViewSectionCallout{Start=Anchor(id,t:0),End=Anchor(id,t:1)});
                view.LineOverrides.Add(new ViewLineOverride{InstanceId=id,SourceKey="edge",Mode=ViewLineMode.Hidden});
                view.Leaders.Add(new ViewLeader{Kind=ViewLeaderKind.Note,CustomText="Элемент",Target=Anchor(id),LandingOffsetX=33});
            }
            var weldLeader=new ViewLeader{Kind=ViewLeaderKind.Weld,Target=new ViewAnchor{Kind=ViewAnchorKind.WeldMidpoint,WeldId=view.Welds.Last().Id}};
            view.Leaders.Add(weldLeader);
            var family=new NodeFamilyTemplate{Schema=3,Name="Сетка",Mark=mark,Views=new List<FamilyViewTemplate>{view}};
            string journal=Json.Write(view);
            foreach(var size in new[]{new[]{10,10},new[]{2,3},new[]{1,1},new[]{7,2},new[]{10,10}})
            {
                mark.PlacementRules.Last().ExprCount=size[0].ToString();mark.PlacementRules.Last().ExprCountY=size[1].ToString();
                ParametricEngine.Solve(mark);
                family=Json.Copy(family);mark=family.Mark;view=family.Views.Single();
                var raw=Curves(mark);int count=size[0]*size[1];
                Check(ViewAnnotations.ResolveDimensions(view.Dimensions,raw,view.Welds,20,out var missing,null,mark).Count==count&&missing==0,"dimensions sleep without loss at "+size[0]+"x"+size[1]);
                Check(ViewWelds.Build(raw,view.Welds,20,out missing,mark).Count>0&&missing==0,"dormant welds are not broken welds");
                Check(ViewAnnotations.ResolveLeaders(view.Leaders,mark,raw,view.Welds,20,out missing).Count==count+(count==100?1:0)&&missing==0,"part and weld leaders share lifecycle");
                Check(ViewAnnotations.BuildAxes(view.Axes,raw,20,out missing,mark).Count==count*2&&missing==0,"axes sleep with their cells");
                Check(ViewAnnotations.BuildSectionCallouts(view.SectionCallouts,raw,null,20,out missing,mark).Labels.Count==count*2&&missing==0,"section marks sleep with their cells");
                ViewLineOverrides.Apply(raw,view.LineOverrides,true,out missing,mark);
                Check(missing==0&&Json.Write(view)==journal,"line overrides and all manual settings survive serialization unchanged");
            }
            Check(ArrayAnchors.Cells(mark.PlacementRules.Last()).SequenceEqual(original),"10x10 identities restore for "+part.Name);
            // Exclusion preserves a cell identity and must behave like shrinking.
            ArrayExclusions.Set(mark,original.Last(),true);
            var lifecycle=new AnnotationLifecycle(mark,view.Welds);
            Check(lifecycle.Anchor(Anchor(original.Last()))==AnnotationReferenceState.Dormant,"excluded instance is dormant");
            var rawExcluded=Curves(mark);
            ViewAnnotations.ResolveLeaders(view.Leaders,mark,rawExcluded,view.Welds,20,out var lost);
            Check(lost==0,"excluded weld and its leader do not produce errors");
            ArrayExclusions.Set(mark,original.Last(),false);
            // A live part with a missing edge remains a real diagnostic.
            var damaged=Curves(mark);damaged.RemoveAll(c=>c.InstanceId==original.Last());
            ViewAnnotations.ResolveDimensions(view.Dimensions,damaged,view.Welds,20,out lost,null,mark);
            Check(lost==1,"missing geometry of a live cell remains lost");
            var restored=NodeFamilyLibrary.Instantiate(family,"У-2","Копия");
            var restoredView=restored.Views.Single();
            Check(restored.Mark.Id!=mark.Id&&restoredView.Id!=view.Id&&
                restoredView.Dimensions.Select(d=>d.Id).SequenceEqual(view.Dimensions.Select(d=>d.Id))&&
                ViewAnnotations.ResolveDimensions(restoredView.Dimensions,Curves(restored.Mark),restoredView.Welds,20,out lost,null,restored.Mark).Count==100&&lost==0,
                "new family instance restores all dimension bindings with independent node and view IDs");

            mark.PlacementRules.Last().ExprCount="2";mark.PlacementRules.Last().ExprCountY="3";ParametricEngine.Solve(mark);
            var role=ArrayAnchors.Bind(Anchor(original.Last()),mark.PlacementRules.Last(),ArrayAnchorRole.Last,ArrayAnchorRole.Last,9,9);
            role.Kind=ViewAnchorKind.EdgeMidline;role.Secondary=Anchor(original.Last(),"other");
            lifecycle=new AnnotationLifecycle(mark);
            Check(lifecycle.Anchor(role)==AnnotationReferenceState.Active,"last-cell role follows both edges even when original instance is dormant");
            role.ColumnRole=ArrayAnchorRole.Cell;role.RowRole=ArrayAnchorRole.Cell;
            Check(lifecycle.Anchor(role)==AnnotationReferenceState.Dormant,"out-of-range midline role sleeps with both dependencies");
            var dead=Anchor(original.Last());
            Check(lifecycle.Anchor(dead)==AnnotationReferenceState.Dormant,"removed cell retains its reference");
            mark.PlacementRules.Clear();
            Check(new AnnotationLifecycle(mark).Anchor(dead)==AnnotationReferenceState.Lost&&new AnnotationLifecycle(mark).Anchor(role)==AnnotationReferenceState.Lost,"deleting the array loses its dormant cells and roles");
        }

        var m=new AssemblyMark();var p=m.AddPart(new PartDefinition{Name="Ребро",Kind=PartKind.RectangularPlate,
            Plate=new RectangularPlateShape{Length=40,Width=40,Thickness=8}},new RigidPlacement());
        m.PlacementRules.Add(new PlacementRule{Kind=PlacementRuleKind.LinearArray,TargetInstanceId=p.Id,ExprCount="2",ExprX="100"});ParametricEngine.Solve(m);
        var r=m.PlacementRules.Last();var ids=ArrayAnchors.Cells(r);var stale=Curves(m);
        foreach(var id in ids)ArrayExclusions.Set(m,id,true);
        var chain=new ViewDimension{AnchorA=Anchor(p.Id),Chain=new ViewDimensionChain{ArrayRuleId=r.Id}};
        Check(ViewAnnotations.ResolveDimensions(new[]{chain},stale,null,20,out var unmatched,null,m).Count==0&&unmatched==0,"fully excluded chain stays dormant even with stale curves");
        var comb=new ViewLeader{Kind=ViewLeaderKind.Note,CustomText="Ребра",Target=Anchor(p.Id),TargetArrayId=r.Id};
        Check(ViewAnnotations.ResolveLeaders(new[]{comb},m,stale,null,20,out unmatched).Count==0&&unmatched==0,"fully excluded comb stays dormant");
        var section=new ViewWeldOverlay{SectionOnly=true,InstanceId=p.Id,SourceKey="edge",SectionAnchor=Anchor(p.Id)};
        Check(WeldSections.BuildLocal(stale,new[]{section},out unmatched,m).Count==0&&unmatched==0,"section weld cannot draw on an excluded instance using stale curves");
        var endBreak=new ViewBreak{A=Anchor(p.Id,t:0),B=Anchor(p.Id,t:1)};
        Check(ViewBreaks.Build(endBreak,stale,m).Count==0,"pipe break sleeps with its source");
        ArrayExclusions.Set(m,p.Id,false);
        Check(WeldSections.BuildLocal(Curves(m),new[]{section},out unmatched,m).Count>0&&unmatched==0,"section weld restores with its cell");
        Check(ViewBreaks.Build(endBreak,Curves(m),m).Count>0,"pipe break restores with its source");
        var bounded=new ViewWeldOverlay{InstanceId=p.Id,SourceKey="edge",StartBoundary=new WeldBoundary{Edge=Anchor(ids.Last())}};
        var boundedLeader=new ViewLeader{Kind=ViewLeaderKind.Weld,Target=new ViewAnchor{Kind=ViewAnchorKind.WeldMidpoint,WeldId=bounded.Id}};
        Check(new AnnotationLifecycle(m,new[]{bounded}).Anchor(boundedLeader.Target)==AnnotationReferenceState.Dormant,"weld on a fixed support sleeps when its boundary rib is excluded");
        Check(ViewAnnotations.ResolveLeaders(new[]{boundedLeader},m,Curves(m),new[]{bounded},20,out unmatched).Count==0&&unmatched==0,"boundary-dependent weld leader sleeps without a missing-weld error");
        var broken=Anchor(Guid.NewGuid());
        var mixed=new ViewDimension{AnchorA=Anchor(ids.Last()),AnchorB=broken};
        Check(new AnnotationLifecycle(m).Dimension(mixed)==AnnotationReferenceState.Lost,"lost reference takes priority over another dormant dependency");
        m.Instances.RemoveAll(i=>i.Id==p.Id);
        Check(new AnnotationLifecycle(m).Anchor(Anchor(p.Id))==AnnotationReferenceState.Lost,"deleted standalone source is lost rather than dormant");
        var deletedRole=ArrayAnchors.Bind(Anchor(p.Id),r,ArrayAnchorRole.First,ArrayAnchorRole.First,0,0);
        Check(new AnnotationLifecycle(m).Anchor(deletedRole)==AnnotationReferenceState.Lost,"role of an existing slot with a deleted instance is lost");
    }
}
