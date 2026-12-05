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

    static void WeldFollowsInclinedFit(bool left,bool twoAxes)
    {
        var mark=Example(left);
        var pipe=mark.Instances[0];
        var plate=mark.Instances[2];
        var axis=twoAxes?new Vector3(.36,.48,.8):new Vector3(.6,0,.8);
        var x=twoAxes?new Vector3(.8,-.6,0):new Vector3(.8,0,-.6);
        double direction=left?1:-1;
        var signedAxis=new Vector3(direction*axis.X,direction*axis.Y,direction*axis.Z);
        pipe.Placement.AxisX=x;
        pipe.Placement.AxisY=signedAxis.Cross(x);
        pipe.Placement.Origin=new Vector3(-signedAxis.X*500,-signedAxis.Y*500,-signedAxis.Z*500);
        ParametricEngine.Solve(mark);

        double Distance(Vector3 a,Vector3 b)=>Math.Sqrt(
            Math.Pow(a.X-b.X,2)+Math.Pow(a.Y-b.Y,2)+Math.Pow(a.Z-b.Z,2));
        void CheckPoint(Vector3 root,Vector3 across,Vector3 along,bool top)
        {
            var station=root.Dot(axis);
            var radial=new Vector3(root.X-axis.X*station,root.Y-axis.Y*station,root.Z-axis.Z*station);

            if(!Near(radial.Dot(radial),22500,1e-5)||!Near(root.Z,top?12:0)||
                !Near(radial.Dot(along),0)||!Near(along.Dot(along),1)||
                !Near(across.Z,0)||!Near(across.Dot(across),1)||
                radial.Dot(across)<=0||along.Z*(top?1:-1)<=0)
                throw new Exception("inclined weld root and both fillet directions follow the fitted solids");
        }

        var rootId=Guid.NewGuid();
        var picture=new ViewWeldOverlay{InstanceId=pipe.Id,SourceKey=ModelWelds.Source(rootId),
            Style=ViewWeldStyle.Site,LegMm=6};
        var paths=new List<List<ModelWeldSegment>>();
        foreach(bool top in new[]{true,false})
        {
            var path=ModelWelds.Contact(mark,pipe.Id,plate.Id,top);
            paths.Add(path);
            Check(path.Count>5&&path.All(s=>s.FaceKey==ModelWelds.PipeFitFaceKey)&&
                path.First().SourceFrom==0&&path.Last().SourceTo==1,
                "inclined contact is a continuous selectable path with normalized stations");
            foreach(var segment in path)
            {
                CheckPoint(segment.A,segment.AlongPlateA,segment.AlongPartA,top);
                CheckPoint(segment.B,segment.AlongPlateB,segment.AlongPartB,top);
            }
            var rails=path.Select(s=>ModelWelds.DisplayStripes(s,6).ToList()).ToList();
            Check(Enumerable.Range(1,rails.Count-1).All(i=>rails[i].Zip(rails[i-1],(a,b)=>Distance(a.Item1,b.Item2)<1e-8).All(ok=>ok)),
                "rails at an inclined seam share endpoints");
            var section=new RigidPlacement{AxisX=new Vector3(1,0,0),AxisY=new Vector3(0,0,1)};
            var patches=WeldSections.ModelSection(path,section,picture).ToList();
            var patch=patches.Single();
            Check(Near(patch.Root.Y,top?12:0)&&patch.Points.Count==3&&patch.Points.All(q=>
                (q.Y-patch.Root.Y)*(top?1:-1)>-1e-6),
                "inclined contact shows one full fillet on each plate face in section");
            foreach(bool onPipe in new[]{true,false})
            {
                var toes=path.SelectMany(s=>new[]{(Root:s.A,Dir:onPipe?s.AlongPartA:s.AlongPlateA),
                    (Root:s.B,Dir:onPipe?s.AlongPartB:s.AlongPlateB)}).Select(q=>new Vector3(
                    q.Root.X+6*q.Dir.X,q.Root.Y+6*q.Dir.Y,q.Root.Z+6*q.Dir.Z)).ToList();
                var crossing=toes.Zip(toes.Skip(1),(a,b)=>(A:a,B:b))
                    .First(pair=>pair.A.Y*pair.B.Y<=0&&Math.Abs(pair.A.Y-pair.B.Y)>1e-7);
                double t=crossing.A.Y/(crossing.A.Y-crossing.B.Y);
                Check(patch.Points.Any(q=>Near(q.X,crossing.A.X+t*(crossing.B.X-crossing.A.X))&&
                    Near(q.Y,crossing.A.Z+t*(crossing.B.Z-crossing.A.Z))),
                    "section includes the toe even when its crossing is in a neighboring facet");
            }
        }

        var view=left?new RigidPlacement{AxisY=new Vector3(0,-1,0)}:new RigidPlacement();
        var visible=ModelWelds.CreateVisibility(mark,view,false);
        var projected=ModelWelds.Project(paths[left?1:0],view,false,pipe.Id,rootId,visible).ToList();
        var strokes=ViewWelds.Build(projected,new[]{picture},20,out int unmatched);
        Check(projected.Any(c=>!c.Hidden)&&strokes.Count>0&&unmatched==0,
            "an inclined seam projects with visible symbols from the exposed side");
        if(!twoAxes)
        {
            var fromOpposite=left?new RigidPlacement():new RigidPlacement{AxisY=new Vector3(0,-1,0)};
            var occluded=ModelWelds.Project(paths[left?0:1],fromOpposite,false,pipe.Id,rootId,
                ModelWelds.CreateVisibility(mark,fromOpposite,false)).ToList();
            Check(occluded.Count>0&&occluded.All(c=>c.Hidden),"the pipe overhang hides the inclined seam on the opposite face");
        }

        var blocked=Json.Copy(mark);
        var mid=paths[0][paths[0].Count/2].A;
        blocked.AddPart(new PartDefinition{Name="Перекрывающая деталь",Kind=PartKind.RectangularPlate,
            Plate=new RectangularPlateShape{Length=30,Width=12,Thickness=20}},
            new RigidPlacement{Origin=new Vector3(mid.X-15,mid.Y-6,11)});
        var trimmed=ModelWelds.CreateTrimmer(blocked)(pipe.Id,plate.Id,paths[0]);
        Check(trimmed.Any(s=>s.ObstacleEnd)&&trimmed.Any(s=>s.ObstacleStart)&&trimmed.All(s=>s.AlongPartA!=null&&s.AlongPartB!=null)&&
            trimmed.Zip(trimmed.Skip(1),(a,b)=>b.SourceFrom.Value-a.SourceTo.Value).Any(gapSize=>gapSize>.02)&&
            trimmed.First().SourceFrom==0&&trimmed.Last().SourceTo==1,
            "an obstruction interrupts the inclined seam without changing its source stations or fillet directions");

        var rule=new WeldConnectionRule{Id=rootId,SourcePrimaryId=pipe.Id,SourceSecondaryId=plate.Id,
            FixedSecondaryId=plate.Id,PrimaryScope=new AnnotationScope{InstanceId=pipe.Id},
            ModelPath=new ModelWeldPath{Top=true,FaceKey=ModelWelds.PipeFitFaceKey}};
        var definition=new WeldDefinition{LegMm=6};
        rule.DefinitionId=definition.Id;
        mark.WeldDefinitions.Add(definition);
        mark.WeldConnectionRules.Add(rule);
        var initial=WeldConnections.Resolve(mark,rule).Single();
        var template=new NodeFamilyTemplate{Schema=5,Name="Косое сопряжение со швом",Mark=mark};
        var changed=NodeFamilyLibrary.Instantiate(Json.Copy(template),"OBLIQUE-WELD",null,
            new Dictionary<string,double>{{"Diameter",340}}).Mark;
        var resized=WeldConnections.Resolve(changed,changed.WeldConnectionRules.Single()).Single();
        Vector3 first=resized.Path[0].A;
        Check(initial.State==AnnotationReferenceState.Active&&resized.State==AnnotationReferenceState.Active&&
            Near(first.Dot(first)-Math.Pow(first.Dot(axis),2),170*170,1e-5),
            "the inclined weld rebuilds at the new pipe diameter in a family variant");

        var gap=mark.PlateFits.Single();
        if(left)gap.LeftOffset="4";else gap.RightOffset="4";
        ParametricEngine.Solve(mark);
        var idle=WeldConnections.Resolve(mark,mark.WeldConnectionRules.Single()).Single();
        Check(idle.State==AnnotationReferenceState.Dormant&&idle.Id==initial.Id&&idle.Path.Count==0,
            "an open radial gap suspends the inclined weld");
        gap=mark.PlateFits.Single();
        if(left)gap.LeftOffset="0";else gap.RightOffset="0";
        mark.Instances[0].Placement.Origin.X+=10;
        ParametricEngine.Solve(mark);
        var resumed=WeldConnections.Resolve(mark,mark.WeldConnectionRules.Single()).Single();
        Check(resumed.State==AnnotationReferenceState.Active&&resumed.Id==initial.Id&&
            Near(resumed.Path[0].A.X,initial.Path[0].A.X+10),
            "closing the gap restores the same weld at the new tube position");
    }

    static void TwoAxisFit(bool left,double sign)
    {
        var mark=Example(left);
        var pipe=mark.Instances[0];
        var target=mark.Instances[2];
        var axis=new Vector3(.36,.48*sign,.8);
        var x=new Vector3(.8,-.6*sign,0);
        pipe.Placement.AxisX=x;
        pipe.Placement.AxisY=axis.Cross(x);
        pipe.Placement.Origin=new Vector3(-axis.X*450,-axis.Y*450,-axis.Z*450);
        double side=left?1:-1;
        mark.Instances[1].Placement.AxisY=new Vector3(.2*side,0,Math.Sqrt(.96));
        var plate=mark.Parts[2].PolygonPlate;
        plate.Thickness=75;
        plate.RoundHoles.Add(new RoundHole{Center=new Point2(side*300,0),Radius=15});
        ParametricEngine.Solve(mark);
        plate=mark.Parts[2].PolygonPlate;
        var cut=plate.PipeEdge.Oblique;
        Check(mark.Schema==48&&Near(cut.SlopeX,.45)&&Near(cut.SlopeY,.6*sign),
            "two-axis fit is stored with the correct slopes on either side of the tube");
        double Radial(double xValue,double y,double z)
        {
            var p=new Vector3(xValue,y,z);
            return Math.Sqrt(p.Dot(p)-Math.Pow(p.Dot(axis),2));
        }
        foreach(bool upper in new[]{false,true})
        {
            double depth=upper?plate.Thickness:0;
            var contour=upper?plate.UpperContour():plate.Contour();
            string edgeKey="outer:"+plate.PipeEdge.EdgeIndex;
            Check(contour.Points.Where((p,i)=>contour.EdgeKeys[i]==edgeKey).Count()>5&&
                contour.Points.Where((p,i)=>contour.EdgeKeys[i]==edgeKey).All(p=>Near(Radial(p.X,p.Y,depth),150)),
                "all sampled rim vertices belong to the true cylinder on both faces");
        }

        var scene=ViewComposition.Scene(mark,new[]{mark.Parts[2].Id});
        var front=ParametricProjection.BuildStable(scene,new RigidPlacement(),false,true);
        string topKey="spatial:PolygonPlate:top:outer:"+plate.PipeEdge.EdgeIndex;
        var top=front.Curves.Concat(front.CoincidentSources).Where(c=>c.SourceKey==topKey).ToList();
        Check(top.Count>2&&top.All(c=>Near(Radial(c.X1,c.Y1,plate.Thickness),150,.06)),
            "top view preserves the fitted rim identity and geometry");
        var rimOrdinates=PartDetailLayout.SketchOrdinates(mark.Parts[2]).Where(o=>o.AlongX)
            .Select(o=>o.Feature).Where(p=>Near(Radial(p.X,p.Y,plate.Thickness),150)).ToList();
        Check(rimOrdinates.Count>0&&rimOrdinates.Max(p=>side*p.X)>=Enumerable.Range(0,101)
            .Max(i=>side*cut.X(-80+1.6*i,plate.Thickness,left))-1e-6,
            "the table sketch marks the exact deepest point of the upper elliptical rim");
        var fitAnchor=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=target.Id,SourceKey=topKey,Param=.5};
        var resolved=ViewAnnotations.ResolveAnchor(fitAnchor,front.Curves.Concat(front.CoincidentSources).ToList(),null,1,out _,mark:mark);
        Check(resolved!=null&&Near(Radial(resolved.X,resolved.Y,plate.Thickness),150,.06),
            "view anchors resolve on the two-axis notch");
        // Cut through local Y=0. The cylinder/section curve varies in X with Z.
        var section=new RigidPlacement{AxisX=new Vector3(1,0,0),AxisY=new Vector3(0,0,1)};
        var slice=ParametricProjection.BuildStable(scene,section,true,true);
        var trace=slice.Curves.Where(c=>c.Cut&&c.SourceKey!=null&&c.SourceKey.Contains("cut:side:outer:"+plate.PipeEdge.EdgeIndex)).ToList();
        Check(trace.Count>2&&trace.All(c=>Near(Radial(c.X1,0,c.Y1),150,.06)&&Near(Radial(c.X0,0,c.Y0),150,.06)),
            "section follows the curved cut through the full plate thickness");
        var blank=cut.ChordBlank(plate);
        blank.Validate();
        foreach(double z in new[]{0.0,plate.Thickness/2,plate.Thickness})
        {
            int near=left?0:1,far=left?3:2;
            double shift=blank.SideBevel.ShiftAt(near)*z/plate.Thickness;
            Check(Enumerable.Range(0,9).All(i=>
            {
                double t=i/8.0;
                double xChord=blank.Outer[near].X+(blank.Outer[far].X-blank.Outer[near].X)*t+shift;
                return Radial(xChord,-80+160*t,z)<=150+1e-6&&
                    side*(cut.X(-80+160*t,z,left)-xChord)>=-1e-6;
            }),"the native planar blank starts inside the cylinder at each depth");
        }
        double width(double y,double z)
        {
            double flat=side*400+(plate.SideBevel?.ShiftAt(left?1:0)??0)*z/plate.Thickness;
            return side*(flat-cut.X(y,z,left));
        }
        const int samples=240;
        double numerical=0;
        for(int i=0;i<samples;i++)
            for(int j=0;j<samples;j++)
                numerical+=width(-80+160*(i+.5)/samples,plate.Thickness*(j+.5)/samples);
        numerical=numerical*160/(samples*samples)-Math.PI*225;
        Check(Near(plate.NetAreaMm2(),numerical,.1),"mass uses the net section area integrated through thickness");

        var crossed=Json.Copy(mark);
        crossed.Instances[1].Placement.Origin.X=side*150;
        RejectWithoutChange(crossed,"a collision between the bore and opposite face rejects the whole rebuild");
        var shortPipe=Json.Copy(mark);
        if(left)shortPipe.Parts[0].Pipe.Length=550;
        else shortPipe.Instances[0].Placement.Origin=new Vector3(-axis.X*15,-axis.Y*15,-axis.Z*15);
        RejectWithoutChange(shortPipe,"a pipe end crossing the cut is rejected even if the center spans the plate");
        var drilled=Json.Copy(mark);
        drilled.Parts[2].PolygonPlate.RoundHoles[0].Center.X=cut.X(0,plate.Thickness,left);
        RejectWithoutChange(drilled,"a hole entering the cylinder anywhere through thickness is rejected");

        var template=Json.Copy(new NodeFamilyTemplate{Name="Двухосная подгонка",Mark=mark});
        var variant=NodeFamilyLibrary.Instantiate(template,"TWO-AXIS",null,new Dictionary<string,double>{{"Diameter",340}}).Mark;
        Check(Near(variant.Parts[2].PolygonPlate.PipeEdge.Oblique.Radius,170)&&Near(cut.Radius,150),
            "family round trip and diameter override preserve independent cylindrical cuts");
        var frozen=Json.Write(plate);
        mark.PlateFits.Clear();
        ParametricEngine.Solve(mark);
        Check(Json.Write(mark.Parts[2].PolygonPlate)==frozen,"clearing the two-axis fitting keeps its shape and mass");
    }

    public static void Run()
    {
        WeldFollowsPipeFit(true);
        WeldFollowsPipeFit(false);
        foreach(bool left in new[]{true,false})
            foreach(bool twoAxes in new[]{false,true})
                WeldFollowsInclinedFit(left,twoAxes);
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
        RejectWithoutChange(m,"an off-center inclined pipe must still cover the plate at both Y limits");
        TwoAxisFit(true,1);
        TwoAxisFit(false,-1);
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
