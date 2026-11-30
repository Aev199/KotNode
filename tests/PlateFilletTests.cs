using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using KotNode.Core;

static class PlateFilletTests
{
    static int checks;
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);checks++;Console.WriteLine("PASS plate fillet: "+name);}
    static bool Near(double a,double b,double tol=1e-7)=>Math.Abs(a-b)<tol;
    static double Distance(Point2 a,Point2 b)=>Math.Sqrt(Math.Pow(a.X-b.X,2)+Math.Pow(a.Y-b.Y,2));
    static void Reject(Action action,string name){bool rejected=false;try{action();}catch(InvalidDataException){rejected=true;}Check(rejected,name);}
    static PartDefinition Example()=>new PartDefinition{Name="Фасонка",Position="1",IncludeInSpec=true,Kind=PartKind.PolygonPlate,PolygonPlate=new PolygonPlateShape{Thickness=10,Outer=new List<Point2>{new Point2(0,0),new Point2(100,0),new Point2(100,80),new Point2(0,80)},Corners=new List<PlateCorner>{new PlateCorner{VertexIndex=1,Kind=PlateCornerKind.Fillet,Size=10}}}};
    static PartDefinition Concave()
    {
        var part=Example();part.PolygonPlate.Outer=new List<Point2>{new Point2(0,0),new Point2(100,0),new Point2(100,80),new Point2(50,80),new Point2(50,40),new Point2(0,40)};
        part.PolygonPlate.Corners[0].VertexIndex=4;return part;
    }
    static double ChordArea(List<Point2> ring)=>Math.Abs(ring.Select((a,i)=>a.X*ring[(i+1)%ring.Count].Y-ring[(i+1)%ring.Count].X*a.Y).Sum())/2;
    public static void Run()
    {
        var part=Example();var shape=part.PolygonPlate;var contour=shape.Contour();double expected=8000-100+25*Math.PI;
        Check(Near(shape.NetAreaMm2(),expected)&&Near(part.UnitMassKg(),expected*10*7850/1e9),"convex quarter-circle area and mass use exact arc integral");
        Check(contour.ControlPoints.Count==5&&contour.Points.Count>5&&contour.Bulges.Count(b=>b!=0)==1&&Near(contour.Bulges.Single(b=>b!=0),Math.Tan(Math.PI/8)),"exact native bulge is separate from projection tessellation");
        Check(contour.AreaMm2>ChordArea(contour.Points)&&contour.AreaMm2-ChordArea(contour.Points)<1,"mass does not silently use chord polygon area");
        var indices=Enumerable.Range(0,contour.Points.Count).Where(i=>contour.EdgeKeys[i]=="corner:1:fillet").ToList();var center=new Point2(90,10);
        foreach(int i in indices)
        {
            var a=contour.Points[i];var b=contour.Points[(i+1)%contour.Points.Count];var middle=new Point2((a.X+b.X)/2,(a.Y+b.Y)/2);
            Check(Near(Distance(a,center),10)&&10-Distance(middle,center)<=PlateContour.SagittaMm+1e-9,"sample lies on arc and chord sagitta is bounded");
        }
        Check(indices.All(i=>!contour.SharpVertices.Contains(i))&&contour.EdgeFrom[indices[0]]==0&&contour.EdgeTo[indices.Last()]==1,"smooth arc has normalized source parameters without artificial sharp facet seams");
        shape.Outer.Reverse();shape.Corners[0].VertexIndex=2;contour=shape.Contour();
        Check(Near(contour.AreaMm2,expected)&&contour.SignedAreaMm2<0&&contour.Bulges.Single(b=>b!=0)<0,"clockwise native contour retains exact area with reversed bulge sign");
        part=Concave();shape=part.PolygonPlate;contour=shape.Contour();
        Check(Near(shape.NetAreaMm2(),6000+100-25*Math.PI)&&contour.Bulges.Single(b=>b!=0)<0,"concave fillet has correct clockwise arc and added area");
        shape.RoundHoles.Add(new RoundHole{Center=new Point2(48,42),Radius=.25});part.Validate();
        Check(Near(shape.NetAreaMm2(),6100-25*Math.PI-Math.PI*.25*.25),"hole containment uses rounded material rather than original concave corner");
        // A circle crossing the exact concave arc can still fit outside its chord polygon.
        part=Concave();shape=part.PolygonPlate;contour=shape.Contour();
        int first=contour.EdgeKeys.IndexOf("corner:4:fillet");var p0=contour.Points[first];var p1=contour.Points[first+1];
        var arcCenter=new Point2(40,50);double mx=(p0.X+p1.X)/2-arcCenter.X,my=(p0.Y+p1.Y)/2-arcCenter.Y,norm=Math.Sqrt(mx*mx+my*my);
        shape.RoundHoles.Add(new RoundHole{Center=new Point2(40+mx/norm*10.02,50+my/norm*10.02),Radius=.025});
        Reject(part.Validate,"exact distance rejects hole crossing arc between tessellation vertices");
        part=Example();shape=part.PolygonPlate;shape.Outer=new List<Point2>{new Point2(0,0),new Point2(100,0),new Point2(50,80)};
        contour=shape.Contour();double turn=Math.Atan2(80,-50),trim=10*Math.Tan(turn/2),maxX=110-trim;
        Check(Near(shape.NetAreaMm2(),4000-100*(Math.Tan(turn/2)-turn/2)),"non-right-angle fillet uses correct tangent length and analytic area");
        Check(Near(contour.MaxX,maxX)&&contour.MaxX>contour.ControlPoints.Max(p=>p.X),"bounds include circular extremum between native endpoints");
        shape.MassBasis=PlateMassBasis.ExplicitRectangle;shape.BlankLength=maxX-.0001;shape.BlankWidth=80;
        Reject(part.Validate,"explicit blank is validated against exact arc bounds");shape.BlankLength=maxX+.0001;part.Validate();Check(true,"blank containing exact rounded contour accepted");
        part=Example();shape=part.PolygonPlate;double stock=100*80*10*7850/1e9;shape.MassBasis=PlateMassBasis.BoundingRectangle;
        Check(Near(part.UnitMassKg(),stock),"stock accounting ignores fillet deduction");
        part=Example();shape=part.PolygonPlate;shape.Outer=new List<Point2>{new Point2(0,0),new Point2(100,0),new Point2(100,100),new Point2(0,100),new Point2(0,80),new Point2(80,80),new Point2(80,20),new Point2(0,20)};shape.Corners[0].Size=90;
        Reject(part.Validate,"arc intersecting nonadjacent wall of C-shaped plate rejected");
        part=Example();part.PolygonPlate.Corners.Add(new PlateCorner{VertexIndex=2,Kind=PlateCornerKind.Fillet,Size=75});Reject(part.Validate,"neighboring fillets reserve tangent setbacks rather than radius alone");
        part=Example();part.PolygonPlate.Corners[0].Size=0;Reject(part.Validate,"zero radius rejected");
        part=Example();part.PolygonPlate.Corners[0].Size=double.NaN;Reject(part.Validate,"nonfinite radius rejected");
        part=Example();part.PolygonPlate.Corners[0].Size=1e-9;Reject(part.Validate,"radius below geometric resolution rejected");
        part=Example();var m=new AssemblyMark();m.AddPart(part,new RigidPlacement());Check(m.Schema==11,"fillet insertion promotes schema");
        var old=Json.Copy(m);old.Schema=10;Reject(old.Validate,"0.3.6 schema cannot silently read fillet as straight treatment");
        m.Parameters.Add(new MarkParameter{Name="R",Value=10});m.Bindings.Add(new PartBinding{PartId=part.Id,Property=PlateCorners.BindingProperty(1),Formula="R"});
        ParametricEngine.Solve(m);var view=ParametricProjection.BuildStable(m,new RigidPlacement(),false,true);
        var arc=view.Curves.First(c=>(c.SourceKey??"").Contains("corner:1:fillet"));
        var edit=ViewLineOverrides.Create(arc,ViewLineMode.Hidden,true,Guid.NewGuid());
        var beforeKeys=view.Curves.Select(c=>c.SourceKey).Distinct().OrderBy(s=>s).ToArray();
        m.Parameters[0].Value=30;ParametricEngine.Solve(m);var resized=ParametricProjection.BuildStable(m,new RigidPlacement(),false,true);
        Check(view.Curves.Count!=resized.Curves.Count&&beforeKeys.SequenceEqual(resized.Curves.Select(c=>c.SourceKey).Distinct().OrderBy(s=>s)),"radius changes tessellation count but preserves physical edge identities");
        var overridden=ViewLineOverrides.Apply(resized.Curves,new[]{edit},false,out var unmatched);
        Check(unmatched==0&&overridden.Where(c=>c.SourceKey==arc.SourceKey).All(c=>c.Hidden),"manual arc override survives different facet count");
        var partial=ViewLineOverrides.Create(arc,ViewLineMode.Hidden,true,Guid.NewGuid());partial.From=.25;partial.To=.75;
        var split=ViewLineOverrides.Apply(resized.Curves,new[]{partial},false,out unmatched);
        double hidden=split.Where(c=>c.SourceKey==arc.SourceKey&&c.Hidden).Sum(ViewLineOverrides.CurveLength);
        double total=split.Where(c=>c.SourceKey==arc.SourceKey).Sum(ViewLineOverrides.CurveLength);
        Check(unmatched==0&&Near(hidden/total,.5,.01),"partial manual interval keeps same normalized half of resized arc");
        var section=ParametricProjection.BuildStable(m,new RigidPlacement{Origin=new Vector3(0,0,5)},true,true);
        Check(section.Sections.Count>0&&section.Curves.Any(c=>(c.SourceKey??"").Contains("corner:1:fillet")),"section retains rounded boundary with stable source role");
        Check(Near(AssemblyReporting.BuildMarkSpec(m).TotalMassKg,m.Parts[0].UnitMassKg())&&Near(AssemblyReporting.BuildMarkVrs(m).TotalMassKg,m.Parts[0].UnitMassKg()),"spec and steel table use same analytic mass");
        var family=new NodeFamilyTemplate{Name="Скруглённая фасонка",Mark=m};
        var aFamily=NodeFamilyLibrary.Instantiate(Json.Read<NodeFamilyTemplate>(Json.Write(family)),"A",null,new Dictionary<string,double>{{"R",15}});
        var bFamily=NodeFamilyLibrary.Instantiate(family,"B",null,new Dictionary<string,double>{{"R",20}});
        NodePlacement.PlaceFamily(aFamily,new Vector3(10000,20000,0));ParametricEngine.Solve(aFamily.Mark);
        Check(Near(aFamily.Mark.Parts[0].PolygonPlate.Corners[0].Size,15)&&Near(bFamily.Mark.Parts[0].PolygonPlate.Corners[0].Size,20),"serialized placed families retain independent radii");
        m.Parameters[0].Value=100;var before=Json.Write(m);Reject(()=>ParametricEngine.Solve(m),"oversized radius parameter rejected");Check(before==Json.Write(m),"failed radius solve leaves prior geometry unchanged");
        part=Example();shape=part.PolygonPlate;
        foreach(var p in shape.Outer){p.X+=1000000;p.Y+=1000000;}
        Check(Near(shape.NetAreaMm2(),expected,1e-5),"analytic area remains stable for translated local coordinates");
        part=Concave();shape=part.PolygonPlate;shape.Outer.Reverse();shape.Corners[0].VertexIndex=1;
        Check(Near(shape.NetAreaMm2(),6100-25*Math.PI)&&shape.Contour().Bulges.Single(b=>b!=0)>0,"clockwise concave fillet reverses bulge without changing area");
        Console.WriteLine(checks+" plate-fillet checks passed");
    }
}
