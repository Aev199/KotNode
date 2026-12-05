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

    static void WeldFollowsPipeFit(bool pipeOnLeft)
    {
        var mark=Example(pipeOnLeft);
        var pipe=mark.Instances[0];
        var plate=mark.Instances[2];
        var top=ModelWelds.Contact(mark,pipe.Id,plate.Id,true);
        var bottom=ModelWelds.Contact(mark,pipe.Id,plate.Id,false);
        Check(top.Count>1&&top.Count==bottom.Count&&top.All(s=>s.FaceKey==ModelWelds.PipeFitFaceKey),
            "discovery groups the fitted arc as one selectable path on each face");
        Check(top.All(s=>Near(s.A.Z,12)&&Near(s.PlateNormal.Z,1))&&
            bottom.All(s=>Near(s.A.Z,0)&&Near(s.PlateNormal.Z,-1)),
            "top and bottom paths lie on their respective plate surfaces");
        Check(top.All(s=>Near(Math.Sqrt(s.A.X*s.A.X+s.A.Y*s.A.Y),150)&&
            Near(s.AlongPlateA.X*s.A.X+s.AlongPlateA.Y*s.A.Y,150))&&
            Near(top.First().SourceFrom.Value,0)&&Near(top.Last().SourceTo.Value,1),
            "all path stations lie at the actual radius and carry outward directions");
        var rails=top.Select(s=>ModelWelds.DisplayStripes(s,6).ToList()).ToList();
        Check(Enumerable.Range(1,rails.Count-1).All(i=>rails[i].Zip(rails[i-1],(a,b)=>
            Near(a.Item1.X,b.Item2.X)&&Near(a.Item1.Y,b.Item2.Y)&&Near(a.Item1.Z,b.Item2.Z)).All(x=>x)),
            "3D rails remain continuous across arc segments");

        var rootId=Guid.NewGuid();
        var view=new RigidPlacement();
        var picture=new ViewWeldOverlay{InstanceId=pipe.Id,SourceKey=ModelWelds.Source(rootId),
            Style=ViewWeldStyle.Site,LegMm=6};
        var visible=ModelWelds.CreateVisibility(mark,view,false);
        var projected=ModelWelds.Project(top,view,false,pipe.Id,rootId,visible).ToList();
        var strokes=ViewWelds.Build(projected,new[]{picture},20,out var unmatched);
        Check(projected.All(c=>!c.Hidden)&&strokes.Count>0&&unmatched==0,"top view draws continuous visible weld symbols");
        var underside=ModelWelds.Project(bottom,view,false,pipe.Id,rootId,visible).ToList();
        Check(underside.All(c=>c.Hidden),"plate hides the underside weld in the top view");
        var section=new RigidPlacement{AxisX=new Vector3(1,0,0),AxisY=new Vector3(0,0,1)};
        var patch=WeldSections.ModelSection(top,section,picture).Single();
        Check(Near(Math.Abs(patch.Root.X),150,.05)&&Near(patch.Root.Y,12)&&
            Near(patch.Points.Max(p=>p.Y),18,.05),"section shows one weld profile at the pipe radius");

        var spec=new WeldDefinition{LegMm=6};
        mark.Schema=40;
        mark.WeldDefinitions.Add(spec);
        var rule=new WeldConnectionRule{Id=rootId,SourcePrimaryId=pipe.Id,SourceSecondaryId=plate.Id,
            FixedSecondaryId=plate.Id,DefinitionId=spec.Id,PrimaryScope=new AnnotationScope{InstanceId=pipe.Id},
            ModelPath=new ModelWeldPath{Top=true,FaceKey=ModelWelds.PipeFitFaceKey}};
        mark.WeldConnectionRules.Add(rule);
        var initial=WeldConnections.Resolve(mark,rule).Single();
        var smaller=NodeFamilyLibrary.Instantiate(new NodeFamilyTemplate{Schema=5,Name="Подгонка со швом",Mark=mark},
            "N2","Другой диаметр",new Dictionary<string,double>{{"Diameter",250}}).Mark;
        var templateWeld=WeldConnections.Resolve(smaller,smaller.WeldConnectionRules.Single()).Single();
        Check(templateWeld.State==AnnotationReferenceState.Active&&
            Near(Math.Sqrt(templateWeld.Path[0].A.X*templateWeld.Path[0].A.X+templateWeld.Path[0].A.Y*templateWeld.Path[0].A.Y),125),
            "family insertion retains weld rule and rebuilds for new diameter");

        var fit=mark.PlateFits[0];
        if(pipeOnLeft)fit.LeftOffset="5";else fit.RightOffset="5";
        ParametricEngine.Solve(mark);
        var open=WeldConnections.Resolve(mark,mark.WeldConnectionRules.Single()).Single();
        Check(open.Id==initial.Id&&open.State==AnnotationReferenceState.Dormant&&open.Path.Count==0&&
            ModelWelds.Contact(mark,pipe.Id,plate.Id,true).Count==0,"positive clearance makes the rule dormant");
        fit=mark.PlateFits[0];
        if(pipeOnLeft)fit.LeftOffset="0";else fit.RightOffset="0";
        ParametricEngine.Solve(mark);
        var closed=WeldConnections.Resolve(mark,mark.WeldConnectionRules.Single()).Single();
        Check(closed.Id==initial.Id&&closed.State==AnnotationReferenceState.Active,"closing the gap restores the same weld");
        mark.Instances[0].Placement.Origin.Z=12-mark.Parts[0].Pipe.Length;
        ParametricEngine.Solve(mark);
        Check(ModelWelds.Contact(mark,pipe.Id,plate.Id,true).Count==0&&
            ModelWelds.Contact(mark,pipe.Id,plate.Id,false).Count>0,"flush pipe end disables only the unavailable side");
        mark.PlateFits.Clear();
        Check(WeldConnections.Resolve(mark,mark.WeldConnectionRules.Single()).Single().State==AnnotationReferenceState.Lost,
            "clearing the fitting rule removes the associative contact");
        mark.Schema=39;
        bool oldSchemaRejected=false;
        try{mark.Validate();}catch(InvalidDataException){oldSchemaRejected=true;}
        Check(oldSchemaRejected,"older model schema cannot silently drop the fitted weld");
    }

    public static void Run()
    {
        WeldFollowsPipeFit(true);
        WeldFollowsPipeFit(false);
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
        m=Example(true);m.Instances[0].Placement.AxisY=new Vector3(.6,0,.8);
        RejectWithoutChange(m,"pipe tilt outside local XZ is rejected");
        foreach(bool left in new[]{true,false})
        {
            m=Example(left);
            var pipe=m.Instances[0];
            // Pipe axis is (.6,0,.8), centered at Z=0 in the plate.
            pipe.Placement.AxisX=new Vector3(.8,0,-.6);
            pipe.Placement.Origin=new Vector3(-300,0,-400);
            ParametricEngine.Solve(m);
            var plate=m.Parts[2].PolygonPlate;
            Check(m.Schema==47&&Near(plate.PipeEdge.StretchX,1.25)&&
                Near(left?plate.SideBevel.LeftShift:plate.SideBevel.RightShift,9),
                "local XZ tilt produces an elliptical edge and a through-thickness shift");
            foreach(var surface in new[]{plate.Contour(),plate.UpperContour()})
            {
                Check(surface.Points.Count>4,"elliptical contour is sampled to projection tolerance");
            }
            foreach(bool topFace in new[]{false,true})
            {
                double z=topFace?12:0;
                var c=topFace?plate.UpperContour():plate.Contour();
                var edge=left?3:1;
                Check(c.Points.Where((p,i)=>c.EdgeKeys[i]=="outer:"+edge).All(p=>
                    Near(Math.Pow((p.X-.75*z)/1.25,2)+p.Y*p.Y,22500,.001)),
                    "both broad faces follow the same tilted cylinder");
            }
            var stored=Json.Copy(new NodeFamilyTemplate{Name="Косая труба",Mark=m});
            var again=NodeFamilyLibrary.Instantiate(stored,"OBLIQUE",null,new Dictionary<string,double>{{"Diameter",360}});
            Check(again.Mark.Parts[2].PolygonPlate.PipeEdge.StretchX==1.25&&
                ParametricProjection.BuildStable(again.Mark,new RigidPlacement()).Curves.Count>0,
                "oblique fitting survives family save and diameter override");
            m.PlateFits.Clear();var before=Json.Write(m.Parts[2]);ParametricEngine.Solve(m);
            Check(before==Json.Write(m.Parts[2]),"clearing the rule preserves the elliptical contour");
        }
    }
}
