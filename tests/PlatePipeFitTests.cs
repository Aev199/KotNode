using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KotNode.Core;

static class PlatePipeFitTests
{
    static void Check(bool value,string text)
    {
        if(!value)throw new Exception(text);
        Console.WriteLine("PASS plate pipe fit: "+text);
    }

    static bool Near(double a,double b,double tolerance=1e-6)=>Math.Abs(a-b)<tolerance;

    static AssemblyMark Example(bool pipeOnLeft)
    {
        var mark=new AssemblyMark();
        var pipe=mark.AddPart(new PartDefinition{Name="Труба ограждения",Kind=PartKind.Pipe,
            Pipe=new PipeShape{OuterDiameter=300,Thickness=8,Length=1000}},
            new RigidPlacement{Origin=new Vector3(0,0,-500)});
        var side=pipeOnLeft?1:-1;
        var support=mark.AddPart(new PartDefinition{Name="Пояс",Kind=PartKind.RectangularPlate,
            Plate=new RectangularPlateShape{Length=500,Width=300,Thickness=12}},
            new RigidPlacement{Origin=new Vector3(side*400,0,0),
                AxisX=new Vector3(0,1,0),AxisY=new Vector3(0,0,1)});
        var target=mark.AddPart(new PartDefinition{Name="Опорный лист",Kind=PartKind.PolygonPlate,
            PolygonPlate=new PolygonPlateShape{Thickness=12,Outer=new List<Point2>{
                new Point2(0,-80),new Point2(400,-80),new Point2(400,80),new Point2(0,80)}}},
            new RigidPlacement());
        mark.Parameters.Add(new MarkParameter{Name="Diameter",Value=300});
        mark.Bindings.Add(new PartBinding{PartId=pipe.PartId,Property="Pipe.OuterDiameter",Formula="Diameter"});
        mark.PlateFits.Add(new PlateFitRule{TargetInstanceId=target.Id,Bottom="-80",Top="80",
            LeftInstanceId=pipeOnLeft?pipe.Id:support.Id,LeftFace=pipeOnLeft?PlateFace.PipeOutside:PlateFace.Bottom,
            RightInstanceId=pipeOnLeft?support.Id:pipe.Id,RightFace=pipeOnLeft?PlateFace.Bottom:PlateFace.PipeOutside});
        ParametricEngine.Solve(mark);
        return mark;
    }

    static void RejectWithoutChange(AssemblyMark mark,string text)
    {
        var before=Json.Write(mark);
        bool rejected=false;
        try{ParametricEngine.Solve(mark);}catch(InvalidDataException){rejected=true;}
        Check(rejected&&before==Json.Write(mark),text);
    }

    public static void Run()
    {
        const double radius=150,halfWidth=80;
        double chordX=Math.Sqrt(radius*radius-halfWidth*halfWidth);
        double area=400*2*halfWidth-(halfWidth*chordX+radius*radius*Math.Asin(halfWidth/radius));
        foreach(bool pipeOnLeft in new[]{true,false})
        {
            var mark=Example(pipeOnLeft);
            var target=mark.Instances[2];
            var part=mark.Parts[2];
            var plate=part.PolygonPlate;
            var edge=plate.PipeEdge.EdgeIndex;
            var contour=plate.Contour();
            Check(mark.Schema==39&&edge==(pipeOnLeft?3:1)&&Near(plate.NetAreaMm2(),area),
                "both support sides produce the exact circular notch and mass");
            Check(contour.Points.Where((p,i)=>contour.EdgeKeys[i]=="outer:"+edge)
                .All(p=>Near(Math.Sqrt(p.X*p.X+p.Y*p.Y),radius)),
                "every point of the curved side contacts the true tube diameter");
            var projection=ParametricProjection.BuildStable(ViewComposition.Scene(mark,new[]{part.Id}),new RigidPlacement(),false,true);
            string key=projection.Curves.First(c=>c.SourceKey.EndsWith("top:outer:"+edge)).SourceKey;
            var anchor=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=target.Id,SourceKey=key,Param=.5};
            Check(ViewAnnotations.ResolveAnchor(anchor,projection.Curves,null,1,out _,mark:mark)!=null,
                "the generated arc exposes a stable anchor in a model view");

            var saved=new NodeFamilyTemplate{Name="Опорный лист с вырезом",Mark=mark};
            var larger=NodeFamilyLibrary.Instantiate(saved,"B","Труба другого диаметра",
                new Dictionary<string,double>{{"Diameter",360}}).Mark;
            var largerPlate=larger.Parts[2].PolygonPlate;
            var largerView=ParametricProjection.BuildStable(ViewComposition.Scene(larger,new[]{part.Id}),new RigidPlacement(),false,true);
            var moved=ViewAnnotations.ResolveAnchor(anchor,largerView.Curves,null,1,out _,mark:larger);
            Check(moved!=null&&Near(Math.Abs(moved.X),180,.06)&&Near(plate.NetAreaMm2(),area),
                "family override refits the arc and keeps its anchor without altering the original");
            larger.PlateFits.Clear();
            var frozen=Json.Write(largerPlate);
            ParametricEngine.Solve(larger);
            Check(Json.Write(larger.Parts[2].PolygonPlate)==frozen,"removing the rule preserves the resolved arc");
        }
        var m=Example(true);
        m.PlateFits[0].LeftOffset="5";
        ParametricEngine.Solve(m);
        var offsetContour=m.Parts[2].PolygonPlate.Contour();
        Check(Near(offsetContour.Points.Where((p,i)=>offsetContour.EdgeKeys[i]=="outer:3").Max(p=>p.X),155,.06),
            "positive gap increases the setback from the tube");
        m=Example(true);
        m.Instances[1].Placement.AxisY=new Vector3(.25,0,Math.Sqrt(.9375));
        ParametricEngine.Solve(m);
        var beveled=m.Parts[2].PolygonPlate;
        Check(beveled.SideBevel!=null&&Near(beveled.SideBevel.LeftShift,0)&&
            Near(beveled.UpperContour().Bulges.Single(b=>b!=0),beveled.PipeEdge.Bulge),
            "the opposite planar support can bevel without moving the pipe arc");
        m=Example(true);m.Instances[1].Placement.Origin.X=145;
        RejectWithoutChange(m,"support crossing the middle of the arc rejects the rebuild");
        m=Example(true);m.PlateFits[0].Top="151";
        RejectWithoutChange(m,"a plate wider than the pipe chord is rejected");
        m=Example(true);m.PlateFits[0].LeftOffset="-1";
        RejectWithoutChange(m,"negative radial gap is rejected");
        m=Example(true);m.Instances[0].Placement.Origin.Z=2;
        RejectWithoutChange(m,"the tube must span both broad faces");
        m=Example(true);m.Instances[0].Placement.AxisY=new Vector3(0,.8,.6);
        RejectWithoutChange(m,"nonperpendicular pipe is rejected");
    }
}
