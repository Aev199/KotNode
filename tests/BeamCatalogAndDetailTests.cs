using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KotNode.Core;

static class BeamCatalogAndDetailTests
{
    static void Check(bool value,string text){if(!value)throw new Exception(text);Console.WriteLine("PASS catalog/details: "+text);}
    static bool Near(double a,double b,double tolerance=1e-6)=>Math.Abs(a-b)<tolerance;
    public static void Run()
    {
        var profiles=BeamCatalog.Profiles();Check(profiles.Count==355&&profiles.Distinct().Count()==355,"complete table has 355 unique profiles");
        foreach(string profile in profiles)
        {
            var beam=BeamCatalog.Create(profile,1000);beam.Validate();
            Check(BeamSection.Contour(beam).AreaMm2>0&&Math.Abs(beam.CatalogMassKgPerM.Value-beam.CatalogAreaMm2.Value*.00785)<Math.Max(.15,beam.CatalogMassKgPerM.Value*.01),profile+" valid section and nominal area/mass units");
        }
        var b=BeamCatalog.Create("55Б1",1000);Check(Near(b.Height,543)&&Near(b.Width,220)&&Near(b.CatalogMassKgPerM.Value,89),"55Б1 nominal dimensions and mass");
        b=BeamCatalog.Create("50Б1",1000);Check(Near(b.Height,492)&&Near(b.CatalogAreaMm2.Value,9238)&&Near(b.CatalogMassKgPerM.Value,72.5),"50Б1 nominal dimensions and mass");
        foreach(var name in profiles.Where(p=>p.EndsWith("У")))
        {
            var beam=BeamCatalog.Create(name,1000);Check(Near(beam.FlangeSlope,.087)&&BeamSection.FlangeAt(beam,beam.WebThickness/2)>BeamSection.FlangeAt(beam,beam.Width/2),name+" has physical tapered flanges");
            var m=new AssemblyMark();var part=new PartDefinition{Name="Балка",Position="1",Kind=PartKind.IBeam,IBeam=beam};m.AddPart(part,new RigidPlacement());
            var view=ParametricProjection.BuildStable(m,new RigidPlacement{Origin=new Vector3(0,0,500)},true,true);
            Check(m.Schema==36&&view.Sections.Count>0&&view.Curves.Any(c=>c.SourceKey.Contains("fillet:")),name+" root fillets and closed section project");
            foreach(var f in new[]{PlateFace.BeamUpperInnerPositive,PlateFace.BeamUpperInnerNegative,PlateFace.BeamLowerInnerPositive,PlateFace.BeamLowerInnerNegative})
            {
                var plane=EndPlaneLinks.FacePlane(part,f);plane.Validate();double x=f==PlateFace.BeamUpperInnerPositive||f==PlateFace.BeamLowerInnerPositive?beam.Width/3:-beam.Width/3;
                bool upper=f==PlateFace.BeamUpperInnerPositive||f==PlateFace.BeamUpperInnerNegative;
                double y=(upper?1:-1)*(beam.Height/2-BeamSection.FlangeAt(beam,x));
                var n=plane.AxisX.Cross(plane.AxisY);Check(Near(n.Dot(new Vector3(x-plane.Origin.X,y-plane.Origin.Y,0)),0),name+" semantic support follows real sloping wing");
            }
            part.FlangeNotches.Add(new BeamFlangeNotch{Wing=BeamWing.UpperPositive,Length=100,Offset=100,Width=10});m.Parts[0]=part;
            Check(ParametricProjection.BuildStable(m,new RigidPlacement{Origin=new Vector3(0,0,150)},true,true).Sections.Count>0,name+" tapered wing supports local notch");
        }
        var mark=new AssemblyMark();var p=new PartDefinition{Name="Ребро",Position="7",IncludeInSpec=true,Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=500,Width=200,Thickness=8}};
        var inst=mark.AddPart(p,new RigidPlacement{Origin=new Vector3(100,200,300)});mark.CopyInstances(inst.Id,new[]{new Vector3(2000,0,0),new Vector3(3000,0,0)});
        var normal=ViewComposition.Scene(mark,new[]{p.Id});var detail=ViewComposition.Scene(mark,new[]{p.Id},true);
        Check(normal.Instances.Count==3&&detail.Instances.Count==1&&detail.Instances[0].Id==inst.Id,"detail displays one representative while ordinary view retains all copies");
        var dims=PartDetailLayout.OverallDimensions(inst.Id);foreach(var dim in dims)ViewAnnotations.ValidateDimension(dim);
        var curves=ParametricProjection.BuildStable(detail,inst.Placement,false,true).Curves;
        var resolved=ViewAnnotations.ResolveDimensions(dims,curves,null,20,out var missing,null,mark);
        ContourPlacement.ApplyDimensions(resolved,dims,curves,mark,Array.Empty<ViewWeldOverlay>(),20);
        Check(missing==0&&resolved.Count==2&&Near(resolved[0].LinePoint.Y,-160)&&Near(resolved[1].LinePoint.X,-160),"overall dimensions keep eight paper millimeters outside contour");
        mark.Parts[0].Plate.Width=400;detail=ViewComposition.Scene(mark,new[]{p.Id},true);curves=ParametricProjection.BuildStable(detail,inst.Placement,false,true).Curves;
        resolved=ViewAnnotations.ResolveDimensions(dims,curves,null,20,out missing,null,mark);
        ContourPlacement.ApplyDimensions(resolved,dims,curves,mark,Array.Empty<ViewWeldOverlay>(),20);
        Check(missing==0&&Near(Math.Abs(resolved[1].B.Y-resolved[1].A.Y),400)&&Near(resolved[0].LinePoint.Y,-160),"detail dimensions resize with part while retaining paper gap");
        mark.Parts[0].Plate.Width=200;
        var cells=PartDetailLayout.Build(mark,2000,100);Check(cells.Count==1&&Near(cells[0].X,100)&&Near(cells[0].Y,-300),"one position produces one correctly padded sketch");
        mark.AddPart(new PartDefinition{Name="Лист",Position="8",IncludeInSpec=true,Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=600,Width=300,Thickness=10}},new RigidPlacement());
        cells=PartDetailLayout.Build(mark,1000,100);Check(cells.Count==2&&cells[1].Y<cells[0].Y&&Near(cells[1].X,100),"layout wraps rows without overlapping extents");
        var removed=Json.Copy(mark);removed.RemoveMissingInstances(removed.Instances.Where(i=>i.PartId!=p.Id).Select(i=>i.Id).ToList());
        Check(ViewComposition.Scene(removed,new[]{p.Id},true).Instances.Count==0,"retired detail becomes empty rather than blocking node rebuild");
        var family=new NodeFamilyTemplate{Schema=6,Name="Эскиз",Mark=mark,Views=new List<FamilyViewTemplate>{new FamilyViewTemplate{Name="Поз.7",SinglePartDetail=true,IncludedPartIds=new List<Guid>{p.Id}}}};
        var restored=NodeFamilyLibrary.Instantiate(Json.Read<NodeFamilyTemplate>(Json.Write(family)),"A","A");
        Check(restored.Views[0].SinglePartDetail&&ViewComposition.Scene(restored.Mark,restored.Views[0].IncludedPartIds,true).Instances.Count==1,"single-part detail survives family save and insertion");
        var drilled=new PartDefinition{Name="Лист с отверстиями",Kind=PartKind.PolygonPlate,
            PolygonPlate=new PolygonPlateShape{Thickness=12,Outer=new List<Point2>{
                new Point2(0,0),new Point2(300,0),new Point2(300,200),new Point2(0,200)},
                RoundHoles=new List<RoundHole>{new RoundHole{Center=new Point2(60,80),Radius=10}}}};
        var drillMark=new AssemblyMark();
        var drill=drillMark.AddPart(drilled,new RigidPlacement());
        var holeDims=PartDetailLayout.HoleDimensions(drilled,drill.Id);
        foreach(var dim in holeDims)ViewAnnotations.ValidateDimension(dim);
        var holeCurves=ParametricProjection.BuildStable(drillMark,new RigidPlacement()).Curves;
        var holes=ViewAnnotations.ResolveDimensions(holeDims,holeCurves,null,20,out missing,null,drillMark);
        Check(missing==0&&holes.Count==2&&Near(Math.Abs(holes[0].A.X-holes[0].B.X),60)&&
            Near(Math.Abs(holes[1].A.Y-holes[1].B.Y),80),"hole dimensions resolve from actual plate bounds to the circular center");
        drillMark.Parts[0].PolygonPlate.RoundHoles[0].Center=new Point2(90,110);
        holeCurves=ParametricProjection.BuildStable(drillMark,new RigidPlacement()).Curves;
        holes=ViewAnnotations.ResolveDimensions(Json.Copy(holeDims),holeCurves,null,20,out missing,null,drillMark);
        Check(missing==0&&Near(Math.Abs(holes[0].A.X-holes[0].B.X),90)&&
            Near(Math.Abs(holes[1].A.Y-holes[1].B.Y),110),"stored hole anchors follow moved centers after geometry rebuild");
        SketchOrdinates();
    }

    static void SketchOrdinates()
    {
        var part=new PartDefinition{Name="Лист с вырезом",Kind=PartKind.PolygonPlate,
            PolygonPlate=new PolygonPlateShape{Thickness=12,Outer=new List<Point2>{
                new Point2(-40,20),new Point2(260,20),new Point2(260,220),new Point2(170,220),
                new Point2(150,176),new Point2(100,180),new Point2(85,220),new Point2(-40,220)},
                Holes=new List<List<Point2>>{new List<Point2>{new Point2(20,50),new Point2(39,83),new Point2(11,90)},
                    new List<Point2>{new Point2(70,50),new Point2(80,50),new Point2(80,65),new Point2(70,65)}}}};
        part.Validate();
        var labels=PartDetailLayout.SketchOrdinates(part);
        double[] Axis(bool x)=>labels.Where(o=>o.AlongX==x).Select(o=>o.Value).ToArray();
        Check(Axis(true).SequenceEqual(new[]{0d,51,60,79,110,120,125,140,190,210,300})&&
            Axis(false).SequenceEqual(new[]{0d,30,45,63,70,156,160,200}),
            "coordinates locate the sloped notch and polygon openings from a nonzero plate datum and deduplicate shared ordinates");
        Check(labels.All(o=>o.AlongX?Near(o.Bend.X,o.Feature.X)&&o.End.Y<20:Near(o.Bend.Y,o.Feature.Y)&&o.End.X<-40)&&
            labels.GroupBy(o=>o.AlongX).All(g=>g.Zip(g.Skip(1),(a,b)=>g.Key?b.End.X-a.End.X:b.End.Y-a.End.Y)
                .All(gap=>gap>=1.39*labels[0].TextHeight)),
            "leaders stay attached to the cut vertices while neighboring labels have room");
        part.PolygonPlate.Outer.Reverse();
        foreach(var point in part.PolygonPlate.Outer.Concat(part.PolygonPlate.Holes.SelectMany(h=>h)))
        {
            point.X+=1000;point.Y-=900;
        }
        var moved=PartDetailLayout.SketchOrdinates(part);
        Check(moved.Zip(labels,(a,b)=>a.Value==b.Value&&Near(a.Feature.X,b.Feature.X+1000)&&Near(a.Feature.Y,b.Feature.Y-900)).All(x=>x)
            &&moved.Count==labels.Count,"translation and winding do not affect relative coordinates or witness selection");

        part.PolygonPlate=new PolygonPlateShape{Thickness=12,Outer=new List<Point2>{
            new Point2(0,0),new Point2(300,0),new Point2(300,100),new Point2(0,100)}};
        Check(PartDetailLayout.SketchOrdinates(part).Count==0,"plain rectangular outline retains the compact sketch");
        part.PolygonPlate.PipeEdge=new PlatePipeEdge{EdgeIndex=1,Bulge=-.25,StretchX=1.6};
        Check(PartDetailLayout.SketchOrdinates(part).Any(o=>o.AlongX&&o.Value==280&&Near(o.Feature.Y,50)),
            "the elliptical pipe cut uses its exact projected depth instead of sampled vertices");
        part.PolygonPlate.PipeEdge=null;
        part.PolygonPlate.Corners.Add(new PlateCorner{VertexIndex=0,Size=20,Kind=PlateCornerKind.Fillet});
        Check(PartDetailLayout.SketchOrdinates(part).Count(o=>o.Value==20)==2,
            "rounded corner tangent locations are represented on both axes");
    }
}
