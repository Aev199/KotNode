using System;
using System.Collections.Generic;
using System.Linq;
using KotNode.Core;
static class ContourPlacementTests
{
    static void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS contour layout: "+name);}
    internal static void Run()
    {
        var id=Guid.NewGuid();var mark=new AssemblyMark{Schema=34};
        var instance=mark.AddPart(new PartDefinition{Name="Пластина",Kind=PartKind.RectangularPlate,
            Plate=new RectangularPlateShape{Length=600,Width=400,Thickness=12}},new RigidPlacement());id=instance.Id;
        ViewAnchor Edge(double t)=>new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=id,SourceKey="edge",Param=t};
        List<ParametricProjection.Curve2> Curves(double w,double h)=>new List<ParametricProjection.Curve2>{
            new ParametricProjection.Curve2{InstanceId=id,SourceKey="edge",X0=0,Y0=0,X1=w,Y1=0},
            new ParametricProjection.Curve2{InstanceId=id,SourceKey="top",X0=0,Y0=h,X1=w,Y1=h}};
        var curves=Curves(600,400);
        var dim=new ViewDimension{Kind=ViewDimensionKind.Horizontal,AnchorA=Edge(0),AnchorB=Edge(1),OffsetY=600,TextOffsetX=30,TextOffsetY=620};
        List<ResolvedDimension> Resolve(double scale=20)
        {
            var result=ViewAnnotations.ResolveDimensions(new[]{dim},curves,null,scale,out var missing,null,mark);
            Check(missing==0,"measurement anchors remain valid");
            ContourPlacement.ApplyDimensions(result,new[]{dim},curves,mark,Array.Empty<ViewWeldOverlay>(),scale);return result;
        }
        var initial=Resolve().Single();
        Check(initial.LinePoint.Y==600&&initial.TextPoint.Y==620,"adoption preserves current line and manual text position");
        curves=Curves(1000,800);dim=Json.Copy(dim);
        var resized=Resolve().Single();
        Check(resized.LinePoint.X==500&&resized.LinePoint.Y==1000,"growing plate preserves the ten-paper-mm gap and centres the dimension");
        Check(resized.TextPoint.X==530&&resized.TextPoint.Y==1020,"manual dimension text follows its line with the same offset");
        var scaled=Resolve(40).Single();
        Check(scaled.LinePoint.Y==1200&&scaled.TextPoint.Y==1240,"node scale preserves printed contour and text gaps");
        curves=Curves(600,400);Check(Resolve().Single().LinePoint.Y==initial.LinePoint.Y,"shrink restores original gap without drift");
        dim.FixedPlacement=true;curves=Curves(1000,800);
        Check(Resolve().Single().LinePoint.Y==600,"legacy fixed offsets can be retained explicitly");dim.FixedPlacement=false;
        dim.Layout=null;dim.OffsetY=1100;dim.TextPlacement=null;
        Check(Resolve().Single().LinePoint.Y==1100,"moving the line adopts a new gap");
        curves=Curves(1000,1000);Check(Resolve().Single().LinePoint.Y==1300,"new manual gap follows subsequent resizing");
        curves=Curves(600,400);
        var leader=new ViewLeader{Kind=ViewLeaderKind.Note,CustomText="Лист",Target=Edge(0),LandingOffsetX=800,LandingOffsetY=600};
        ResolvedLeader Leader()
        {
            var result=ViewAnnotations.ResolveLeaders(new[]{leader},mark,curves,null,20,out _);
            ContourPlacement.ApplyLeaders(result,curves,mark,Array.Empty<ViewWeldOverlay>(),20);return result.Single();
        }
        Leader();curves=Curves(1000,800);var moved=Leader();
        Check(moved.Landing.X==1200&&moved.Landing.Y==1000&&moved.Tip.X==0&&moved.Tip.Y==0,"leader shelf follows contour while arrow remains bound to its edge");
        var view=Guid.NewGuid();
        var rule=new AnnotationRule{OwnerViewId=view,SourceInstanceId=id,Scope=new AnnotationScope{InstanceId=id},
            Template=new AnnotationTemplate{Dimension=new ViewDimension{Kind=ViewDimensionKind.Horizontal,AnchorA=Edge(0),AnchorB=Edge(1),OffsetY=1000}}};
        var expanded=AnnotationRules.Expand(mark,view,new[]{rule}).Dimensions;
        var rd=ViewAnnotations.ResolveDimensions(expanded,curves,null,20,out _,null,mark);
        ContourPlacement.ApplyDimensions(rd,expanded,curves,mark,Array.Empty<ViewWeldOverlay>(),20);
        rule=Json.Copy(rule);curves=Curves(1000,1000);
        expanded=AnnotationRules.Expand(mark,view,new[]{rule}).Dimensions;
        rd=ViewAnnotations.ResolveDimensions(expanded,curves,null,20,out _,null,mark);
        ContourPlacement.ApplyDimensions(rd,expanded,curves,mark,Array.Empty<ViewWeldOverlay>(),20);
        Check(rd.Single().LinePoint.Y==1200&&rule.Members.Count==1,"rule member placement survives JSON and repeated expansion without member growth");
        var bound=ContourPlacement.Capture(new[]{0.0,0,600,400},new Point2(300,600),20);
        bound.Resolve(new[]{0.0,0,1000,800},20);
        var rebased=bound.Rebase(new Point2(500,1100));
        Check(rebased.Resolve(new[]{0.0,0,1000,1000},20).Y==1300,"grip adjustment uses the last rendered contour before a simultaneous resize");
        var arrayMark=new AssemblyMark{Schema=34};
        var seed=arrayMark.AddPart(new PartDefinition{Name="Ребро",Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=40,Width=50,Thickness=8}},new RigidPlacement());
        arrayMark.PlacementRules.Add(new PlacementRule{Kind=PlacementRuleKind.LinearArray,TargetInstanceId=seed.Id,ExprX="200",ExprY="100",ExprCount="2"});ParametricEngine.Solve(arrayMark);
        var chain=new ViewDimension{Kind=ViewDimensionKind.Horizontal,AnchorA=new ViewAnchor{Kind=ViewAnchorKind.PartExtremum,InstanceId=seed.Id,Axis=0,Sign=1},
            Chain=new ViewDimensionChain{ArrayRuleId=arrayMark.PlacementRules.Single().Id},OffsetY=400};
        List<ResolvedDimension> Chain()
        {
            var raw=ParametricProjection.BuildStable(arrayMark,new RigidPlacement(),false,true).Curves;
            var result=ViewAnnotations.ResolveDimensions(new[]{chain},raw,null,20,out _,null,arrayMark);
            ContourPlacement.ApplyDimensions(result,new[]{chain},raw,arrayMark,Array.Empty<ViewWeldOverlay>(),20);return result;
        }
        double rail=Chain().First().LinePoint.Y;
        arrayMark.PlacementRules.Single().ExprCount="4";ParametricEngine.Solve(arrayMark);
        var resizedChain=Chain();
        Check(resizedChain.Count==3&&resizedChain.All(d=>Math.Abs(d.LinePoint.Y-rail-200)<1e-6),"all chain segments follow the resized array envelope on one common rail");
        var family=new NodeFamilyTemplate{Schema=5,Name="Тест",Mark=mark,Views=new List<FamilyViewTemplate>{new FamilyViewTemplate{Dimensions=new List<ViewDimension>{dim}}}};
        var copy=NodeFamilyLibrary.Instantiate(Json.Copy(family),"NEW","Новое семейство");
        Check(copy.Views[0].Dimensions[0].Layout!=null,"contour layout survives family instantiation");
        foreach(var prefix in new[]{"NA_","NA_PARAM_VIEW_",GeneratedDefinitionNames.DetailSketchPrefix})
            Check(GeneratedDefinitionNames.IsDisposable(prefix+Guid.NewGuid().ToString("N")),"generated geometry is a cleanup candidate");
        foreach(var name in new[]{"NA_VIEW_SHELL_"+Guid.NewGuid().ToString("N"),"NA_VIEW_"+Guid.NewGuid().ToString("N"),"NA_TICK_1","USER_BLOCK","NA_custom","*U12"})
            Check(!GeneratedDefinitionNames.IsDisposable(name),"cleanup preserves "+name.Split('_')[0]);
        Check(GeneratedDefinitionNames.IsDisposable("*D123"),"unused native dimension pictures are cleanup candidates");
    }
}
