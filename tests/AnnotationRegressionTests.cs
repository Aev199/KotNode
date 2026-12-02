using System;
using System.Collections.Generic;
using System.Linq;
using KotNode.Core;

static class AnnotationRegressionTests
{
    static void Check(bool value,string message){if(!value)throw new Exception(message);Console.WriteLine("PASS annotation regression: "+message);}
    public static void Run()
    {
        var mark=new AssemblyMark();
        var pipe=mark.AddPart(new PartDefinition{Name="Подкос",Position="3",IncludeInSpec=true,Kind=PartKind.Pipe,
            Pipe=new PipeShape{OuterDiameter=820,Thickness=8,Length=1500}},new RigidPlacement());
        var raw=ParametricProjection.BuildStable(mark,new RigidPlacement(),true,true).Curves;
        var chains=ViewLineOverrides.Chain(raw);
        var arc=raw.First(c=>c.Circular&&Math.Abs(c.Radius-410)<1e-6);
        var edge=arc.At(.137);
        // A straight crossing edge must not steal the click from a diameter.
        var noise=new CurveChain{InstanceId=Guid.NewGuid(),SourceKey="straight",Segments=new List<ParametricProjection.Curve2>{
            new ParametricProjection.Curve2{InstanceId=Guid.NewGuid(),SourceKey="straight",X0=edge.X-10,Y0=edge.Y,X1=edge.X+10,Y1=edge.Y}}};
        chains.Insert(0,noise);
        var snap=ViewAnnotations.SnapAnchor(chains,edge.X,edge.Y,5,true,true);
        Check(snap!=null&&snap.Anchor.Kind==ViewAnchorKind.CurveCenter&&snap.Anchor.InstanceId==pipe.Id,"click on rim picks circle despite crossing edge");
        var dim=new ViewDimension{Kind=ViewDimensionKind.Diameter,AnchorA=snap.Anchor,OffsetX=650,OffsetY=300};
        var resolved=ViewAnnotations.ResolveDimensions(new[]{dim},raw,null,20,out var unmatched);
        Check(unmatched==0&&Math.Abs(resolved.Single().Radius*2-820)<1e-6,"diameter reads real pipe geometry");
        var point=ViewAnnotations.SnapAnchor(ViewLineOverrides.Chain(raw),edge.X,edge.Y,5);
        var bad=Json.Copy(dim);bad.AnchorA=point.Anchor;
        Check(ViewAnnotations.ResolveDimensions(new[]{bad},raw,null,20,out unmatched).Count==0&&unmatched==1,"ordinary edge anchor cannot create a fake diameter");
        var facets=new List<ParametricProjection.Curve2>();
        for(int i=0;i<12;i++)
        {
            double a=(10+i*4)*Math.PI/180,b=(14+i*4)*Math.PI/180;
            facets.Add(new ParametricProjection.Curve2{InstanceId=pipe.Id,SourceKey="facet-circle",X0=50+410*Math.Cos(a),Y0=70+410*Math.Sin(a),
                X1=50+410*Math.Cos(b),Y1=70+410*Math.Sin(b),SourceFrom=i/12.0,SourceTo=(i+1)/12.0});
        }
        Check(ViewAnnotations.TryLoopCenterAndRadius(facets,out var center,out var radius)&&Math.Abs(center.X-50)<1e-5&&Math.Abs(center.Y-70)<1e-5&&Math.Abs(radius-410)<1e-5,
            "fragmented faceted rim reconstructs true center instead of arc bounding box");
        var split=new List<ParametricProjection.Curve2>();
        foreach(var c in facets)
        {
            var mid=c.At(.237);
            split.Add(new ParametricProjection.Curve2{X0=c.X0,Y0=c.Y0,X1=mid.X,Y1=mid.Y});
            split.Add(new ParametricProjection.Curve2{X0=mid.X,Y0=mid.Y,X1=c.X1,Y1=c.Y1});
        }
        Check(ViewAnnotations.TryLoopCenterAndRadius(split,out center,out radius)&&Math.Abs(radius-410)<1e-5,
            "HLR intersection points inside chords do not distort the reconstructed diameter");
        foreach(var c in facets){c.Y0*=.7;c.Y1*=.7;}
        Check(!ViewAnnotations.TryLoopCenterAndRadius(facets,out _,out _),"elliptical oblique projection is not accepted as a circle");
        var note=new ViewLeader{Kind=ViewLeaderKind.Note,Target=point.Anchor};
        Check(ViewAnnotations.FormatLeaderText(note,mark,null)=="Подкос из трубы Ø820×8","pipe description includes dimensions automatically");
        var pos=new ViewLeader{Kind=ViewLeaderKind.Position,Target=point.Anchor};
        Check(ViewAnnotations.FormatLeaderText(pos,mark,null)=="3","position prints bare part number");
        mark.Parts[0].IncludeInSpec=false;
        Check(ViewAnnotations.FormatLeaderText(pos,mark,null)=="Подкос из трубы Ø820×8","non-scheduled pipe defaults to live description rather than bare name");
        mark.Parts[0].IncludeInSpec=true;
        var weld=new ViewWeldOverlay{InstanceId=pipe.Id,SourceKey=arc.SourceKey,LegMm=8};
        WeldCatalog.Register(mark,weld);
        var arrow=Json.Copy(point.Anchor);arrow.WeldId=weld.Id;
        var leader=new ViewLeader{Kind=ViewLeaderKind.Weld,FullWeldLabel=true,Target=arrow,LandingOffsetX=300,LandingOffsetY=200};
        var effective=new[]{WeldCatalog.Effective(mark,weld)};
        var leaders=ViewAnnotations.ResolveLeaders(new[]{leader},mark,raw,effective,20,out unmatched);
        Check(unmatched==0&&leaders.Single().Text=="Т3-Рш-◺8\\PГОСТ 5264-80*","weld has type and live leg above standard line");
        Check(Math.Abs(leaders[0].Tip.X-point.Point.X)<1e-6&&Math.Abs(leaders[0].Tip.Y-point.Point.Y)<1e-6,"weld arrow uses selected edge location instead of weld midpoint");
        var saved=Json.Copy(leader);WeldCatalog.Set(mark,weld.DefinitionId,12,ViewWeldStyle.Site);
        Check(ViewAnnotations.FormatLeaderText(saved,mark,new[]{WeldCatalog.Effective(mark,weld)}).Contains("◺12"),"serialized edge anchor retains independent live weld identity");
        mark.Parts[0].Pipe.OuterDiameter=1020;mark.Parts[0].Pipe.Thickness=10;
        Check(ViewAnnotations.FormatLeaderText(note,mark,null)=="Подкос из трубы Ø1020×10","description updates after pipe resize");
        note.CustomText="Особая подпись";
        Check(ViewAnnotations.FormatLeaderText(note,mark,null)=="Особая подпись","explicit note is preserved");
        var family=new NodeFamilyTemplate{Name="Annotations",Mark=mark,Views=new List<FamilyViewTemplate>{new FamilyViewTemplate{
            IncludedPartIds=new List<Guid>{pipe.PartId},Leaders=new List<ViewLeader>{saved,note},Dimensions=new List<ViewDimension>{dim}}}};
        var loaded=NodeFamilyLibrary.Instantiate(Json.Copy(family),"У-02","Копия");
        Check(loaded.Views.Single().IncludedPartIds.Single()==pipe.PartId&&loaded.Views[0].Leaders[0].Target.WeldId==weld.Id&&loaded.Views[0].Leaders[0].FullWeldLabel,
            "family retains composition, weld reference and leader layout settings");
    }
}
