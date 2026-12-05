using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KotNode.Core;

static class PlateFitTests
{
    static void Check(bool value,string text){if(!value)throw new Exception(text);Console.WriteLine("PASS plate fit: "+text);}
    static bool Near(double a,double b)=>Math.Abs(a-b)<1e-6;
    static void Reject(Action a,string text){bool bad=false;try{a();}catch(InvalidDataException){bad=true;}Check(bad,text);}
    static AssemblyMark Example()
    {
        var m=new AssemblyMark();
        var rib=m.AddPart(new PartDefinition{Name="Ребро",Position="1",IncludeInSpec=true,Kind=PartKind.PolygonPlate,PolygonPlate=new PolygonPlateShape{Thickness=8,
            Outer=new List<Point2>{new Point2(0,0),new Point2(500,0),new Point2(500,300),new Point2(0,300)}}},new RigidPlacement());
        var left=m.AddPart(new PartDefinition{Name="Левая",Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=1000,Width=1000,Thickness=10}},
            new RigidPlacement{AxisX=new Vector3(0,1,0),AxisY=new Vector3(0,0,1)});
        var right=m.AddPart(new PartDefinition{Name="Правая",Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=1000,Width=1000,Thickness=20}},
            new RigidPlacement{Origin=new Vector3(500,0,0),AxisX=new Vector3(0,1,0),AxisY=new Vector3(0,0,1)});
        m.Parameters.Add(new MarkParameter{Name="slope",Value=20});
        m.PlateFits.Add(new PlateFitRule{TargetInstanceId=rib.Id,LeftInstanceId=left.Id,RightInstanceId=right.Id,LeftFace=PlateFace.Top,RightFace=PlateFace.Bottom});
        ParametricEngine.Solve(m);return m;
    }
    public static void Run()
    {
        var m=Example();var shape=m.Parts[0].PolygonPlate;
        Check(m.Schema==35&&Near(shape.Outer[0].X,10)&&Near(shape.Outer[1].X,500),"fits between physical faces including support thickness");
        var ids=m.Instances.Select(i=>i.Id).ToList();var ruleId=m.PlateFits[0].Id;
        double a=20*Math.PI/180;m.Instances[2].Placement.AxisX=new Vector3(-Math.Sin(a),Math.Cos(a),0);
        ParametricEngine.Solve(m);shape=m.Parts[0].PolygonPlate;
        Check(Near(shape.Outer[2].X,500-300*Math.Tan(a))&&Near(shape.Outer[1].X,500),"angled cap derives a trapezoid rather than retaining an old rectangular rib");
        Check(ids.SequenceEqual(m.Instances.Select(i=>i.Id))&&ruleId==m.PlateFits[0].Id,"rebuild preserves part, instance and fit identities");
        m.Parameters.Add(new MarkParameter{Name="height",Value=200});m.PlateFits[0].Top="height";m.PlateFits[0].LeftOffset="5";
        m.Parts[0].PolygonPlate.Corners.Add(new PlateCorner{VertexIndex=0,Kind=PlateCornerKind.Chamfer,Size=10});
        ParametricEngine.Solve(m);shape=m.Parts[0].PolygonPlate;
        Check(Near(shape.Outer[0].X,15)&&Near(shape.Outer[2].Y,200)&&shape.Corners.Count==1,"formulas and existing corner machining survive fitting");
        var saved=Json.Read<AssemblyMark>(Json.Write(m));ParametricEngine.Solve(saved);
        Check(Json.Write(saved)==Json.Write(m),"serialized fit solves without drift");
        m.Instances[2].Placement.Origin.X=5;var snapshot=Json.Write(m);
        Reject(()=>ParametricEngine.Solve(m),"crossed support planes rejected");Check(snapshot==Json.Write(m),"invalid angle leaves previous geometry and metadata intact");
        m=Example();
        var straightKey=PartIdentity.Key(m.Parts[0]);
        m.Instances[2].Placement.AxisY=new Vector3(.1,0,Math.Sqrt(.99));
        ParametricEngine.Solve(m);
        shape=m.Parts[0].PolygonPlate;
        double shift=8*.1/Math.Sqrt(.99);
        Check(m.Schema==37&&Near(shape.SideBevel.RightShift,shift)&&
            Near(shape.UpperContour().MaxX,500+shift),"skew support fits the full thickness");
        Check(Near(shape.StockLengthMm(),490+shift)&&Near(shape.NetAreaMm2(),300*(490+shift/2)),
            "bevel accounts for the envelope of stock and the mean area of the two faces");
        Check(straightKey!=PartIdentity.Key(m.Parts[0]),"bevel changes fabrication identity");
        var scene=ViewComposition.Scene(m,new[]{m.Parts[0].Id});
        var cut=ParametricProjection.BuildStable(scene,new RigidPlacement{
            Origin=new Vector3(0,150,0),AxisX=new Vector3(1,0,0),AxisY=new Vector3(0,0,1)},true,true);
        Check(cut.Sections.Any()&&cut.Curves.Where(c=>c.Cut).Any(c=>
            Near(Math.Max(c.X0,c.X1),500+shift)&&Near(Math.Min(c.X0,c.X1),500)),
            "cross section displays the inclined face");
        var restored=Json.Read<AssemblyMark>(Json.Write(m));
        ParametricEngine.Solve(restored);
        Check(Json.Write(restored)==Json.Write(m),"bevel roundtrips and recalculates without drift");
        m.Parts[0].PolygonPlate.RoundHoles.Add(new RoundHole{Center=new Point2(200,40),Radius=10});
        m.Parts[0].PolygonPlate.Corners.Add(new PlateCorner{VertexIndex=0,Kind=PlateCornerKind.Chamfer,Size=10});
        ParametricEngine.Solve(m);
        Check(Near(m.Parts[0].PolygonPlate.NetAreaMm2(),300*(490+shift/2)-50-100*Math.PI),
            "hole and treatment on the straight edge coexist with bevel");
        foreach(var kind in new[]{PlateCornerKind.Chamfer,PlateCornerKind.RectangularRelief,PlateCornerKind.Fillet})
        {
            var machined=Json.Copy(restored);
            machined.Parts[0].PolygonPlate.Corners.Add(new PlateCorner{VertexIndex=1,Kind=kind,Size=10});
            ParametricEngine.Solve(machined);
            var plate=machined.Parts[0].PolygonPlate;
            double removed=kind==PlateCornerKind.Chamfer?50:
                kind==PlateCornerKind.RectangularRelief?100:100-25*Math.PI;
            var cutter=plate.SideBevel.CornerCutters(plate).Single();
            Check(machined.Schema==38&&Near(cutter.Shift,shift)&&Near(cutter.Contour.AreaMm2,removed)&&
                Near(plate.NetAreaMm2(),300*(490+shift/2)-removed),
                kind+" follows an inclined edge and removes the expected volume");
            var contour=plate.Contour();
            var face=plate.UpperContour();
            Check(contour.EdgeKeys.SequenceEqual(face.EdgeKeys)&&Near(face.ControlPoints[1].X-contour.ControlPoints[1].X,shift),
                kind+" retains the edge keys and moves both ends of its profile");
            var machinedScene=ViewComposition.Scene(machined,new[]{machined.Parts[0].Id});
            var section=ParametricProjection.BuildStable(machinedScene,new RigidPlacement{
                Origin=new Vector3(0,5,0),AxisX=new Vector3(1,0,0),AxisY=new Vector3(0,0,1)},true,true);
            double expected=kind==PlateCornerKind.RectangularRelief?490:
                kind==PlateCornerKind.Chamfer?495:490+Math.Sqrt(75);
            Check(section.Sections.Any()&&section.Curves.Where(c=>c.Cut).Any(c=>
                Math.Abs(Math.Min(c.X0,c.X1)-expected)<.06&&Math.Abs(Math.Max(c.X0,c.X1)-(expected+shift))<.06),
                kind+" is cut at the actual inclined machining surface");
            var roundTrip=Json.Read<AssemblyMark>(Json.Write(machined));
            ParametricEngine.Solve(roundTrip);
            Check(Json.Write(roundTrip)==Json.Write(machined),kind+" survives serialization and rebuild");
            machined.Schema=37;
            Reject(machined.Validate,"previous version would reject "+kind+" on a bevel");
        }
        m=Example();
        m.Instances[2].Placement.Origin.X=10.1;
        m.Instances[2].Placement.AxisY=new Vector3(-.1,0,Math.Sqrt(.99));
        Reject(()=>ParametricEngine.Solve(m),"supports crossing at the upper face are rejected");
        m=restored;
        m.Instances[2].Placement.AxisY=new Vector3(0,0,1);
        ParametricEngine.Solve(m);
        Check(m.Parts[0].PolygonPlate.SideBevel==null&&PartIdentity.Key(m.Parts[0])==straightKey,
            "straightening the support removes the derived bevel");
        m=Example();m.PolygonBindings.Add(new PolygonBinding{PartId=m.Parts[0].Id,Outer=new List<VertexExpr>{new VertexExpr(),new VertexExpr(),new VertexExpr()}});
        Reject(()=>ParametricEngine.Solve(m),"two owners cannot control one contour");
        m=Example();m.PlateFits.Add(Json.Copy(m.PlateFits[0]));Reject(()=>ParametricEngine.Solve(m),"duplicate fit rejected");
        m=Example();Reject(()=>m.CopyInstances(m.Instances[0].Id,new[]{new Vector3(0,0,40)}),"shared copied definition cannot silently acquire unequal fits");
        m=Example();m.RemoveInstance(m.Instances[2].Id);Check(m.PlateFits.Count==0,"deleting support removes dependent rule and retains last contour");
        m=Example();var beamSupport=m.Parts[1];beamSupport.Kind=PartKind.IBeam;beamSupport.Plate=null;beamSupport.IBeam=BeamCatalog.Create("55Б1",1000);
        m.Instances[1].Placement=new RigidPlacement();m.PlateFits[0].LeftFace=PlateFace.BeamWebPositive;m.PlateFits[0].Top="200";ParametricEngine.Solve(m);
        Check(Near(m.Parts[0].PolygonPlate.Outer[0].X,4.75),"rib uses actual 55Б1 web surface");
        m.Parts[1].IBeam=BeamCatalog.Create("50Б1",1000);ParametricEngine.Solve(m);
        Check(Near(m.Parts[0].PolygonPlate.Outer[0].X,4.4),"changing girder profile updates fitted rib at its web");
        m=Example();var family=new NodeFamilyTemplate{Name="Подгонка",Mark=m};var first=NodeFamilyLibrary.Instantiate(family,"A","A");var second=NodeFamilyLibrary.Instantiate(family,"B","B");
        second.Mark.Instances[2].Placement.Origin.X=650;ParametricEngine.Solve(second.Mark);
        Check(Near(first.Mark.Parts[0].PolygonPlate.Outer[1].X,500)&&Near(second.Mark.Parts[0].PolygonPlate.Outer[1].X,650),"families retain independent fitting rules");
        NodePlacement.PlaceFamily(first,new Vector3(12000,18000,0));ParametricEngine.Solve(first.Mark);
        Check(Near(first.Mark.Parts[0].PolygonPlate.Outer[1].X,500),"translated family fits in its own coordinates");
        m=Example();var frame=new RigidPlacement{Origin=new Vector3(100,200,300),AxisX=new Vector3(0,1,0),AxisY=new Vector3(0,0,1)};
        foreach(var i in m.Instances)i.Placement=i.Placement.InParent(frame);ParametricEngine.Solve(m);
        Check(Near(m.Parts[0].PolygonPlate.Outer[1].X,500),"fitting is invariant under a common spatial rotation");
    }
}
