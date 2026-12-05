using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KotNode.Core;

static class SheetAndRoleTests
{
    static int checks;
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);checks++;Console.WriteLine("PASS sheet/role: "+message);}
    static void Reject(Action action,string message){bool failed=false;try{action();}catch(InvalidDataException){failed=true;}Check(failed,message);}
    static PartDefinition Plate(string position="1",double t=12)=>new PartDefinition{Name="Лист",Position=position,IncludeInSpec=true,Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=200,Width=100,Thickness=t}};
    static void Roles()
    {
        var mark=new AssemblyMark();var source=mark.AddPart(Plate(),new RigidPlacement());
        mark.Parameters.Add(new MarkParameter{Name="Nx",Value=3});mark.Parameters.Add(new MarkParameter{Name="Ny",Value=2});
        mark.PlacementRules.Add(new PlacementRule{Kind=PlacementRuleKind.RectangularArray,TargetInstanceId=source.Id,ExprCount="Nx",ExprCountY="Ny",ExprX="300",ExprY="200"});
        ParametricEngine.Solve(mark);var rule=mark.PlacementRules.Single();
        var raw=ParametricProjection.BuildStable(mark,new RigidPlacement()).Curves;
        var edge=raw.First(c=>c.InstanceId==source.Id);
        var anchor=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=source.Id,SourceKey=edge.SourceKey,Param=.5};
        var last=ArrayAnchors.Bind(anchor,rule,ArrayAnchorRole.Last,ArrayAnchorRole.Last,0,0);
        var first=ArrayAnchors.Bind(anchor,rule,ArrayAnchorRole.First,ArrayAnchorRole.First,0,0);
        var middle=ArrayAnchors.Bind(anchor,rule,ArrayAnchorRole.Middle,ArrayAnchorRole.First,0,0);
        var cell=ArrayAnchors.Bind(anchor,rule,ArrayAnchorRole.Cell,ArrayAnchorRole.Cell,2,1);
        var concrete=Json.Copy(cell);concrete.InstanceId=ArrayAnchors.Current(mark,cell).InstanceId;concrete.ArrayRuleId=Guid.Empty;
        var dim=new ViewDimension{Kind=ViewDimensionKind.Horizontal,AnchorA=first,AnchorB=last,OffsetY=-50};
        var dimensions=ViewAnnotations.ResolveDimensions(new[]{dim},raw,null,20,out var missing,null,mark);
        Check(missing==0&&dimensions.Count==1,"dimension resolves between first and last grid cells");
        double width=dimensions[0].B.X-dimensions[0].A.X;
        mark.Parameters[0].Value=5;ParametricEngine.Solve(mark);rule=mark.PlacementRules.Single();raw=ParametricProjection.BuildStable(mark,new RigidPlacement()).Curves;
        dimensions=ViewAnnotations.ResolveDimensions(new[]{Json.Copy(dim)},raw,null,20,out missing,null,mark);
        Check(missing==0&&Math.Abs(dimensions[0].B.X-dimensions[0].A.X-width-600)<1e-6,"outer dimension follows new last column after growth");
        Check(ArrayAnchors.Cells(rule).IndexOf(ArrayAnchors.Current(mark,middle).InstanceId)==2,"middle role follows central element");
        mark.Parameters[0].Value=2;ParametricEngine.Solve(mark);raw=ParametricProjection.BuildStable(mark,new RigidPlacement()).Curves;
        Check(ArrayAnchors.Current(mark,cell)==null,"fixed cell becomes unresolved when its column is removed");
        Check(ViewAnnotations.ResolveAnchor(concrete,raw,null,20,out _,null,mark)==null,"removed concrete instance never silently moves to a neighbour");
        Check(ArrayAnchors.Cells(mark.PlacementRules.Single()).IndexOf(ArrayAnchors.Current(mark,middle).InstanceId)==0,"even middle uses first of two central elements");
        mark.Parameters[0].Value=3;ParametricEngine.Solve(mark);raw=ParametricProjection.BuildStable(mark,new RigidPlacement()).Curves;
        Check(ArrayAnchors.Current(mark,cell)!=null&&ArrayAnchors.Current(mark,cell).InstanceId==concrete.InstanceId,"fixed semantic cell reconnects after regrowth with its original instance ID");
        Check(ViewAnnotations.ResolveAnchor(concrete,raw,null,20,out _,null,mark)!=null,"concrete instance reconnects after restoring the same array slot");
        var leader=new ViewLeader{Kind=ViewLeaderKind.Position,Target=last};
        Check(ViewAnnotations.ResolveLeaders(new[]{leader},mark,raw,null,20,out missing).Count==1&&missing==0,"position leader resolves the role target");
        Check(ViewAnnotations.BuildAxes(new[]{new ViewAxisMark{Center=last}},raw,20,out missing,mark).Count==2&&missing==0,"axis uses current role instance");
        var template=new NodeFamilyTemplate{Schema=2,Name="Роли",Mark=Json.Copy(mark),Views=new List<FamilyViewTemplate>{new FamilyViewTemplate{Dimensions=new List<ViewDimension>{dim}}}};
        var inserted=NodeFamilyLibrary.Instantiate(template,"Р-02","Копия");
        Check(inserted.Views[0].Dimensions[0].AnchorB.ArrayRuleId==last.ArrayRuleId&&ArrayAnchors.Current(inserted.Mark,inserted.Views[0].Dimensions[0].AnchorB)!=null,"family insertion preserves role references within its independent node");
        var oldFamily=Json.Copy(template);oldFamily.Schema=1;Reject(oldFamily.Validate,"legacy family schema cannot silently discard roles");
        mark.PlacementRules.Clear();
        Check(ArrayAnchors.Current(mark,last)==null,"deleted array rule leaves an explicit lost reference");
        Check(Json.Copy(last).ArrayRuleId==last.ArrayRuleId,"role survives JSON persistence");
    }
    static void Sheets()
    {
        var a=new AssemblyMark{Code="А"};var instance=a.AddPart(Plate("19"),new RigidPlacement());
        var b=Json.Copy(a);b.Id=Guid.NewGuid();b.Code="Б";b.Parts[0].Position="1";b.Parts[0].Name="То же изделие";
        b.Instances[0].Placement=new RigidPlacement{Origin=new Vector3(1000,2000,3000),AxisX=new Vector3(0,1,0),AxisY=new Vector3(-1,0,0)};
        var extra=Json.Copy(b.Instances[0]);extra.Id=Guid.NewGuid();b.Instances.Add(extra);
        var drawing=new DrawingNodes{Schema=2,ActiveId=a.Id,Nodes=new List<AssemblyMark>{a,b}};
        var sheet=new DrawingSheet{Name="Лист 1",NodeIds=new List<Guid>{a.Id,b.Id}};drawing.Sheets.Add(sheet);
        SheetNumbering.Refresh(drawing);drawing.Validate();
        var positionsA=SheetNumbering.Positions(drawing,a);var positionsB=SheetNumbering.Positions(drawing,b);
        Check(positionsA[instance.PartId]=="19"&&positionsB[instance.PartId]=="19","identical parts in different nodes share one initial position");
        Check(a.Parts[0].Position=="19"&&b.Parts[0].Position=="1","sheet registry does not overwrite local family positions");
        var items=SheetNumbering.Items(drawing,sheet);
        Check(items.Count==1&&items[0].Count==3,"sheet specification sums all instances across nodes with shared internal IDs");
        var vrs=SheetNumbering.SteelConsumption(drawing,sheet);
        Check(vrs.Rows[2][2]=="3"&&Math.Abs(vrs.TotalMassKg-3*a.Parts[0].UnitMassKg())<1e-8,
            "sheet steel consumption totals both nodes even with identical internal IDs");
        b.Parts[0].Plate.Thickness=20;SheetNumbering.Refresh(drawing);
        string separate=SheetNumbering.Positions(drawing,b)[instance.PartId];
        Check(separate!="19"&&SheetNumbering.Positions(drawing,a)[instance.PartId]=="19","geometry change splits one node without renumbering its neighbour");
        int reserved=sheet.Positions.Count;
        b.Parts[0].Plate.Thickness=12;SheetNumbering.Refresh(drawing);
        Check(SheetNumbering.Positions(drawing,b)[instance.PartId]=="19"&&sheet.Positions.Count==reserved,"returning geometry reuses its existing position and leaves gaps reserved");
        var other=b.AddPart(Plate("2",30),new RigidPlacement());SheetNumbering.Refresh(drawing);
        Check(SheetNumbering.Positions(drawing,b)[other.PartId]!=separate,"new geometry does not reuse an inactive position");
        var copy=Json.Copy(drawing);var preview=SheetNumbering.Renumber(copy,copy.Sheets[0]);
        Check(SheetNumbering.Positions(drawing,a)[instance.PartId]=="19"&&preview[19]==1,"renumber preview on a draft leaves the source unchanged");
        Check(copy.Sheets[0].Positions.Select(p=>p.Number).OrderBy(n=>n).SequenceEqual(new[]{1,2}),"explicit renumber compacts active entries only");
        var spec=SheetNumbering.Specification(drawing,sheet);
        Check(spec.Rows.Any(r=>r.Length==7&&r[0]=="19"&&r[3]=="3"),"shared position and aggregate quantity appear together in the table");
        var loaded=Json.Copy(drawing);SheetNumbering.Refresh(loaded);
        Check(Json.Write(loaded)==Json.Write(drawing),"registry refresh and save/reload are idempotent");
        var c=Json.Copy(a);c.Id=Guid.NewGuid();c.Code="В";c.Parts[0].Plate.Thickness=40;drawing.Nodes.Add(c);
        var second=new DrawingSheet{Name="Лист 2",NodeIds=new List<Guid>{c.Id}};drawing.Sheets.Add(second);SheetNumbering.Refresh(drawing);drawing.Validate();
        Check(SheetNumbering.Positions(drawing,c)[instance.PartId]=="19","independent sheets have independent numbering scopes");
        var vrsWithOtherSheet=SheetNumbering.SteelConsumption(drawing,sheet);
        Check(vrsWithOtherSheet.Rows.Count==6&&Math.Abs(vrsWithOtherSheet.TotalMassKg-spec.TotalMassKg)<1e-8,
            "steel consumption groups different profiles and agrees with only its own sheet specification");
        b.Parts[0].Plate.Thickness=20;
        double changedMass=SheetNumbering.SteelConsumption(drawing,sheet).TotalMassKg;
        Check(changedMass>vrsWithOtherSheet.TotalMassKg,"changing an included node updates the sheet consumption");
        sheet.NodeIds.Remove(b.Id);
        Check(Math.Abs(SheetNumbering.SteelConsumption(drawing,sheet).TotalMassKg-a.Parts[0].UnitMassKg())<1e-8,
            "removing a node from a sheet removes all of its steel consumption");
        sheet.NodeIds.Add(b.Id);
        second.NodeIds.Add(a.Id);Reject(drawing.Validate,"one node cannot silently belong to two sheet scopes");second.NodeIds.Remove(a.Id);
        var legacy=Json.Copy(drawing);legacy.Schema=1;Reject(legacy.Validate,"old schema cannot drop the sheet registry");
        drawing.Remove(c.Id);Check(!drawing.Sheets[1].NodeIds.Contains(c.Id),"node deletion removes sheet membership and preserves registry history");
    }
    static void Identity()
    {
        var a=Plate();var b=Plate("77");b.Plate.Length=100;b.Plate.Width=200;b.Name="Другое имя";b.Material="с245";
        Check(PartIdentity.Key(a)==PartIdentity.Key(b),"rectangular plate dimensions are independent of local XY orientation and labels");
        var rectangle=new PartDefinition{Name="Прямоугольник по контуру",Kind=PartKind.PolygonPlate,
            PolygonPlate=new PolygonPlateShape{Thickness=12,Outer=new List<Point2>{new Point2(0,0),new Point2(200,0),new Point2(200,100),new Point2(0,100)}}};
        Check(PartIdentity.Key(a)==PartIdentity.Key(rectangle),"same flat plate shares identity across rectangle and contour tools");
        b.Material="С355";Check(PartIdentity.Key(a)!=PartIdentity.Key(b),"material change prevents merging");
        var p=new PartDefinition{Name="Контур",Kind=PartKind.PolygonPlate,PolygonPlate=new PolygonPlateShape{Thickness=12,
            Outer=new List<Point2>{new Point2(0,0),new Point2(200,0),new Point2(180,60),new Point2(0,100)},
            RoundHoles=new List<RoundHole>{new RoundHole{Center=new Point2(30,30),Radius=8}}}};
        var q=Json.Copy(p);q.Id=Guid.NewGuid();
        Func<Point2,Point2> rotate=x=>new Point2(500-x.Y,700+x.X);
        q.PolygonPlate.Outer=q.PolygonPlate.Outer.Select(rotate).Reverse().ToList();q.PolygonPlate.RoundHoles[0].Center=rotate(q.PolygonPlate.RoundHoles[0].Center);
        Check(PartIdentity.Key(p)==PartIdentity.Key(q),"polygon origin, rotation and vertex order do not change manufacturing identity");
        q.PolygonPlate.RoundHoles[0].Radius=9;Check(PartIdentity.Key(p)!=PartIdentity.Key(q),"holes are part of the manufacturing key");
        var bar=new PartDefinition{Name="Анкер",Material="А500С",Kind=PartKind.Rebar,Rebar=new RebarShape{Diameter=20,Points=new List<Vector3>{new Vector3(0,0,0),new Vector3(100,0,0),new Vector3(100,200,0)},BendRadii=new List<double>{40}}};
        var moved=Json.Copy(bar);moved.Rebar.Points=moved.Rebar.Points.Select(v=>new Vector3(1000-v.Y,2000+v.X,3000+v.Z)).Reverse().ToList();
        Check(PartIdentity.Key(bar)==PartIdentity.Key(moved),"bar orientation, translation and path direction do not change its position");
        var segmented=Json.Copy(bar);segmented.Rebar.Points.Insert(1,new Vector3(50,0,0));segmented.Rebar.BendRadii.Insert(0,0);
        Check(PartIdentity.Key(bar)==PartIdentity.Key(segmented),"redundant collinear points do not create a new bar position");
        moved.Rebar.BendRadii[0]=50;Check(PartIdentity.Key(bar)!=PartIdentity.Key(moved),"different bend radii cannot merge");
        var pipe=new PartDefinition{Name="Труба",Kind=PartKind.Pipe,Pipe=new PipeShape{OuterDiameter=100,Thickness=8,Length=1000}};
        var noCuts=Json.Copy(pipe);noCuts.EndCuts=new MemberEndTreatment();noCuts.FlangeNotches=null;
        Check(PartIdentity.Key(pipe)==PartIdentity.Key(noCuts),"empty optional manufacturing lists do not create false differences");
        var cut=Json.Copy(pipe);cut.EndCuts=new MemberEndTreatment{Start=new PlanarEndCut{AngleXDeg=30}};
        Check(PartIdentity.Key(pipe)!=PartIdentity.Key(cut),"equal stock lengths with different end cuts cannot merge");
    }

    static void SpecificationSections()
    {
        var a=new AssemblyMark{Code="ЗД1"};
        var plate=Plate("19");
        plate.SpecificationSection=" Закладные детали ";
        var first=a.AddPart(plate,new RigidPlacement());
        var unassigned=a.AddPart(Plate("20",30),new RigidPlacement());
        var b=new AssemblyMark{Code="ОС1"};
        var second=b.AddPart(Plate("4"),new RigidPlacement());
        b.CopyInstance(second.Id);
        var detail=Json.Copy(b.Parts.Single());
        detail.SpecificationSection="Опорные столики";
        b.ReplaceDefinition(detail.Id,detail);
        var c=new AssemblyMark{Code="ЗД2"};
        var sameSection=Json.Copy(plate);
        sameSection.SpecificationSection="закладные детали";
        c.AddPart(sameSection,new RigidPlacement());
        var drawing=new DrawingNodes{Schema=2,ActiveId=a.Id,Nodes=new List<AssemblyMark>{a,b,c}};
        var sheet=new DrawingSheet{Name="Лист",NodeIds=new List<Guid>{a.Id,b.Id,c.Id}};
        drawing.Sheets.Add(sheet);
        var plan=SheetNumbering.Specification(drawing,sheet);
        Check(a.Schema==46&&b.Schema==46&&plan.MergedRows.Select(i=>plan.Rows[i][0]).SequenceEqual(new[]{
                "Спецификация — Лист","Закладные детали","Прочие детали","Опорные столики"}),
            "sections from different nodes merge by name and produce table-wide headings");
        Check(plan.Rows.Where(r=>r[0]=="19").Select(r=>r[3]).SequenceEqual(new[]{"2","2"})&&
            SheetNumbering.Positions(drawing,a)[first.PartId]==SheetNumbering.Positions(drawing,b)[second.PartId],
            "details in distinct sections retain one sheet position but have section-specific quantities");
        Check(plan.Rows.Count(r=>r.Length==7&&r[2]=="Итого по разделу")==3&&
            Math.Abs(plan.TotalMassKg-(plate.UnitMassKg()*4+a.Parts.Single(p=>p.Id==unassigned.PartId).UnitMassKg()))<1e-8&&
            Math.Abs(plan.TotalMassKg-SheetNumbering.SteelConsumption(drawing,sheet).TotalMassKg)<1e-8,
            "section subtotals add to the unchanged sheet takeoff and steel consumption");
        var single=SheetNumbering.Specification(drawing,sheet,b.Id);
        Check(single.MergedRows.Length==2&&single.Rows[single.MergedRows[1]][0]=="Опорные столики"&&
            single.Rows.Single(r=>r[0]=="19")[3]=="2","single-node report selects sections only from the requested node");
        var family=Json.Copy(new NodeFamilyTemplate{Name="Закладная деталь",Mark=a});
        var inserted=NodeFamilyLibrary.Instantiate(family,"ЗД3",null);
        Check(inserted.Mark.Parts.Single(p=>p.Id==first.PartId).SpecificationSection==plate.SpecificationSection,
            "section labels survive saving and inserting a family");
        var legacy=Json.Copy(a);legacy.Schema=45;Reject(legacy.Validate,"old model schema cannot discard section labels");
        detail.SpecificationSection=null;b.ReplaceDefinition(detail.Id,detail);
        var changed=SheetNumbering.Specification(drawing,sheet);
        Check(changed.MergedRows.Length==3&&SheetNumbering.Positions(drawing,b)[second.PartId]=="19"&&
            Math.Abs(changed.TotalMassKg-plan.TotalMassKg)<1e-8,
            "clearing a section moves its quantity without renumbering parts or changing the mass");
    }

    static void DetailSchedule()
    {
        var a=new AssemblyMark{Code="А"};
        var part=new PartDefinition{Name="Пластина с отверстием",Kind=PartKind.PolygonPlate,Position="7",IncludeInSpec=true,
            PolygonPlate=new PolygonPlateShape{Thickness=12,Outer=new List<Point2>{
                new Point2(0,0),new Point2(180,0),new Point2(180,100),new Point2(0,100)},
                RoundHoles=new List<RoundHole>{new RoundHole{Center=new Point2(60,50),Radius=12}}}};
        var first=a.AddPart(part,new RigidPlacement());
        a.CopyInstance(first.Id);
        var rod=a.AddPart(new PartDefinition{Name="Труба",Kind=PartKind.Pipe,Position="8",IncludeInSpec=true,
            Pipe=new PipeShape{OuterDiameter=100,Thickness=8,Length=500}},new RigidPlacement());
        var b=new AssemblyMark{Code="Б"};
        b.AddPart(part,new RigidPlacement{Origin=new Vector3(600,500,0)});
        var nodes=new DrawingNodes{Schema=2,Nodes=new List<AssemblyMark>{a,b},ActiveId=a.Id};
        var sheet=new DrawingSheet{Name="Детали",NodeIds=new List<Guid>{a.Id,b.Id}};
        nodes.Sheets.Add(sheet);
        var plan=SheetNumbering.Details(nodes,sheet);
        Check(plan.DetailSketches.Count==1&&plan.Rows[2][0]=="7"&&plan.Rows[2][5]=="3"&&
            plan.Rows[2][3]=="180 × 100 × 12\nØ24"&&Math.Abs(plan.TotalMassKg-3*part.UnitMassKg())<1e-8,
            "sheet detail schedule combines repeated plates and reports hole diameters per part");
        var curves=PartDetailLayout.Sketch(plan.DetailSketches[2]);
        var hole=ViewLineOverrides.Chain(curves).Single(c=>c.SourceKey.Contains("roundhole:0"));
        Check(hole.Closed&&hole.Segments.All(c=>Math.Abs(Math.Sqrt(Math.Pow(c.X0-60,2)+Math.Pow(c.Y0-50,2))-12)<1e-7),
            "the generated sketch includes an accurate closed contour for the round hole");
        var ordinates=PartDetailLayout.SketchOrdinates(plan.DetailSketches[2]);
        Check(ordinates.Any(o=>o.AlongX&&o.Value==60&&o.Feature.Y==50)&&
            ordinates.Any(o=>!o.AlongX&&o.Value==50&&o.Feature.X==60),
            "table sketch locates the round hole on both axes from its actual center");
        var change=Json.Copy(a.Parts.Single(p=>p.Id==first.PartId));
        change.PolygonPlate.Outer[1].X=200;
        change.PolygonPlate.Outer[2].X=200;
        change.PolygonPlate.RoundHoles[0].Radius=14;
        change.PolygonPlate.RoundHoles[0].Center.X=75;
        a.ReplaceDefinition(change.Id,change);
        plan=SheetNumbering.Details(nodes,sheet);
        Check(plan.DetailSketches.Count==2&&plan.Rows.Any(r=>r.Length==7&&r[3]=="200 × 100 × 12\nØ28"&&r[5]=="2")&&
            plan.Rows.Any(r=>r[0]=="7"&&r[3].EndsWith("Ø24")&&r[5]=="1"),
            "recalculation keeps the surviving position and updates the changed sketch's dimensions and hole diameter");
        Check(plan.DetailSketches.Values.Select(p=>PartDetailLayout.SketchOrdinates(p)
            .Single(o=>o.AlongX&&o.Feature.Y==50).Value).OrderBy(x=>x).SequenceEqual(new[]{60.0,75.0}),
            "a changed hole ordinate updates one shared position without changing the surviving sketch");
        a.RemoveInstance(first.Id);
        a.RemoveInstance(a.Instances.Single(i=>i.Id!=rod.Id).Id);
        sheet.NodeIds.Remove(b.Id);
        plan=SheetNumbering.Details(nodes,sheet);
        Check(plan.Rows.Count==2&&plan.DetailSketches.Count==0&&plan.TotalMassKg==0,"empty detail schedules retain the title and heading rows");

        var machined=Json.Copy(part);machined.Id=Guid.NewGuid();machined.Position="10";
        machined.PolygonPlate.RoundHoles.Add(new RoundHole{Center=new Point2(105,50),Radius=12});
        machined.PolygonPlate.Holes.Add(new List<Point2>{new Point2(25,65),new Point2(40,80),new Point2(30,90),new Point2(15,75)});
        machined.PolygonPlate.Holes.Add(new List<Point2>{new Point2(125,65),new Point2(145,65),new Point2(135,90)});
        machined.PolygonPlate.Corners.Add(new PlateCorner{VertexIndex=0,Kind=PlateCornerKind.RectangularRelief,Size=10});
        machined.PolygonPlate.Corners.Add(new PlateCorner{VertexIndex=1,Kind=PlateCornerKind.Chamfer,Size=8});
        machined.PolygonPlate.Corners.Add(new PlateCorner{VertexIndex=2,Kind=PlateCornerKind.Fillet,Size=5});
        a.AddPart(machined,new RigidPlacement());
        var curved=Json.Copy(part);curved.Id=Guid.NewGuid();curved.Position="11";
        curved.PolygonPlate.PipeEdge=new PlatePipeEdge{EdgeIndex=1,Bulge=-.25};
        a.AddPart(curved,new RigidPlacement());
        plan=SheetNumbering.Details(nodes,sheet);
        var notes=plan.Rows.Single(r=>r[0]=="10")[3].Split('\n');
        Check(new[]{"2 × Ø24","отверстие 21.21 × 14.14","контурное отверстие","Вырез 10 × 10",
            "Фаска, отступ 8","Скругление R5"}.All(notes.Contains),
            "detail notes distinguish rotated rectangular openings, other contours, round holes and corner machining");
        Check(plan.Rows.Single(r=>r[0]=="11")[3].EndsWith("Дуговой вырез R106.25"),
            "detail notes report the solved radius of a pipe-side cut");
    }

    public static void Run(){Roles();Sheets();Identity();SpecificationSections();DetailSchedule();Console.WriteLine(checks+" sheet/role checks passed");}
}
