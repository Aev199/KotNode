using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using KotNode.Core;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
[assembly: CommandClass(typeof(KotNode.AutoCAD.AutoCadSelfTest))]

namespace KotNode.AutoCAD
{
    // Real AutoCAD E2E self-test (runs inside accoreconsole.exe or full AutoCAD).
    // Verifies ACIS 3D solids, native Hatch, Polyline Plinegen, ViewShell, NALINEEDIT/NAWELD rebuilds,
    // native Dimensions/MLeaders, native Tables, Schema-2 project VRS, and 3D angled family re-solve + DWG roundtrip.
    public sealed class AutoCadSelfTest
    {
        static void Assert(bool cond,string msg,List<string> log)
        {
            if(!cond)throw new InvalidOperationException("E2E FAIL: "+msg);
            log.Add("PASS: "+msg);
        }

        static void WithDatabase(Database target,Action<Database> action)
        {
            var prev=HostApplicationServices.WorkingDatabase;
            HostApplicationServices.WorkingDatabase=target;
            try{action(target);}
            finally{HostApplicationServices.WorkingDatabase=prev;}
        }

        static void CheckFamilyPresentation(List<string> log)
        {
            var source=NodeFamilyLibrary.BuiltIn()[0];
            source.Schema=7;
            NodePlacement.PlaceFamily(source,new Vector3(4000,3000,0));
            using(var db=new Database(true,true))WithDatabase(db,_=>{
                using(var tr=db.TransactionManager.StartTransaction())
                {
                    var bt=(BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForWrite);
                    var arrow=new BlockTableRecord{Name="KnotTestArrow"};
                    bt.Add(arrow);tr.AddNewlyCreatedDBObject(arrow,true);
                    var line=new Line(Point3d.Origin,new Point3d(1,1,0));
                    arrow.AppendEntity(line);tr.AddNewlyCreatedDBObject(line,true);
                    source.Views[0].Leaders.Add(new ViewLeader{HasArrowOverride=true,ArrowBlockHandle=arrow.Handle.ToString(),
                        Target=new ViewAnchor{Kind=ViewAnchorKind.PartExtremum,InstanceId=source.Mark.Instances[0].Id,Axis=0,Sign=1}});
                    source.ArrowSymbols=FamilyManualGraphics.ExportArrows(db,tr,source);
                    tr.Commit();
                }
            });
            var variant=NodeFamilyLibrary.Instantiate(KotNode.Core.Json.Copy(source),"TEST-VARIANT",null,new Dictionary<string,double>{{"D",900}});
            NodePlacement.PlaceFamily(variant,new Vector3(18000,12000,0));
            using(var db=new Database(true,true))WithDatabase(db,_=>{
                using(var tr=db.TransactionManager.StartTransaction())
                {
                    FamilyManualGraphics.ImportArrows(db,variant);
                    var handle=variant.Views[0].Leaders.Single().ArrowBlockHandle;
                    var id=db.GetObjectId(false,new Handle(Convert.ToInt64(handle,16)),0);
                    var block=(BlockTableRecord)tr.GetObject(id,OpenMode.ForRead);
                    Assert(block.Cast<ObjectId>().Any(e=>tr.GetObject(e,OpenMode.ForRead) is Line),
                        "Native custom arrow symbol transferred into a different DWG",log);
                    tr.Commit();
                }
            });
        }

        static void CheckSheetDetailTable(List<string> log)
        {
            using(var db=new Database(true,true))WithDatabase(db,_=>{
                using(var tr=db.TransactionManager.StartTransaction())
                {
                    var node=new AssemblyMark{Code="TEST-DETAIL",Name="Проверка ведомости"};
                    node.AddPart(new PartDefinition{Name="Пластина",Position="1",IncludeInSpec=true,Kind=PartKind.PolygonPlate,
                        PolygonPlate=new PolygonPlateShape{Thickness=12,Outer=new List<Point2>{
                            new Point2(0,0),new Point2(180,0),new Point2(180,100),new Point2(140,100),
                            new Point2(140,75),new Point2(120,75),new Point2(120,100),new Point2(0,100)}}},
                        new RigidPlacement());
                    var nodes=new DrawingNodes();nodes.Put(node);nodes.Schema=2;
                    var sheet=new DrawingSheet{Name="Лист 1",NodeIds=new List<Guid>{node.Id}};
                    nodes.Sheets.Add(sheet);
                    var table=AssemblyTableDrawing.RenderTable(db,tr,AssemblyDrawing.ModelSpace(db,tr,OpenMode.ForWrite),null,
                        Point3d.Origin,20,SheetNumbering.Details(nodes,sheet));
                    AssemblyTableDrawing.WriteTag(table,tr,new AssemblyTableDrawing.TableTag{SheetId=sheet.Id,Kind=AssemblyTableDrawing.SheetDetailsKind});
#pragma warning disable CS0618
                    var old=table.GetBlockTableRecordId(2,1,0);
                    bool HasOrdinate(ObjectId id,string label)=>((BlockTableRecord)tr.GetObject(id,OpenMode.ForRead))
                        .Cast<ObjectId>().Any(item=>tr.GetObject(item,OpenMode.ForRead) is MText text&&text.Contents==label);
                    Assert(!old.IsNull&&table.Cells[2,3].TextString=="180 × 100 × 12"&&HasOrdinate(old,"120")&&HasOrdinate(old,"75"),
                        "Detail table sketch contains the coordinates of the shaped cut",log);
                    AssemblyTableDrawing.UpdateSheetTables(db,tr,nodes);
                    Assert(table.GetBlockTableRecordId(2,1,0)==old,"Refreshing unchanged detail geometry reuses the sketch block",log);
                    var contour=nodes.Nodes.Single().Parts.Single().PolygonPlate.Outer;
                    contour[1].X=contour[2].X=200;
                    contour[5].X=contour[6].X=110;
                    AssemblyTableDrawing.UpdateSheetTables(db,tr,nodes);
                    var updated=table.GetBlockTableRecordId(2,1,0);
                    Assert(updated!=old&&table.Cells[2,3].TextString=="200 × 100 × 12"&&HasOrdinate(updated,"110")&&!HasOrdinate(updated,"120"),
                        "Refreshing the table replaces the sketch and recalculates cut coordinates in place",log);
#pragma warning restore CS0618
                    tr.Commit();
                }
            });
        }

        static void CheckContourLayout(List<string> log)
        {
            using(var db=new Database(true,true))WithDatabase(db,_=>{
                using(var tr=db.TransactionManager.StartTransaction())
                {
                    var mark=new AssemblyMark{Schema=34,AnnotationScale=20};
                    var seed=mark.AddPart(new PartDefinition{Name="Лист",Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=600,Width=400,Thickness=12}},new RigidPlacement());
                    var refs=AssemblyDrawing.Synchronize(db,tr,mark,true);AssemblyDrawing.Save(db,tr,mark);
                    var reference=AssemblyViews.Create(db,tr,mark,refs,new AssemblyViews.ViewData{Name="Layout",Frame=new RigidPlacement(),AnnotationScale=20,ParametricPrototype=true},Point3d.Origin);
                    var entry=AssemblyViews.Find(db,tr,mark).Single(e=>e.Reference.ObjectId==reference.ObjectId);
                    var dim=new ViewDimension{Kind=ViewDimensionKind.Horizontal,
                        AnchorA=new ViewAnchor{Kind=ViewAnchorKind.PartExtremum,InstanceId=seed.Id,Axis=0,Sign=-1},
                        AnchorB=new ViewAnchor{Kind=ViewAnchorKind.PartExtremum,InstanceId=seed.Id,Axis=0,Sign=1},OffsetY=400};
                    entry.Data.Dimensions.Add(dim);AssemblyViews.Rebuild(db,tr,mark,refs,entry,false);
                    // Emulate a pre-upgrade drawing with only old offset fields.
                    dim.Layout=null;AssemblyViews.Save(entry.Reference,tr,entry.Data);AssemblyDrawing.Save(db,tr,mark);
                    mark.Parts.Single().Plate.Width=800;AssemblyViews.Update(db,tr,mark,refs);
                    var native=AssemblyDrawing.ModelSpace(db,tr).Cast<ObjectId>().Where(id=>!id.IsErased)
                        .Select(id=>tr.GetObject(id,OpenMode.ForRead)).OfType<RotatedDimension>().Single();
                    Assert(Math.Abs(native.DimLinePoint.Y-1000)<1e-6,"Legacy dimension adopts the saved pre-edit contour on its first resize",log);
                    native.UpgradeOpen();native.DimLinePoint=new Point3d(native.DimLinePoint.X,1100,0);
                    mark.Parts.Single().Plate.Width=1000;AssemblyViews.Update(db,tr,mark,refs);
                    Assert(Math.Abs(native.DimLinePoint.Y-1300)<1e-6,"Native grip rebase preserves the new contour gap through the next resize",log);
                    AssemblyViews.Update(db,tr,mark,refs);
                    Assert(Math.Abs(native.DimLinePoint.Y-1300)<1e-6,"Repeated native view updates have no layout drift",log);
                    tr.Commit();
                }
            });
        }

        static void CheckGeneratedBlockCleanup(List<string> log)
        {
            using(var db=new Database(true,true))WithDatabase(db,_=>{
                using(var tr=db.TransactionManager.StartTransaction())
                {
                    var part=new PartDefinition{Name="Cleanup",Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=600,Width=400,Thickness=12}};
                    var active=AssemblyDrawing.Geometry(db,tr,part);
                    var reference=new BlockReference(Point3d.Origin,active);
                    AssemblyDrawing.ModelSpace(db,tr,OpenMode.ForWrite).AppendEntity(reference);tr.AddNewlyCreatedDBObject(reference,true);
                    var table=(BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForWrite);
                    var shell=new BlockTableRecord{Name="NA_VIEW_SHELL_"+Guid.NewGuid().ToString("N")};
                    table.Add(shell);tr.AddNewlyCreatedDBObject(shell,true);
                    var orphan=AssemblyDrawing.Geometry(db,tr,part);
                    GeneratedBlockCleanup.Run(db,tr);
                    Assert(orphan.IsErased&&!active.IsErased&&!shell.IsErased,"Cleanup removes orphan geometry and preserves live definitions and manual shells",log);
                    for(int i=0;i<8;i++)
                    {
                        part.Plate.Length+=20;
                        var previous=reference.BlockTableRecord;
                        AssemblyDrawing.Replace(reference,AssemblyDrawing.Geometry(db,tr,part));
                        GeneratedBlockCleanup.Run(db,tr);
                        Assert(previous.IsErased&&!reference.BlockTableRecord.IsErased,"Rebuild does not accumulate old geometry definition "+i,log);
                    }
                    Assert(table.Cast<ObjectId>().Where(id=>!id.IsErased).Select(id=>(BlockTableRecord)tr.GetObject(id,OpenMode.ForRead))
                        .Count(b=>GeneratedDefinitionNames.IsDisposable(b.Name))==1,"Generated definition count stays bounded after repeated replacement",log);
                    tr.Commit();
                }
            });
        }

        static void CheckArrayAnnotations(List<string> log)
        {
            using(var db=new Database(true,true))WithDatabase(db,_=>{
                using(var tr=db.TransactionManager.StartTransaction())
                {
                    var mark=new AssemblyMark{Schema=22,AnnotationScale=20};
                    var seed=mark.AddPart(new PartDefinition{Name="Анкер",Position="1",IncludeInSpec=true,Kind=PartKind.Pipe,
                        Pipe=new PipeShape{OuterDiameter=20,Thickness=2,Length=200}},new RigidPlacement());
                    mark.PlacementRules.Add(new PlacementRule{Kind=PlacementRuleKind.LinearArray,TargetInstanceId=seed.Id,ExprX="500",ExprCount="2"});
                    ParametricEngine.Solve(mark);
                    var refs=AssemblyDrawing.Synchronize(db,tr,mark,true);AssemblyDrawing.Save(db,tr,mark);
                    var reference=AssemblyViews.Create(db,tr,mark,refs,new AssemblyViews.ViewData{Name="Массив",Frame=new RigidPlacement(),AnnotationScale=20,ParametricPrototype=true},Point3d.Origin);
                    var entry=AssemblyViews.Find(db,tr,mark).Single(e=>e.Reference.ObjectId==reference.ObjectId);
                    var anchor=new ViewAnchor{Kind=ViewAnchorKind.PartExtremum,InstanceId=seed.Id,Axis=0,Sign=1};
                    var chain=new ViewDimension{Kind=ViewDimensionKind.Horizontal,AnchorA=anchor,OffsetY=100,Chain=new ViewDimensionChain{ArrayRuleId=mark.PlacementRules.Last().Id}};
                    var comb=new ViewLeader{Kind=ViewLeaderKind.Position,Target=KotNode.Core.Json.Copy(anchor),TargetArrayId=mark.PlacementRules.Last().Id,CombLanding=new Point2(-100,-100)};
                    entry.Data.Dimensions.Add(chain);entry.Data.Leaders.Add(comb);
                    AssemblyViews.Rebuild(db,tr,mark,refs,entry,false);
                    Func<List<Entity>> entities=()=>AssemblyDrawing.ModelSpace(db,tr).Cast<ObjectId>().Where(id=>!id.IsErased)
                        .Select(id=>tr.GetObject(id,OpenMode.ForRead) as Entity).Where(e=>ViewAnnotationDrawing.ReadTag(e,tr)?.ViewId==entry.Data.Id).ToList();
                    var nativeComb=entities().OfType<MLeader>().Single();
                    Func<int[]> branches=()=>nativeComb.GetLeaderIndexes().Cast<int>().SelectMany(i=>nativeComb.GetLeaderLineIndexes(i).Cast<int>()).ToArray();
                    Assert(entities().OfType<Dimension>().Count()==1&&branches().Length==2&&entities().All(e=>ViewAnnotationDrawing.ReadTag(e,tr)?.Kind!="comb"),"Comb teeth and rail are owned by one native MLeader with no external segments",log);
                    Assert(nativeComb.VerticesCount(branches()[0])==2&&nativeComb.VerticesCount(branches()[1])==3,
                        "Shared-cluster branches retain two-point primary and three-point comb paths",log);
                    Assert(branches().All(line=>nativeComb.GetLastVertex(line).DistanceTo(new Point3d(-100,-100,0))<1e-5)&&
                        nativeComb.GetVertex(branches()[1],1).DistanceTo(new Point3d(400,-100,0))<1e-5,
                        "Comb bend and shared tail are restored after head-first construction",log);
                    var points=branches().SelectMany(line=>Enumerable.Range(0,nativeComb.VerticesCount(line)).Select(i=>nativeComb.GetVertex(line,i))).ToArray();
                    var textBefore=nativeComb.TextLocation;var move=new Vector3d(70,45,0);
                    nativeComb.UpgradeOpen();nativeComb.TransformBy(Matrix3d.Displacement(move));
                    var after=branches().SelectMany(line=>Enumerable.Range(0,nativeComb.VerticesCount(line)).Select(i=>nativeComb.GetVertex(line,i))).ToArray();
                    Assert(after.Length==points.Length&&after.Zip(points,(a,b)=>a.DistanceTo(b+move)<1e-6).All(ok=>ok)&&nativeComb.TextLocation.DistanceTo(textBefore+move)<1e-6,"Native MOVE carries all comb vertices and its text immediately without regeneration",log);
                    var fixedTip=nativeComb.GetFirstVertex(branches()[1]);
                    var fixedTail=nativeComb.GetLastVertex(branches()[0]);
                    nativeComb.SetVertex(branches()[1],1,points[3]); // emulate a stale intermediate grip vertex
                    Assert(ViewAnnotationDrawing.RepairCombRail(nativeComb,branches())&&nativeComb.GetFirstVertex(branches()[1]).DistanceTo(fixedTip)<1e-6&&
                        Math.Abs(nativeComb.GetVertex(branches()[1],1).Y-fixedTail.Y)<1e-6&&Math.Abs(nativeComb.GetVertex(branches()[1],1).X-(fixedTip.X+fixedTail.X-nativeComb.GetFirstVertex(branches()[0]).X))<1e-6,
                        "Comb grip repair restores the rail without moving the arrow",log);
                    AssemblyViews.Rebuild(db,tr,mark,refs,entry);
                    Assert(Math.Abs(entry.Data.Leaders[0].CombLanding.X+30)<1e-5&&Math.Abs(entry.Data.Leaders[0].CombLanding.Y+55)<1e-5,"Moved comb shelf persists after associative regeneration",log);
                    var growDraft=KotNode.Core.Json.Copy(mark);growDraft.PlacementRules.Last().ExprCount="3";ParametricEngine.Solve(growDraft);
                    ParametricCommands.ApplyParameterDraft(db,tr,mark,growDraft,refs);
                    entry=AssemblyViews.Find(db,tr,mark).Single(e=>e.Reference.ObjectId==reference.ObjectId);
                    Assert(entities().OfType<Dimension>().Count()==2&&entities().OfType<MLeader>().Count()==1,"Native interval and tooth counts follow array growth",log);
                    var lastId=ArrayAnchors.Cells(mark.PlacementRules.Last()).Last();
                    var lastAnchor=KotNode.Core.Json.Copy(anchor);lastAnchor.InstanceId=lastId;
                    var direct=new ViewDimension{Kind=ViewDimensionKind.Horizontal,AnchorA=KotNode.Core.Json.Copy(anchor),AnchorB=lastAnchor,OffsetY=-200};
                    entry.Data.Dimensions.Add(direct);
                    var raw=ParametricViewDrawing.ComputeRawCurves(mark,entry.Data);
                    var edge=ViewLineOverrides.Chain(raw.Where(c=>c.InstanceId==lastId)).First();
                    entry.Data.Welds.AddRange(ViewWelds.CreateForChain(edge,ViewWeldStyle.Factory,ViewWeldSide.Both,6,true,Guid.NewGuid()));
                    AssemblyViews.Rebuild(db,tr,mark,refs,entry,false);
                    var draft=KotNode.Core.Json.Copy(mark);draft.PlacementRules.Last().ExprCount="2";ParametricEngine.Solve(draft);
                    ParametricCommands.ApplyParameterDraft(db,tr,mark,draft,refs);
                    entry=AssemblyViews.Find(db,tr,mark).Single(e=>e.Reference.ObjectId==reference.ObjectId);
                    Assert(!entities().OfType<Dimension>().Any(d=>ViewAnnotationDrawing.ReadTag(d,tr)?.AnnotationId==direct.Id),"Missing array cell hides its direct native dimension",log);
                    Assert(entry.Data.UnmatchedAnnotations==0&&entry.Data.UnmatchedWelds==0&&
                        entry.Data.Dimensions.Any(d=>d.Id==direct.Id)&&entry.Data.Welds.Any(w=>w.InstanceId==lastId),
                        "Dormant native dimension and weld keep their definitions without false lost-reference diagnostics",log);
                    draft=KotNode.Core.Json.Copy(mark);draft.PlacementRules.Last().ExprCount="3";ParametricEngine.Solve(draft);
                    ParametricCommands.ApplyParameterDraft(db,tr,mark,draft,refs);
                    entry=AssemblyViews.Find(db,tr,mark).Single(e=>e.Reference.ObjectId==reference.ObjectId);
                    Assert(ArrayAnchors.Cells(mark.PlacementRules.Last()).Last()==lastId&&entry.Data.UnmatchedWelds==0&&
                        entities().OfType<Dimension>().Any(d=>ViewAnnotationDrawing.ReadTag(d,tr)?.AnnotationId==direct.Id),"NAPARAMS-style pre-solved draft restores welds and direct native dimension with original cell ID",log);
                    entry.Data.Dimensions.RemoveAll(d=>d.Id==direct.Id);entry.Data.Welds.Clear();
                    AssemblyViews.Rebuild(db,tr,mark,refs,entry,false);
                    var dim=entities().OfType<RotatedDimension>().First();dim.UpgradeOpen();dim.DimLinePoint+=new Vector3d(0,25,0);
                    AssemblyViews.Rebuild(db,tr,mark,refs,entry);
                    Assert(entities().OfType<RotatedDimension>().All(d=>Math.Abs(d.DimLinePoint.Y-125)<1e-5),"Gripped child moves the complete chain baseline once",log);
                    var leader=entities().OfType<MLeader>().Single();leader.UpgradeOpen();leader.ArrowSymbolId=ObjectId.Null;
                    AssemblyViews.Rebuild(db,tr,mark,refs,entry);
                    Assert(leader.ArrowSymbolId.IsNull&&!entities().OfType<BlockReference>().Any(),"Manual arrow removal also updates comb teeth",log);
                    mark.AnnotationScale=50;entry.Data.AnnotationScale=50;AssemblyViews.Rebuild(db,tr,mark,refs,entry);
                    Assert(entities().OfType<Dimension>().All(d=>Math.Abs(d.Dimscale-50)<1e-6)&&Math.Abs(leader.ArrowSize-125)<1e-6,"Node scale controls native dimensions and comb arrow sizes",log);
                    entry.Data.Dimensions.Clear();entry.Data.Leaders.Clear();AssemblyViews.Rebuild(db,tr,mark,refs,entry,false);
                    Assert(entities().Count==0,"Deleting rules removes native chain, label, rail and teeth",log);
                    var repeated=new AnnotationRule{OwnerViewId=entry.Data.Id,SourceInstanceId=seed.Id,
                        Scope=new AnnotationScope{Kind=AnnotationScopeKind.Array,ArrayRuleId=mark.PlacementRules.Last().Id},
                        Template=new AnnotationTemplate{Dimension=new ViewDimension{OffsetY=70,
                            AnchorA=new ViewAnchor{Kind=ViewAnchorKind.PartExtremum,InstanceId=seed.Id,Axis=0,Sign=-1},
                            AnchorB=new ViewAnchor{Kind=ViewAnchorKind.PartExtremum,InstanceId=seed.Id,Axis=0,Sign=1}}}};
                    entry.Data.AnnotationRules.Add(repeated);AssemblyViews.Rebuild(db,tr,mark,refs,entry,false);
                    Assert(entities().OfType<Dimension>().Count()==3,"Explicit annotation rule creates three native dimensions",log);
                    var editedId=repeated.Members["1:0"].Id;
                    var edited=entities().OfType<RotatedDimension>().Single(d=>ViewAnnotationDrawing.ReadTag(d,tr)?.AnnotationId==editedId);
                    edited.UpgradeOpen();edited.DimLinePoint+=new Vector3d(0,31,0);
                    AssemblyViews.Rebuild(db,tr,mark,refs,entry);
                    Assert(Math.Abs(repeated.Members["1:0"].Content.Dimension.OffsetY-101)<1e-5&&repeated.Members["1:0"].Edits.Fields.Contains("OffsetY"),
                        "Native dimension grip becomes an individual rule override",log);
                    repeated.Members["2:0"].Suppressed=true;
                    AssemblyViews.Save(entry.Reference,tr,entry.Data);AssemblyDrawing.Save(db,tr,mark);
                    foreach(var count in new[]{2,4})
                    {
                        var countDraft=KotNode.Core.Json.Copy(mark);countDraft.PlacementRules.Last().ExprCount=count.ToString();ParametricEngine.Solve(countDraft);
                        ParametricCommands.ApplyParameterDraft(db,tr,mark,countDraft,refs);
                        entry=AssemblyViews.Find(db,tr,mark).Single(e=>e.Reference.ObjectId==reference.ObjectId);
                        repeated=entry.Data.AnnotationRules.Single(r=>r.Id==repeated.Id);
                    }
                    Assert(entities().OfType<Dimension>().Count()==3&&Math.Abs(repeated.Members["1:0"].Content.Dimension.OffsetY-101)<1e-5&&
                        !entities().OfType<Dimension>().Any(d=>ViewAnnotationDrawing.ReadTag(d,tr)?.AnnotationId==repeated.Members["2:0"].Id),
                        "Rule growth creates new native dimensions while retaining grips and deleted-cell exceptions",log);
                    repeated.Template.Dimension.OffsetY=140;AssemblyViews.Rebuild(db,tr,mark,refs,entry,false);
                    Assert(Math.Abs(repeated.Members["0:0"].Content.Dimension.OffsetY-140)<1e-5&&Math.Abs(repeated.Members["1:0"].Content.Dimension.OffsetY-101)<1e-5,
                        "Common template edits preserve individual native overrides",log);
                    var persisted=AssemblyViews.Find(db,tr,mark).Single(e=>e.Data.Id==entry.Data.Id).Data.AnnotationRules.Single();
                    Assert(persisted.OwnerViewId==entry.Data.Id&&persisted.Members["1:0"].Id==editedId&&persisted.Members["2:0"].Suppressed,
                        "Native DWG metadata preserves explicit rule ownership, IDs and exceptions",log);
                    entry.Data.AnnotationRules.Clear();AssemblyViews.Rebuild(db,tr,mark,refs,entry,false);
                    Assert(entities().Count==0,"Removing an explicit rule erases all its native results",log);
                    var support=mark.AddPart(new PartDefinition{Name="Опора соединений",Kind=PartKind.RectangularPlate,
                        Plate=new RectangularPlateShape{Length=2500,Width=200,Thickness=12}},new RigidPlacement());
                    refs=AssemblyDrawing.Synchronize(db,tr,mark,true);mark.Schema=Math.Max(mark.Schema,31);
                    var weldDefinition=new WeldDefinition{LegMm=5,Style=ViewWeldStyle.Factory};mark.WeldDefinitions.Add(weldDefinition);
                    var connectionRule=new WeldConnectionRule{SourcePrimaryId=seed.Id,SourceSecondaryId=support.Id,DefinitionId=weldDefinition.Id,FixedSecondaryId=support.Id,
                        PrimaryScope=new AnnotationScope{Kind=AnnotationScopeKind.Array,ArrayRuleId=mark.PlacementRules.Last().Id}};
                    mark.WeldConnectionRules.Add(connectionRule);
                    var weldEdge=ParametricViewDrawing.ComputeRawCurves(mark,entry.Data).First(c=>c.InstanceId==seed.Id&&ViewLineOverrides.HasSource(c));
                    var weldPresentation=new AnnotationRule{Schema=2,OwnerViewId=entry.Data.Id,SourceInstanceId=seed.Id,ConnectionRuleId=connectionRule.Id,Scope=KotNode.Core.Json.Copy(connectionRule.PrimaryScope),
                        Template=new AnnotationTemplate{Weld=new ViewWeldOverlay{InstanceId=seed.Id,SourceKey=weldEdge.SourceKey,DefinitionId=weldDefinition.Id}}};
                    entry.Data.AnnotationRules.Add(weldPresentation);AssemblyViews.Rebuild(db,tr,mark,refs,entry,false);
                    var logicalWeld=AnnotationRules.Expand(mark,entry.Data.Id,new[]{weldPresentation},false).Welds.Single(w=>w.ConnectionSlotKey=="3:0");
                    entry.Data.Leaders.Add(new ViewLeader{Kind=ViewLeaderKind.Weld,Target=WeldConnections.Anchor(logicalWeld),LandingOffsetX=80,LandingOffsetY=80});
                    var automaticWeldLeader=new ViewLeader{Kind=ViewLeaderKind.Weld,Target=WeldConnections.Anchor(logicalWeld),TargetConnectionRuleId=connectionRule.Id,CombLanding=new Point2(80,80)};
                    entry.Data.Leaders.Add(automaticWeldLeader);
                    AssemblyViews.Rebuild(db,tr,mark,refs,entry,false);
                    Assert(entities().OfType<MLeader>().Count()==2&&entry.Data.UnmatchedWelds==0&&entry.Data.UnmatchedAnnotations==0,
                        "Logical connection produces native weld graphics and an independent leader",log);
                    AssemblyViews.Save(entry.Reference,tr,entry.Data);AssemblyDrawing.Save(db,tr,mark);
                    foreach(var count in new[]{2,5})
                    {
                        var countDraft=KotNode.Core.Json.Copy(mark);countDraft.PlacementRules.Last().ExprCount=count.ToString();ParametricEngine.Solve(countDraft);
                        ParametricCommands.ApplyParameterDraft(db,tr,mark,countDraft,refs);
                        entry=AssemblyViews.Find(db,tr,mark).Single(e=>e.Reference.ObjectId==reference.ObjectId);
                        weldPresentation=entry.Data.AnnotationRules.Single(r=>r.Id==weldPresentation.Id);
                        Assert(AnnotationRules.Expand(mark,entry.Data.Id,new[]{weldPresentation},false).Welds.Count==count&&entry.Data.UnmatchedWelds==0&&entry.Data.UnmatchedAnnotations==0&&
                            entities().OfType<MLeader>().Count()==(count==2?1:2),"Native weld rule grows and restores its logical leader at count "+count,log);
                        var combEntity=entities().OfType<MLeader>().Single(l=>ViewAnnotationDrawing.ReadTag(l,tr)?.AnnotationId==automaticWeldLeader.Id);
                        Assert(combEntity.GetLeaderIndexes().Cast<int>().Sum(i=>combEntity.GetLeaderLineIndexes(i).Count)==count,
                            "Native automatic weld comb follows the connection count "+count,log);
                    }
                    entry.Data.Leaders.Clear();AssemblyViews.Rebuild(db,tr,mark,refs,entry,false);
                    Assert(AnnotationRules.Expand(mark,entry.Data.Id,new[]{weldPresentation},false).Welds.Count==5,
                        "Removing a native weld leader leaves all repeated welds intact",log);
                    entry.Data.AnnotationRules.Add(repeated);
                    AssemblyViews.Rebuild(db,tr,mark,refs,entry,false);
                    entry.Data.IncludedPartIds=new List<Guid>{support.PartId};
                    AssemblyViews.Rebuild(db,tr,mark,refs,entry);
                    Assert(entities().OfType<Dimension>().Count()==0&&entry.Data.UnmatchedWelds==0&&entry.Data.UnmatchedAnnotations==0,
                        "View composition omission hides repeated dimensions and two-part welds without losing bindings",log);
                    entry.Data.IncludedPartIds=null;AssemblyViews.Rebuild(db,tr,mark,refs,entry);
                    Assert(entities().OfType<Dimension>().Count()==4&&repeated.Members["1:0"].Edits.Fields.Contains("OffsetY"),
                        "Restoring view composition returns native dimensions and their saved manual edits",log);
                    AnnotationRuleDiagnostics.Suppress(repeated,"4:0",true);AssemblyViews.Rebuild(db,tr,mark,refs,entry,false);
                    Assert(entities().OfType<Dimension>().Count()==3,"Editor suppression removes exactly one generated native dimension",log);
                    AnnotationRuleDiagnostics.Reset(repeated,"4:0",false);AssemblyViews.Rebuild(db,tr,mark,refs,entry,false);
                    Assert(entities().OfType<Dimension>().Count()==4,"Editor reset restores only the selected native rule member",log);
                    var lineRule=new AnnotationRule{OwnerViewId=entry.Data.Id,SourceInstanceId=seed.Id,
                        Scope=new AnnotationScope{Kind=AnnotationScopeKind.Array,ArrayRuleId=mark.PlacementRules.Last().Id},
                        Template=new AnnotationTemplate{Line=new ViewLineOverride{InstanceId=seed.Id,SourceKey=weldEdge.SourceKey,Mode=ViewLineMode.Suppressed,Scope=ViewLineScope.Fragment,From=.2,To=.8}}};
                    entry.Data.AnnotationRules.Add(lineRule);AssemblyViews.Rebuild(db,tr,mark,refs,entry,false);
                    Assert(lineRule.Members.Count==5&&entry.Data.UnmatchedLineOverrides==0,"Repeated fragment line rules match every current array instance",log);
                    tr.Commit();
                }
            });
        }

        static void CheckRuleRecovery(List<string> log)
        {
            using(var db=new Database(true,true))WithDatabase(db,_=>{
                var ids=new List<Guid>();
                using(var tr=db.TransactionManager.StartTransaction())
                {
                    var mark=new AssemblyMark{Schema=31};
                    var seed=mark.AddPart(new PartDefinition{Name="Пластина",Kind=PartKind.RectangularPlate,
                        Plate=new RectangularPlateShape{Length=120,Width=80,Thickness=8}},new RigidPlacement());
                    var refs=AssemblyDrawing.Synchronize(db,tr,mark,true);AssemblyDrawing.Save(db,tr,mark);
                    for(int n=0;n<2;n++)
                    {
                        var data=new AssemblyViews.ViewData{Name="Восстановление "+n,Frame=new RigidPlacement(),ParametricPrototype=true,AnnotationScale=20};
                        data.AnnotationRules.Add(new AnnotationRule{OwnerViewId=data.Id,SourceInstanceId=seed.Id,Scope=new AnnotationScope{InstanceId=seed.Id},
                            Template=new AnnotationTemplate{Dimension=new ViewDimension{OffsetY=70,
                                AnchorA=new ViewAnchor{Kind=ViewAnchorKind.PartExtremum,InstanceId=seed.Id,Axis=0,Sign=-1},
                                AnchorB=new ViewAnchor{Kind=ViewAnchorKind.PartExtremum,InstanceId=seed.Id,Axis=0,Sign=1}}}});
                        AssemblyViews.Create(db,tr,mark,refs,data,new Point3d(n*500,0,0));ids.Add(data.Id);
                    }
                    var entries=AssemblyViews.Find(db,tr,mark);
                    foreach(var entry in entries)
                    {
                        var dim=AssemblyDrawing.ModelSpace(db,tr).Cast<ObjectId>().Where(id=>!id.IsErased)
                            .Select(id=>tr.GetObject(id,OpenMode.ForRead) as Entity).OfType<RotatedDimension>()
                            .Single(d=>ViewAnnotationDrawing.ReadTag(d,tr)?.ViewId==entry.Data.Id);
                        dim.UpgradeOpen();dim.DimLinePoint+=new Vector3d(0,31,0);
                    }
                    AnnotationCommands.CaptureRuleOffsets(db,tr,entries);
                    foreach(var entry in entries)
                    {
                        var rule=entry.Data.AnnotationRules.Single();var member=rule.Members.Single();
                        Assert(member.Value.Edits.Fields.Contains("OffsetY")&&Math.Abs(member.Value.Edits.Values.Dimension.OffsetY-101)<1e-6,
                            "Global rule mutation captures manual dimension grips on every view before resetting bindings",log);
                        AnnotationRuleDiagnostics.Reset(rule,member.Key,true);entry.Data.SourceHash="";
                        if(entry.Data.Id==ids[0]){entry.Data.FrameAnchorId=Guid.NewGuid();entry.Data.RelativeFrame=new RigidPlacement();}
                        AssemblyViews.Save(entry.Reference,tr,entry.Data);
                    }
                    tr.Commit();
                }
                var errors=AnnotationCommands.RebuildRuleEdits(db,ids);
                Assert(errors.Count==1,"Broken plane rolls back only its graphic rebuild; the other view still updates",log);
                using(var tr=db.TransactionManager.StartTransaction())
                {
                    var mark=AssemblyDrawing.Load(db,tr);var entries=AssemblyViews.Find(db,tr,mark);
                    var broken=entries.Single(e=>e.Data.Id==ids[0]);var healthy=entries.Single(e=>e.Data.Id==ids[1]);
                    Assert(broken.Data.SourceHash==""&&healthy.Data.SourceHash==AssemblyViews.Signature(mark),
                        "Failed rebuild retains saved repair metadata and stale state while healthy view is stamped current",log);
                    broken.Data.FrameAnchorId=null;broken.Data.RelativeFrame=null;AssemblyViews.Save(broken.Reference,tr,broken.Data);tr.Commit();
                }
                Assert(AnnotationCommands.RebuildRuleEdits(db,new[]{ids[0]}).Count==0,"Saved view repair can be completed after restoring its plane",log);
                using(var tr=db.TransactionManager.StartTransaction())
                {
                    var mark=AssemblyDrawing.Load(db,tr);var entries=AssemblyViews.Find(db,tr,mark);
                    Assert(entries.All(e=>Math.Abs(e.Data.AnnotationRules.Single().Members.Values.Single().Content.Dimension.OffsetY-101)<1e-6),
                        "Independent view rebuilds preserve captured manual offsets after a binding reset",log);
                    var owner=entries[0];var primary=mark.Instances[0];
                    var secondary=mark.AddPart(new PartDefinition{Name="Опора",Kind=PartKind.RectangularPlate,
                        Plate=new RectangularPlateShape{Length=200,Width=200,Thickness=20}},new RigidPlacement());
                    var definition=new WeldDefinition();mark.WeldDefinitions.Add(definition);
                    var root=new WeldConnectionRule{SourcePrimaryId=primary.Id,SourceSecondaryId=secondary.Id,FixedSecondaryId=secondary.Id,
                        DefinitionId=definition.Id,PrimaryScope=new AnnotationScope{InstanceId=primary.Id}};mark.WeldConnectionRules.Add(root);
                    var rule=new AnnotationRule{Schema=2,ConnectionRuleId=root.Id,OwnerViewId=owner.Data.Id,SourceInstanceId=primary.Id,
                        Scope=KotNode.Core.Json.Copy(root.PrimaryScope),Template=new AnnotationTemplate{Weld=new ViewWeldOverlay{InstanceId=primary.Id,SourceKey="edge"}}};
                    var weld=AnnotationRules.Expand(mark,owner.Data.Id,new[]{rule},false).Welds.Single();
                    var member=new AnnotationRuleMember{Id=weld.Id};rule.Members.Add(weld.ConnectionSlotKey,member);owner.Data.AnnotationRules.Add(rule);
                    var source=new WeldContext.Source{Owner=owner,Weld=KotNode.Core.Json.Copy(weld),OriginalWeld=KotNode.Core.Json.Copy(weld),RuleMember=member};
                    source.Weld.OffsetMm=19;WeldContext.Capture(source);
                    Assert(member.Edits.Fields.Contains("OffsetMm")&&member.Edits.Values.Weld.OffsetMm==19,
                        "Weld editing restores an absent runtime baseline after a failed view rebuild",log);
                }
            });
        }

        static BlockReference ReviewBlock(Database db,Transaction tr,Point3d at)
        {
            var blocks=(BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForWrite);
            var definition=new BlockTableRecord{Name="REVIEW_"+Guid.NewGuid().ToString("N")};
            var id=blocks.Add(definition);tr.AddNewlyCreatedDBObject(definition,true);
            var line=new Line(Point3d.Origin,new Point3d(10,0,0));definition.AppendEntity(line);tr.AddNewlyCreatedDBObject(line,true);
            var reference=new BlockReference(at,id);AssemblyDrawing.ModelSpace(db,tr,OpenMode.ForWrite).AppendEntity(reference);tr.AddNewlyCreatedDBObject(reference,true);
            return reference;
        }
        static ObjectId ReviewDimension(Database db,Transaction tr,AssemblyMark mark,AssemblyViews.Entry entry)
        {
            var edge=ParametricViewDrawing.ComputeRawCurves(mark,entry.Data).First(c=>!c.Circular&&!string.IsNullOrEmpty(c.SourceKey)&&Math.Abs(c.SourceTo-c.SourceFrom)>1e-6&&Math.Pow(c.X1-c.X0,2)+Math.Pow(c.Y1-c.Y0,2)>100);
            var dim=new ViewDimension{Kind=ViewDimensionKind.Aligned,OffsetY=-80,
                AnchorA=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=edge.InstanceId,SourceKey=edge.SourceKey,Param=edge.SourceFrom},
                AnchorB=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=edge.InstanceId,SourceKey=edge.SourceKey,Param=edge.SourceTo}};
            entry.Data.Dimensions.Add(dim);
            AssemblyViews.Rebuild(db,tr,mark,AssemblyDrawing.Synchronize(db,tr,mark),entry);
            return AssemblyDrawing.ModelSpace(db,tr).Cast<ObjectId>().Single(id=>!id.IsErased&&ViewAnnotationDrawing.ReadTag(tr.GetObject(id,OpenMode.ForRead) as Entity,tr)?.AnnotationId==dim.Id);
        }

        [CommandMethod("NAE2ETEST",CommandFlags.Modal)]
        public void RunE2E()
        {
            string reportPath=Path.Combine(Path.GetTempPath(),"kotnode_e2e_report.txt");
            var log=new List<string>();
            var doc=AcApp.DocumentManager.MdiActiveDocument;
            try
            {
                if(doc==null)throw new InvalidOperationException("No active AutoCAD document.");
                var db=doc.Database;
                db.Insunits=UnitsValue.Millimeters;

                // Regression 0.3.30: selecting MTextContent does not create native
                // text. Styling a fresh leader must never read the null pointer.
                using(var leaderDb=new Database(true,true))
                WithDatabase(leaderDb,_=>{
                    using(var tr=leaderDb.TransactionManager.StartTransaction())
                    {
                        CadPalette.Ensure(leaderDb,tr);
                        var leader=new MLeader();leader.SetDatabaseDefaults(leaderDb);
                        leader.ContentType=ContentType.MTextContent;
                        AssemblyDrawing.ModelSpace(leaderDb,tr,OpenMode.ForWrite).AppendEntity(leader);tr.AddNewlyCreatedDBObject(leader,true);
                        CadPalette.Leader(leader);
                        using(var content=new MText{Contents="palette regression",ColorIndex=0})leader.MText=content;
                        var arrow=leader.ArrowSymbolId;
                        CadPalette.Leader(leader);
                        using(var content=leader.MText)
                            Assert(content.Contents=="palette regression"&&leader.ArrowSymbolId==arrow&&leader.ColorIndex==256,
                                "Styling an empty native MLeader is safe and preserves assigned text and arrow",log);
                        tr.Commit();
                    }
                });

                CheckContourLayout(log);
                CheckFamilyPresentation(log);
                CheckSheetDetailTable(log);
                CheckGeneratedBlockCleanup(log);
                CheckArrayAnnotations(log);
                CheckRuleRecovery(log);

                // --- TEST 1: All 6 ACIS Solid3d part types + Views + Hatch + Line Overrides + Welds + Annotations + Tables ---
                using(var scratch=new Database(true,true))
                WithDatabase(scratch,_=>{
                    scratch.Insunits=UnitsValue.Millimeters;
                    using(var tr=scratch.TransactionManager.StartTransaction())
                    {
                        var mark=new AssemblyMark{Code="E2E-ALL",Name="Тест всех 6 типов деталей"};
                        var pipe=new PartDefinition{Name="Труба",Position="",Material="С245",IncludeInSpec=false,Kind=PartKind.Pipe,Pipe=new PipeShape{OuterDiameter=200,Thickness=10,Length=400}};
                        var pipeInst=mark.AddPart(pipe,new RigidPlacement{Origin=new Vector3(0,0,0)});

                        var plate=new PartDefinition{Name="Пластина",Position="1",Material="С255",IncludeInSpec=true,Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=300,Width=150,Thickness=12}};
                        var plateInst=mark.AddPart(plate,new RigidPlacement{Origin=new Vector3(150,-75,50)});

                        var poly=new PartDefinition
                        {
                            Name="Фасонка",Position="2",Material="С255",IncludeInSpec=true,Kind=PartKind.PolygonPlate,
                            PolygonPlate=new PolygonPlateShape
                            {
                                Thickness=12,
                                Corners=new List<PlateCorner>{new PlateCorner{VertexIndex=1,Size=10},new PlateCorner{VertexIndex=2,Kind=PlateCornerKind.RectangularRelief,Size=15},new PlateCorner{VertexIndex=4,Kind=PlateCornerKind.Fillet,Size=10}},
                                Outer=new List<Point2>{new Point2(0,0),new Point2(200,0),new Point2(200,120),new Point2(80,120),new Point2(80,60),new Point2(0,60)},
                                Holes=new List<List<Point2>>{new List<Point2>{new Point2(110,20),new Point2(160,20),new Point2(160,50),new Point2(110,50)}},
                                RoundHoles=new List<RoundHole>{new RoundHole{Center=new Point2(40,30),Radius=12}}
                            }
                        };
                        mark.AddPart(poly,new RigidPlacement{Origin=new Vector3(-350,-60,0)});

                        var curved=new PartDefinition{Name="Накладка",Position="3",Material="С255",IncludeInSpec=true,Kind=PartKind.CurvedPlate,CurvedPlate=new CurvedPlateShape{InnerRadius=100,Thickness=10,Length=200,AngleRadians=Math.PI/3}};
                        var curvedInst=mark.AddPart(curved,new RigidPlacement{Origin=new Vector3(0,0,100)});

                        var beam=new PartDefinition{Name="Двутавр 30Б2",Position="",Material="С255",IncludeInSpec=false,Kind=PartKind.IBeam,IBeam=BeamCatalog.Create("30Б2",500),FlangeNotches=new List<BeamFlangeNotch>{new BeamFlangeNotch{Length=80,Width=10,Offset=100}}};
                        mark.AddPart(beam,new RigidPlacement{Origin=new Vector3(0,400,0)});

                        var rebar=new PartDefinition{Name="Стержень Ø16",Position="4",Material="А500С",IncludeInSpec=true,Kind=PartKind.Rebar,Rebar=new RebarShape{
                            Diameter=16,
                            Points=new List<Vector3>{new Vector3(0,0,0),new Vector3(150,0,0),new Vector3(150,150,0),new Vector3(150,150,120)},
                            BendRadii=new List<double>{48,48}}};
                        mark.AddPart(rebar,new RigidPlacement{Origin=new Vector3(-200,300,0)});

                        var refs=new Dictionary<Guid,BlockReference>();
                        foreach(var inst in mark.Instances)
                        {
                            var def=mark.Parts.Single(p=>p.Id==inst.PartId);
                            var geom=AssemblyDrawing.Geometry(scratch,tr,def);
                            var btr=(BlockTableRecord)tr.GetObject(geom,OpenMode.ForRead);
                            int solids=btr.Cast<ObjectId>().Count(id=>!id.IsErased&&tr.GetObject(id,OpenMode.ForRead) is Solid3d);
                            Assert(solids>=1,"ACIS Solid3d created for "+def.Kind+" ("+solids+" solid(s))",log);
                            if(def.Kind==PartKind.PolygonPlate)
                            {
                                double native=btr.Cast<ObjectId>().Select(id=>tr.GetObject(id,OpenMode.ForRead) as Solid3d).Where(s=>s!=null).Sum(s=>s.MassProperties.Volume);
                                double analytic=def.PolygonPlate.NetAreaMm2()*def.PolygonPlate.Thickness;
                                Assert(Math.Abs(native-analytic)<Math.Max(1e-5,analytic*1e-8),"ACIS rounded-plate volume matches analytic area",log);
                            }
                            if(def.Kind==PartKind.IBeam&&BeamFlangeNotches.HasCuts(def))
                            {
                                var b=def.IBeam;
                                double geometric=2*b.Width*b.FlangeThickness+(b.Height-2*b.FlangeThickness)*b.WebThickness+(4-Math.PI)*b.RootRadius*b.RootRadius;
                                double expected=geometric*b.Length-def.FlangeNotches.Sum(c=>c.Width*b.FlangeThickness*(BeamFlangeNotches.End(def,c)-BeamFlangeNotches.Start(def,c)));
                                double native=btr.Cast<ObjectId>().Select(id=>tr.GetObject(id,OpenMode.ForRead) as Solid3d).Where(s=>s!=null).Sum(s=>s.MassProperties.Volume);
                                Assert(Math.Abs(native-expected)<Math.Max(1e-4,expected*1e-8),"ACIS flange-notch volume matches nominal geometry minus local box",log);
                            }
                            refs[inst.Id]=AssemblyDrawing.Insert(scratch,tr,mark,inst,geom);
                        }
                        AssemblyDrawing.Save(scratch,tr,mark);
                        var synced=AssemblyDrawing.Synchronize(scratch,tr,mark);
                        Assert(synced.Count==6,"Synchronize matched all 6 ACIS instances",log);

                        // Build Top View + Cross Section (real Hatch.EvaluateHatch + Polyline Plinegen!)
                        var topData=new AssemblyViews.ViewData{Name="Вид сверху",Frame=new RigidPlacement(),Hidden=true,AnnotationScale=20,ParametricPrototype=true};
                        AssemblyViews.Create(scratch,tr,mark,refs,topData,new Point3d(1500,0,0));
                        var secData=new AssemblyViews.ViewData{Name="1-1",Frame=new RigidPlacement{Origin=new Vector3(0,0,150)},IsSection=true,FullCut=true,Hidden=true,AnnotationScale=20,ParametricPrototype=true};
                        AssemblyViews.Create(scratch,tr,mark,refs,secData,new Point3d(3000,0,0));

                        var views=AssemblyViews.Find(scratch,tr,mark);
                        Assert(views.Count==2,"Created Top view and Cross section view with NA_VIEW_SHELL",log);

                        // Verify Hatch + Polyline inside section block
                        var secEntry=views.Single(v=>v.Data.Name=="1-1");
                        var secChild=ViewShell.RequireUnchanged(tr,secEntry);
                        var secBtr=(BlockTableRecord)tr.GetObject(secChild.BlockTableRecord,OpenMode.ForRead);
                        int hatchCount=secBtr.Cast<ObjectId>().Count(id=>!id.IsErased&&tr.GetObject(id,OpenMode.ForRead) is Hatch);
                        int polyCount=secBtr.Cast<ObjectId>().Count(id=>!id.IsErased&&tr.GetObject(id,OpenMode.ForRead) is Polyline p&&p.Plinegen);
                        Assert(hatchCount>=2,"Native AutoCAD Hatch.EvaluateHatch succeeded ("+hatchCount+" hatches across cut parts)",log);
                        Assert(polyCount>=1,"Merged Polyline with Plinegen=true created ("+polyCount+" polylines)",log);

                        // Stage 4.1: Apply LineOverrides + Welds + Stage 5 Annotations (Dims, Position Leader, Weld Leader, Axis, SectionMark)
                        var topEntry=views.Single(v=>v.Data.Name=="Вид сверху");
                        Assert(FamilyManualGraphics.Export(scratch,tr,topEntry)==null,
                            "Family save accepts a generated view with zero manual entities",log);
                        var emptyShell=(BlockTableRecord)tr.GetObject(topEntry.Reference.BlockTableRecord,OpenMode.ForWrite);
                        var exportProbe=new Line(Point3d.Origin,new Point3d(10,0,0));
                        emptyShell.AppendEntity(exportProbe);tr.AddNewlyCreatedDBObject(exportProbe,true);
                        Assert(!string.IsNullOrEmpty(FamilyManualGraphics.Export(scratch,tr,topEntry)),
                            "Family save exports a single manual entity",log);
                        exportProbe.Erase();
                        Assert(FamilyManualGraphics.Export(scratch,tr,topEntry)==null,
                            "Family save skips erased manual entities without an empty-array constructor",log);
                        FamilyManualGraphics.Import(scratch,tr,topEntry.Reference,null);
                        Assert(emptyShell.Cast<ObjectId>().Count(id=>!id.IsErased)==1,
                            "Import of an empty manual payload preserves only the generated child",log);
                        var chains=ParametricViewDrawing.ComputeChains(mark,topEntry.Data);
                        Assert(chains.Count>10&&chains.All(ViewLineOverrides.HasSource),"All displayed chains have semantic SourceKey ("+chains.Count+")",log);
                        var batch=Guid.NewGuid();
                        var plateChain=chains.First(c=>c.InstanceId==plateInst.Id&&!c.Hidden);
                        topEntry.Data.LineOverrides.AddRange(ViewLineOverrides.CreateForChain(plateChain,ViewLineMode.Hidden,false,batch));
                        var weldList=ViewWelds.CreateForChain(plateChain,ViewWeldStyle.Site,ViewWeldSide.Left,8,false,batch);
                        topEntry.Data.Welds.AddRange(weldList);

                        var snapA=ViewAnnotations.SnapAnchor(chains,plateChain.Segments[0].X0,plateChain.Segments[0].Y0,5.0);
                        var snapB=ViewAnnotations.SnapAnchor(chains,plateChain.Segments[0].X1,plateChain.Segments[0].Y1,5.0);
                        var pipeRim=chains.First(c=>c.InstanceId==pipeInst.Id&&c.IsFullLoop);
                        var snapCenter=ViewAnnotations.SnapAnchor(chains,0,0,20.0,true);
                        Assert(snapA!=null&&snapB!=null&&snapCenter!=null,"Semantic anchors resolved on live view",log);

                        topEntry.Data.Dimensions.Add(new ViewDimension{Kind=ViewDimensionKind.Horizontal,AnchorA=snapA.Anchor,AnchorB=snapB.Anchor,OffsetY=-50});
                        topEntry.Data.Dimensions.Add(new ViewDimension{Kind=ViewDimensionKind.Diameter,AnchorA=snapCenter.Anchor,OffsetX=140,OffsetY=140});
                        topEntry.Data.Leaders.Add(new ViewLeader{Kind=ViewLeaderKind.Position,Target=snapB.Anchor,LandingOffsetX=60,LandingOffsetY=60});
                        topEntry.Data.Leaders.Add(new ViewLeader{Kind=ViewLeaderKind.Weld,Target=new ViewAnchor{Kind=ViewAnchorKind.WeldMidpoint,WeldId=weldList[0].Id},LandingOffsetX=-60,LandingOffsetY=60});
                        topEntry.Data.Axes.Add(new ViewAxisMark{Center=snapCenter.Anchor});
                        topEntry.Data.SectionCallouts.Add(new ViewSectionCallout{Start=snapA.Anchor,End=snapB.Anchor,TargetViewId=secEntry.Data.Id,Label="1-1"});

                        AssemblyViews.Rebuild(scratch,tr,mark,refs,topEntry);
                        Assert(topEntry.Data.UnmatchedLineOverrides==0&&topEntry.Data.UnmatchedWelds==0&&topEntry.Data.UnmatchedAnnotations==0,
                            "Rebuild applied overrides, welds, and annotations with 0 unmatched",log);

                        var ms=AssemblyDrawing.ModelSpace(scratch,tr);
                        int dimCount=ms.Cast<ObjectId>().Count(id=>!id.IsErased&&tr.GetObject(id,OpenMode.ForRead) is Dimension);
                        int mlCount=ms.Cast<ObjectId>().Count(id=>!id.IsErased&&tr.GetObject(id,OpenMode.ForRead) is MLeader);
                        Assert(dimCount==2&&mlCount==2,"Native ModelSpace Dimensions ("+dimCount+") and MLeaders ("+mlCount+") created",log);

                        // Mutate part position "1" -> "99" & rebuild: verify in-place MLeader text update!
                        mark.Parts.Single(p=>p.Id==plate.Id).Position="99";
                        AssemblyViews.Rebuild(scratch,tr,mark,refs,topEntry);
                        var posLeaders=ms.Cast<ObjectId>().Where(id=>!id.IsErased)
                            .Select(id=>tr.GetObject(id,OpenMode.ForRead) as MLeader)
                            .Where(ml=>ml!=null&&ml.MText!=null).Select(ml=>ml.MText.Contents).ToList();
                        Assert(posLeaders.Any(t=>t=="99"),"In-place MLeader text updated dynamically to '99'",log);
                        Assert(posLeaders.Any(t=>t=="8"),"SPDS weld leader formatted numeric leg k=8",log);

                        // Annotation regressions require native AutoCAD: leader attachments,
                        // an independently movable weld tip, and deleting one tagged entity.
                        var weldAnnotation=topEntry.Data.Leaders.Single(l=>l.Kind==ViewLeaderKind.Weld);
                        var nativeWeld=ms.Cast<ObjectId>().Where(id=>!id.IsErased)
                            .Select(id=>tr.GetObject(id,OpenMode.ForRead)).OfType<MLeader>()
                            .Single(ml=>ViewAnnotationDrawing.ReadTag(ml,tr)?.AnnotationId==weldAnnotation.Id);
                        var weldArrowBlock=(BlockTableRecord)tr.GetObject(nativeWeld.ArrowSymbolId,OpenMode.ForRead);
                        var weldArrowEntities=weldArrowBlock.Cast<ObjectId>().Select(id=>tr.GetObject(id,OpenMode.ForRead)).ToList();
                        Assert(weldArrowBlock.Name=="NA_WELD_FILLED_ARROW_2"&&weldArrowEntities.OfType<Solid>().Count()==1&&weldArrowEntities.OfType<Line>().Count()==1,
                            "Weld leader uses a dedicated filled half-arrow block",log);
                        var arrowSolid=weldArrowEntities.OfType<Solid>().Single();
                        var arrowPoints=Enumerable.Range(0,4).Select(i=>arrowSolid.GetPointAt((short)i)).ToList();
                        Assert(arrowPoints.All(p=>p.X<=1e-8&&p.Y>=-1e-8)&&arrowPoints.Any(p=>p.Y>0.1)&&arrowPoints.Any(p=>p.DistanceTo(Point3d.Origin)<1e-8),
                            "Filled weld arrow stays on one side of the leader axis with tip at origin",log);
                        var weldStem=weldArrowEntities.OfType<Line>().Single();
                        Assert(Math.Abs(weldStem.StartPoint.Y)<1e-8&&Math.Abs(weldStem.EndPoint.Y)<1e-8&&
                            weldStem.StartPoint.X>=-.34&&weldStem.EndPoint.X<=-1,
                            "Weld arrow includes overlapping axial connection to native leader",log);
                        var nativePosition=ms.Cast<ObjectId>().Where(id=>!id.IsErased)
                            .Select(id=>tr.GetObject(id,OpenMode.ForRead)).OfType<MLeader>()
                            .Single(ml=>ViewAnnotationDrawing.ReadTag(ml,tr)?.AnnotationId==topEntry.Data.Leaders.Single(l=>l.Kind==ViewLeaderKind.Position).Id);
                        var dotBlock=(BlockTableRecord)tr.GetObject(nativePosition.ArrowSymbolId,OpenMode.ForRead);
                        var dotStem=dotBlock.Cast<ObjectId>().Select(id=>tr.GetObject(id,OpenMode.ForRead)).OfType<Line>().Single();
                        Assert(dotBlock.Name=="NA_POSITION_DOT_2"&&dotStem.StartPoint.X>=-.16&&dotStem.EndPoint.X<=-1&&
                            Math.Abs(dotStem.StartPoint.Y)<1e-8&&Math.Abs(dotStem.EndPoint.Y)<1e-8,
                            "Position dot connects to native leader without gap",log);
                        // Simulate a native Properties change to the weld leader arrowhead.
                        nativeWeld.UpgradeOpen();nativeWeld.ArrowSymbolId=nativePosition.ArrowSymbolId;
                        var selectedArrow=nativeWeld.ArrowSymbolId;
                        AssemblyViews.Rebuild(scratch,tr,mark,refs,topEntry);
                        AssemblyViews.Rebuild(scratch,tr,mark,refs,topEntry);
                        Assert(nativeWeld.ArrowSymbolId==selectedArrow&&weldAnnotation.HasArrowOverride&&
                            KotNode.Core.Json.Copy(weldAnnotation).ArrowBlockHandle==selectedArrow.Handle.ToString(),
                            "Manual native arrow type survives repeated rebuilds and serialization",log);
                        weldAnnotation.HasArrowOverride=false;weldAnnotation.ArrowBlockHandle=null;
                        var angular=new ViewDimension{Kind=ViewDimensionKind.Angular,Vertex=snapCenter.Anchor,
                            AnchorA=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=pipeRim.InstanceId,SourceKey=pipeRim.SourceKey,Param=0},
                            AnchorB=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=pipeRim.InstanceId,SourceKey=pipeRim.SourceKey,Param=.125},OffsetX=80,OffsetY=40};
                        topEntry.Data.Dimensions.Add(angular);
                        var breakLine=new ViewBreak{A=angular.AnchorA,B=angular.AnchorB};topEntry.Data.Breaks.Add(breakLine);
                        AssemblyViews.Rebuild(scratch,tr,mark,refs,topEntry);
                        var nativeAngular=ms.Cast<ObjectId>().Where(id=>!id.IsErased).Select(id=>tr.GetObject(id,OpenMode.ForRead))
                            .OfType<Point3AngularDimension>().Single(d=>ViewAnnotationDrawing.ReadTag(d,tr)?.AnnotationId==angular.Id);
                        Assert(nativeAngular!=null&&topEntry.Data.UnmatchedAnnotations==0,"Native associative angular dimension and S-break rebuilt",log);
                        topEntry.Data.Dimensions.Remove(angular);topEntry.Data.Breaks.Remove(breakLine);
                        AssemblyViews.Rebuild(scratch,tr,mark,refs,topEntry);
                        var savedLanding=ViewAnnotationDrawing.LeaderElbow(nativeWeld);
                        var nativeTip=ViewAnnotations.ResolveAnchor(weldAnnotation.Target,ParametricViewDrawing.ComputeRawCurves(mark,topEntry.Data),weldList,20,out var nativeTipRadius);
                        var expectedElbow=new Point3d(nativeTip.X+weldAnnotation.LandingOffsetX,nativeTip.Y+weldAnnotation.LandingOffsetY,0).TransformBy(topEntry.Reference.BlockTransform);
                        Assert(savedLanding.DistanceTo(expectedElbow)<1e-5,"Weld leader elbow matches model offset",log);
                        var newTip=KotNode.Core.Json.Copy(snapA.Anchor);newTip.WeldId=weldAnnotation.Target.WeldId;
                        weldAnnotation.Target=newTip;weldAnnotation.FullWeldLabel=true;
                        var resolvedTip=ViewAnnotations.ResolveAnchor(newTip,ParametricViewDrawing.ComputeRawCurves(mark,topEntry.Data),weldList,20,out var annotationRadius);
                        var landingLocal=savedLanding.TransformBy(topEntry.Reference.BlockTransform.Inverse());
                        weldAnnotation.LandingOffsetX=landingLocal.X-resolvedTip.X;
                        weldAnnotation.LandingOffsetY=landingLocal.Y-resolvedTip.Y;
                        AssemblyViews.Rebuild(scratch,tr,mark,refs,topEntry,false);
                        var leaderLine=nativeWeld.GetLeaderIndexes().Cast<int>()
                            .SelectMany(i=>nativeWeld.GetLeaderLineIndexes(i).Cast<int>()).First();
                        Assert(nativeWeld.GetFirstVertex(leaderLine).DistanceTo(new Point3d(resolvedTip.X,resolvedTip.Y,0)
                            .TransformBy(topEntry.Reference.BlockTransform))<1e-5&&ViewAnnotationDrawing.LeaderElbow(nativeWeld).DistanceTo(savedLanding)<1e-5,
                            "Changing weld arrow target preserves its shelf",log);
                        Assert(nativeWeld.ArrowSymbolId==weldArrowBlock.ObjectId,"Weld rebuild retains filled arrowhead",log);
                        Assert(nativeWeld.MText.Contents.Contains("\\PГОСТ 5264-80*")&&nativeWeld.ExtendLeaderToText&&
                            nativeWeld.GetTextAttachmentType(LeaderDirectionType.LeftLeader)==TextAttachmentType.AttachmentBottomOfTopLine,
                            "Full weld leader uses two lines and shelf below first line",log);
                        var removedDim=topEntry.Data.Dimensions[0];
                        topEntry.Data.Dimensions.RemoveAt(0);
                        AssemblyViews.Rebuild(scratch,tr,mark,refs,topEntry,false);
                        AssemblyViews.Rebuild(scratch,tr,mark,refs,topEntry);
                        Assert(!ms.Cast<ObjectId>().Where(id=>!id.IsErased).Select(id=>tr.GetObject(id,OpenMode.ForRead) as Entity)
                            .Any(e=>ViewAnnotationDrawing.ReadTag(e,tr)?.AnnotationId==removedDim.Id),
                            "Deleting one annotation does not resurrect it on rebuild",log);
                        Assert(ms.Cast<ObjectId>().Count(id=>!id.IsErased&&tr.GetObject(id,OpenMode.ForRead) is MLeader)==2,
                            "Deleting a dimension preserves both independent leaders",log);
                        topEntry.Data.Dimensions.Insert(0,removedDim);
                        AssemblyViews.Rebuild(scratch,tr,mark,refs,topEntry,false);

                        // Stabilization: view-only MOVE and combined MOVE must preserve
                        // paper offsets. Also roundtrip native manual shell content.
                        var managedDim=ms.Cast<ObjectId>().Where(id=>!id.IsErased)
                            .Select(id=>tr.GetObject(id,OpenMode.ForRead)).OfType<RotatedDimension>().First();
                        double savedOffset=topEntry.Data.Dimensions[0].OffsetY;
                        var beforeLine=managedDim.DimLinePoint;
                        topEntry.Reference.UpgradeOpen();
                        topEntry.Reference.TransformBy(Matrix3d.Displacement(new Vector3d(75,40,0)));
                        AssemblyViews.Rebuild(scratch,tr,mark,refs,topEntry);
                        Assert(Math.Abs(topEntry.Data.Dimensions[0].OffsetY-savedOffset)<1e-6&&
                            managedDim.DimLinePoint.DistanceTo(beforeLine+new Vector3d(75,40,0))<1e-5,
                            "View-only MOVE carries dimension line without changing manual offset",log);
                        var annotationSpace=AssemblyDrawing.ModelSpace(scratch,tr);
                        foreach(ObjectId id in annotationSpace)
                        {
                            var entity=tr.GetObject(id,OpenMode.ForRead) as Entity;
                            if(entity is Dimension||entity is MLeader)
                            {entity.UpgradeOpen();entity.TransformBy(Matrix3d.Displacement(new Vector3d(20,10,0)));}
                        }
                        topEntry.Reference.TransformBy(Matrix3d.Displacement(new Vector3d(20,10,0)));
                        AssemblyViews.Rebuild(scratch,tr,mark,refs,topEntry);
                        Assert(Math.Abs(topEntry.Data.Dimensions[0].OffsetY-savedOffset)<1e-6,
                            "Combined view+annotation MOVE avoids duplicate displacement",log);
                        managedDim.DimLinePoint+=new Vector3d(0,-25,0);
                        ViewAnnotationDrawing.CaptureOffsets(scratch,tr,topEntry);
                        Assert(Math.Abs(topEntry.Data.Dimensions[0].OffsetY-(savedOffset-25))<1e-6,
                            "Family export captures fresh dimension grip movement",log);
                        managedDim.TextPosition+=new Vector3d(15,25,0);
                        managedDim.UsingDefaultTextPosition=false;
                        var draggedText=managedDim.TextPosition;
                        ViewAnnotationDrawing.CaptureOffsets(scratch,tr,topEntry);
                        AssemblyViews.Rebuild(scratch,tr,mark,refs,topEntry);
                        Assert(managedDim.TextPosition.DistanceTo(draggedText)<1e-5,
                            "Manually dragged native dimension text survives rebuild and family export capture",log);
                        // Section callouts and view titles live in ModelSpace with persistent grip offsets
                        topEntry.Data.ShowTitle=true;topEntry.Data.TitleOverride="Тест вида";
                        AssemblyViews.Rebuild(scratch,tr,mark,refs,topEntry);
                        var calloutPoly=annotationSpace.Cast<ObjectId>().Where(id=>!id.IsErased).Select(id=>tr.GetObject(id,OpenMode.ForRead) as Polyline)
                            .FirstOrDefault(p=>p!=null&&ViewAnnotationDrawing.ReadTag(p,tr)?.Kind=="callout_start");
                        var titleMt=annotationSpace.Cast<ObjectId>().Where(id=>!id.IsErased).Select(id=>tr.GetObject(id,OpenMode.ForRead) as MText)
                            .FirstOrDefault(m=>m!=null&&ViewAnnotationDrawing.ReadTag(m,tr)?.Kind=="title");
                        Assert(calloutPoly!=null&&titleMt!=null,"Native ModelSpace section callout and title entities created",log);
                        calloutPoly.UpgradeOpen();calloutPoly.TransformBy(Matrix3d.Displacement(new Vector3d(12,-18,0)));
                        titleMt.UpgradeOpen();titleMt.Location+=new Vector3d(25,15,0);
                        var draggedTitlePt=titleMt.Location;
                        ViewAnnotationDrawing.CaptureOffsets(scratch,tr,topEntry);
                        AssemblyViews.Rebuild(scratch,tr,mark,refs,topEntry);
                        var updatedCallout=topEntry.Data.SectionCallouts.First();
                        Assert(Math.Abs(updatedCallout.StartOffsetX-12)<1e-5&&Math.Abs(updatedCallout.StartOffsetY-(-18))<1e-5,
                            "Dragged callout endpoint persists StartOffset across rebuild",log);
                        Assert(titleMt.Location.DistanceTo(draggedTitlePt)<1e-5,
                            "Dragged native view title persists across rebuild",log);
                        var shell=(BlockTableRecord)tr.GetObject(topEntry.Reference.BlockTableRecord,OpenMode.ForWrite);
                        var userLine=new Line(new Point3d(-10,-10,0),new Point3d(10,10,0));
                        shell.AppendEntity(userLine);tr.AddNewlyCreatedDBObject(userLine,true);
                        var userText=new DBText{TextString="USER FAMILY DETAIL",Position=new Point3d(30,30,0),Height=5};
                        shell.AppendEntity(userText);tr.AddNewlyCreatedDBObject(userText,true);
                        string payload=FamilyManualGraphics.Export(scratch,tr,topEntry);
                        var reusedData=KotNode.Core.Json.Copy(topEntry.Data);
                        reusedData.Id=Guid.NewGuid();reusedData.GeneratedChildHandle=null;reusedData.GeneratedStamp=null;
                        var reused=AssemblyViews.Create(scratch,tr,mark,refs,reusedData,new Point3d(8000,0,0));
                        FamilyManualGraphics.Import(scratch,tr,reused,payload);
                        var reusedShell=(BlockTableRecord)tr.GetObject(reused.BlockTableRecord,OpenMode.ForRead);
                        Assert(reusedShell.Cast<ObjectId>().Any(id=>tr.GetObject(id,OpenMode.ForRead) is DBText text&&text.TextString=="USER FAMILY DETAIL"),
                            "Native manual text and graphics survive DWG family payload roundtrip",log);
                        var newDims=annotationSpace.Cast<ObjectId>().Where(id=>!id.IsErased)
                            .Count(id=>tr.GetObject(id,OpenMode.ForRead) is Dimension);
                        Assert(newDims==4,"Family dimensions created immediately without extra update",log);

                        // User-test regressions: native ticks must not reserve custom
                        // arrowhead gaps; section welds follow the physical cover edge.
                        Assert(managedDim.Dimtsz>0&&managedDim.Dimdle>0,
                            "Native tick-based dimension line reaches and extends past extension lines",log);
                        var physicalWeld=new ViewWeldOverlay{InstanceId=curvedInst.Id,SourceKey="spatial:CurvedPlate:inner-start",LegMm=8};
                        topEntry.Data.Welds.Add(physicalWeld);
                        AssemblyViews.Rebuild(scratch,tr,mark,refs,topEntry);
                        AssemblyViews.Rebuild(scratch,tr,mark,refs,secEntry);
                        var sectionGeometry=ViewShell.RequireUnchanged(tr,secEntry).BlockTableRecord;
                        var sectionDefinition=(BlockTableRecord)tr.GetObject(sectionGeometry,OpenMode.ForRead);
                        Assert(sectionDefinition.Cast<ObjectId>().Any(id=>tr.GetObject(id,OpenMode.ForRead) is Solid solid&&solid.Layer==AssemblyViews.WeldLayer),
                            "Source longitudinal cover weld produces a native filled triangle in another section view",log);
                        physicalWeld.LegMm=12;
                        AssemblyViews.Rebuild(scratch,tr,mark,refs,topEntry);
                        AssemblyViews.Rebuild(scratch,tr,mark,refs,secEntry);
                        sectionDefinition=(BlockTableRecord)tr.GetObject(ViewShell.RequireUnchanged(tr,secEntry).BlockTableRecord,OpenMode.ForRead);
                        Assert(sectionDefinition.Cast<ObjectId>().Select(id=>tr.GetObject(id,OpenMode.ForRead)).OfType<Solid>()
                            .Any(s=>s.Layer==AssemblyViews.WeldLayer&&Math.Abs(s.GeometricExtents.MaxPoint.X-112)<1e-5),
                            "Edited 12 mm leg updates the linked native section triangle",log);

                        // Shared definitions resolve leaders on physical and explicitly authored section welds.
                        WeldContext.RegisterExisting(scratch,tr,mark);
                        var sharedId=physicalWeld.Id;
                        var sharedSource=WeldContext.Sources(scratch,tr,mark).First(w=>w.Weld.Id==sharedId).Weld;
                        secEntry.Data.Leaders.Add(new ViewLeader{Kind=ViewLeaderKind.Weld,
                            Target=new ViewAnchor{Kind=ViewAnchorKind.WeldMidpoint,WeldId=sharedId},LandingOffsetX=150,LandingOffsetY=80});
                        WeldCatalog.Set(mark,sharedSource.DefinitionId,10,ViewWeldStyle.Site);
                        AssemblyViews.Rebuild(scratch,tr,mark,refs,secEntry);
                        var sectionRaw=ParametricViewDrawing.ComputeRawCurves(mark,secEntry.Data);
                        var allEffective=WeldContext.Effective(mark,WeldContext.Sources(scratch,tr,mark));
                        var sectionPatches=WeldContext.Patches(mark,secEntry.Data,sectionRaw,allEffective);
                        var sharedLeader=ViewAnnotations.ResolveLeaders(secEntry.Data.Leaders,mark,sectionRaw,allEffective,
                            secEntry.Data.AnnotationScale,out var missingShared,sectionPatches);
                        Assert(sharedLeader.Any(l=>l.Text=="10")&&missingShared==0,
                            "Section leader resolves a remote source weld and reads its shared leg",log);
                        var cutEdge=sectionRaw.First(c=>c.Cut);
                        var authored=new ViewWeldOverlay{InstanceId=cutEdge.InstanceId,SourceKey=cutEdge.SourceKey,SectionOnly=true,
                            DefinitionId=sharedSource.DefinitionId,SectionAnchor=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,
                                InstanceId=cutEdge.InstanceId,SourceKey=cutEdge.SourceKey,Param=(cutEdge.SourceFrom+cutEdge.SourceTo)/2}};
                        WeldCatalog.Register(mark,authored);secEntry.Data.Welds.Add(authored);
                        AssemblyViews.Rebuild(scratch,tr,mark,refs,secEntry);
                        sectionPatches=WeldContext.Patches(mark,secEntry.Data,sectionRaw,WeldContext.Effective(mark,WeldContext.Sources(scratch,tr,mark)));
                        Assert(sectionPatches.Any(p=>p.WeldId==authored.Id),
                            "Explicit section-only weld is rendered alongside physical cuts",log);

                        authored.MinimumSectionSizePaperMm=1.2;
                        AssemblyViews.Rebuild(scratch,tr,mark,refs,secEntry);
                        var physicalPatches=WeldContext.Patches(mark,secEntry.Data,sectionRaw,WeldContext.Effective(mark,WeldContext.Sources(scratch,tr,mark)));
                        var enlarged=WeldSections.Display(physicalPatches,WeldContext.Effective(mark,WeldContext.Sources(scratch,tr,mark)),secEntry.Data.AnnotationScale).Single(p=>p.WeldId==authored.Id);
                        var nativePatches=((BlockTableRecord)tr.GetObject(ViewShell.RequireUnchanged(tr,secEntry).BlockTableRecord,OpenMode.ForRead)).Cast<ObjectId>().Select(id=>tr.GetObject(id,OpenMode.ForRead)).OfType<Solid>();
                        Assert(nativePatches.Any(s=>Enumerable.Range(0,3).All(i=>s.GetPointAt((short)i).DistanceTo(new Point3d(enlarged.Points[i].X,enlarged.Points[i].Y,0))<1e-5)),"Native section solid uses paper minimum while physical weld patches remain unchanged",log);
                        Assert(WeldCatalog.Effective(mark,authored).LegMm==10,"Readable native section symbol preserves the actual shared leg",log);
                        authored.MinimumSectionSizePaperMm=null;AssemblyViews.Rebuild(scratch,tr,mark,refs,secEntry);

                        // Stage 6 & 7: Native Tables (NASPEC, NAVRS, NAPROJVRS) + Update in-place
                        var msW=AssemblyDrawing.ModelSpace(scratch,tr,OpenMode.ForWrite);
                        var specTbl=AssemblyTableDrawing.RenderTable(scratch,tr,msW,null,new Point3d(4500,500,0),20,AssemblyReporting.BuildMarkSpec(mark));
                        specTbl.CreateExtensionDictionary();
                        AssemblyDrawing.Write((DBDictionary)tr.GetObject(specTbl.ExtensionDictionary,OpenMode.ForRead),
                            AssemblyTableDrawing.TableKey,new AssemblyTableDrawing.TableTag{MarkId=mark.Id,Kind="spec",AnnotationScale=20,SelfHandle=specTbl.Handle.ToString()},tr);
                        var vrsTbl=AssemblyTableDrawing.RenderTable(scratch,tr,msW,null,new Point3d(4500,-500,0),20,AssemblyReporting.BuildMarkVrs(mark));
                        vrsTbl.CreateExtensionDictionary();
                        AssemblyDrawing.Write((DBDictionary)tr.GetObject(vrsTbl.ExtensionDictionary,OpenMode.ForRead),
                            AssemblyTableDrawing.TableKey,new AssemblyTableDrawing.TableTag{MarkId=mark.Id,Kind="vrs",AnnotationScale=20,SelfHandle=vrsTbl.Handle.ToString()},tr);
                        int updatedTbls=AssemblyTableDrawing.UpdateMarkTables(scratch,tr,mark);
                        Assert(updatedTbls==2&&specTbl.Rows.Count>=6&&vrsTbl.Rows.Count>=5,"Native Spec & VRS tables created and updated in-place",log);

                        var proj2=new AssemblyProject{Code="E2E-PRJ",Name="Тест Schema 2"};
                        proj2.Marks.Add(new NodeMark{Code="У-01",Name="Стык 0.2"});
                        proj2.Assemblies.Add(mark);
                        proj2.Uses.Add(new Use{MarkId=proj2.Marks[0].Id,Location="Ярус 1",Count=2,Included=true});
                        proj2.Uses.Add(new Use{MarkId=mark.Id,Location="Ярус 1",Count=3,Included=true});
                        AssemblyTableDrawing.PlaceProjectVrs(scratch,tr,proj2,null,new Point3d(6500,0,0),20);
                        int updatedProj=AssemblyTableDrawing.UpdateProjectTables(scratch,tr,proj2);
                        Assert(updatedProj==1,"Native Schema-2 consolidated Project VRS table created and updated in-place",log);

                        tr.Commit();
                    }
                });

                // Plane cuts: native ACIS volume must lose material while stock takeoff stays unchanged.
                using(var cutDb=new Database(true,true))
                WithDatabase(cutDb,_=>{
                    using(var tr=cutDb.TransactionManager.StartTransaction())
                    {
                        var mark=new AssemblyMark{Schema=3,Code="CUT-E2E",Name="Подрезки"};
                        var definitions=new[]{
                            new PartDefinition{Name="Труба",Position="1",IncludeInSpec=true,Kind=PartKind.Pipe,Pipe=new PipeShape{OuterDiameter=200,Thickness=10,Length=1000}},
                            new PartDefinition{Name="Двутавр",Position="2",IncludeInSpec=true,Kind=PartKind.IBeam,IBeam=BeamCatalog.Create("30Б2",1000)}};
                        foreach(var part in definitions)
                        {
                            double mass=part.UnitMassKg();
                            var stockId=AssemblyDrawing.Geometry(cutDb,tr,part);
                            var stock=(BlockTableRecord)tr.GetObject(stockId,OpenMode.ForRead);
                            double volume=stock.Cast<ObjectId>().Select(id=>tr.GetObject(id,OpenMode.ForRead)).OfType<Solid3d>().Single().MassProperties.Volume;
                            part.EndCuts=new MemberEndTreatment{Start=new PlanarEndCut{AngleXDeg=20,AngleYDeg=10,OffsetMm=5},End=new PlanarEndCut{AngleXDeg=-30,AngleYDeg=15,OffsetMm=8}};
                            var geometry=AssemblyDrawing.Geometry(cutDb,tr,part);
                            var cut=(BlockTableRecord)tr.GetObject(geometry,OpenMode.ForRead);
                            var body=cut.Cast<ObjectId>().Select(id=>tr.GetObject(id,OpenMode.ForRead)).OfType<Solid3d>().Single();
                            double expected=volume*(MemberEndCuts.Intercept(part,false)-MemberEndCuts.Intercept(part,true))/MemberEndCuts.Length(part);
                            Assert(Math.Abs(body.MassProperties.Volume-expected)<Math.Max(1e-3,expected*1e-7),
                                part.Kind+" native slices retain the intended side at both oblique ends",log);
                            Assert(part.UnitMassKg()==mass,part.Kind+" takeoff retains original stock mass after ACIS slicing",log);
                            mark.AddPart(part,new RigidPlacement());
                        }
                        var openBeam=new PartDefinition{Name="Двутавр с открытым вырезом",Kind=PartKind.IBeam,
                            IBeam=new IBeamShape{Length=1000,Height=200,Width=120,WebThickness=8,FlangeThickness=10},
                            EndCuts=new MemberEndTreatment{Start=new PlanarEndCut{AngleXDeg=Math.Atan(.5)*180/Math.PI}}};
                        var bevelBlock=(BlockTableRecord)tr.GetObject(AssemblyDrawing.Geometry(cutDb,tr,openBeam),OpenMode.ForRead);
                        var bevelBody=bevelBlock.Cast<ObjectId>().Select(id=>tr.GetObject(id,OpenMode.ForRead)).OfType<Solid3d>().Single();
                        openBeam.FlangeNotches.Add(new BeamFlangeNotch{Wing=BeamWing.UpperNegative,OpenAtEnd=true,Length=40,Width=20});
                        var openBlock=(BlockTableRecord)tr.GetObject(AssemblyDrawing.Geometry(cutDb,tr,openBeam),OpenMode.ForRead);
                        var openBody=openBlock.Cast<ObjectId>().Select(id=>tr.GetObject(id,OpenMode.ForRead)).OfType<Solid3d>().Single();
                        // The shoulder lies at Z=100 and the trimmed strip starts at Z=5 on average.
                        Assert(Math.Abs(bevelBody.MassProperties.Volume-openBody.MassProperties.Volume-19000)<.01,
                            "Native ACIS flange relief opens onto the inclined end",log);
                        double ellipseX=1.25*Math.Sqrt(150*150-80*80);
                        var elliptical=new PartDefinition{Name="Лист по косой трубе",Kind=PartKind.PolygonPlate,
                            PolygonPlate=new PolygonPlateShape{Thickness=12,Outer=new List<KotNode.Core.Point2>{
                                new KotNode.Core.Point2(ellipseX,-80),new KotNode.Core.Point2(400,-80),
                                new KotNode.Core.Point2(400,80),new KotNode.Core.Point2(ellipseX,80)},
                                PipeEdge=new PlatePipeEdge{EdgeIndex=3,Bulge=-Math.Tan(Math.Asin(80.0/150)/2),StretchX=1.25},
                                SideBevel=new PlateSideBevel{LeftShift=9}}};
                        var ellipseBlock=(BlockTableRecord)tr.GetObject(AssemblyDrawing.Geometry(cutDb,tr,elliptical),OpenMode.ForRead);
                        var ellipseBody=ellipseBlock.Cast<ObjectId>().Select(id=>tr.GetObject(id,OpenMode.ForRead)).OfType<Solid3d>().Single();
                        Assert(Math.Abs(ellipseBody.MassProperties.Volume-elliptical.PolygonPlate.NetAreaMm2()*12)<.05,
                            "Native loft of oblique pipe fit agrees with the contour volume",log);
                        var twoAxis=KotNode.Core.Json.Copy(elliptical);
                        var cutShape=twoAxis.PolygonPlate;
                        var cylinder=new PlateObliquePipeCut{Radius=150,SlopeX=.45,SlopeY=.6};
                        cutShape.Thickness=75;
                        cutShape.SideBevel=new PlateSideBevel{RightShift=-12};
                        cutShape.PipeEdge=new PlatePipeEdge{EdgeIndex=3,Oblique=cylinder};
                        double Root(double y)=>.45*.6/1.36*y+Math.Sqrt(1+.45*.45/1.36)*Math.Sqrt(22500-y*y/1.36);
                        cutShape.Outer[0].X=Root(-80);
                        cutShape.Outer[3].X=Root(80);
                        cutShape.RoundHoles.Add(new RoundHole{Center=new KotNode.Core.Point2(300,0),Radius=12});
                        var twoAxisBlock=(BlockTableRecord)tr.GetObject(AssemblyDrawing.Geometry(cutDb,tr,twoAxis),OpenMode.ForRead);
                        var twoAxisBody=twoAxisBlock.Cast<ObjectId>().Select(id=>tr.GetObject(id,OpenMode.ForRead)).OfType<Solid3d>().Single();
                        double twoAxisVolume=cutShape.NetAreaMm2()*cutShape.Thickness;
                        Assert(Math.Abs(twoAxisBody.MassProperties.Volume-twoAxisVolume)<Math.Max(.05,twoAxisVolume*1e-7),
                            "Native cylinder cut and hole agree with the two-axis fitted plate mass",log);
                        var rib=new PartDefinition{Name="Ребро со скосами",Kind=PartKind.PolygonPlate,
                            PolygonPlate=new PolygonPlateShape{Thickness=12,
                                Outer=new List<KotNode.Core.Point2>{new KotNode.Core.Point2(0,0),new KotNode.Core.Point2(200,0),
                                    new KotNode.Core.Point2(180,100),new KotNode.Core.Point2(0,100)},
                                SideBevel=new PlateSideBevel{LeftShift=5,RightShift=9}}};
                        var ribBlock=(BlockTableRecord)tr.GetObject(AssemblyDrawing.Geometry(cutDb,tr,rib),OpenMode.ForRead);
                        var ribSolid=ribBlock.Cast<ObjectId>().Select(id=>tr.GetObject(id,OpenMode.ForRead)).OfType<Solid3d>().Single();
                        Assert(Math.Abs(ribSolid.MassProperties.Volume-230400)<.03,
                            "Native ACIS slices produce the expected volume for both skewed sides",log);
                        AssemblyDrawing.Save(cutDb,tr,mark);
                        var restored=AssemblyDrawing.Load(cutDb,tr);
                        Assert(restored.Schema==3&&restored.Parts.All(p=>p.EndCuts.Start!=null&&p.EndCuts.End!=null),
                            "Cut definitions persist in DWG model data",log);
                        var rightAngleRib=KotNode.Core.Json.Copy(rib);
                        rightAngleRib.PolygonPlate.Outer[2].X=200;
                        foreach(var kind in new[]{PlateCornerKind.Chamfer,PlateCornerKind.RectangularRelief,PlateCornerKind.Fillet})
                        {
                            rightAngleRib.PolygonPlate.Corners=new List<PlateCorner>{new PlateCorner{VertexIndex=1,Kind=kind,Size=10}};
                            var machinedBlock=(BlockTableRecord)tr.GetObject(AssemblyDrawing.Geometry(cutDb,tr,rightAngleRib),OpenMode.ForRead);
                            var machinedSolid=machinedBlock.Cast<ObjectId>().Select(id=>tr.GetObject(id,OpenMode.ForRead)).OfType<Solid3d>().Single();
                            double volume=rightAngleRib.PolygonPlate.NetAreaMm2()*rightAngleRib.PolygonPlate.Thickness;
                            Assert(Math.Abs(machinedSolid.MassProperties.Volume-volume)<.03,
                                "Native inclined corner cutter: "+kind,log);
                        }
                        mark.AddPart(rightAngleRib,new RigidPlacement());
                        AssemblyDrawing.Save(cutDb,tr,mark);
                        restored=AssemblyDrawing.Load(cutDb,tr);
                        Assert(restored.Schema==38&&restored.Parts.Single(p=>p.HasPlateSideBevel).PolygonPlate.Corners.Single().Kind==PlateCornerKind.Fillet,
                            "Corner machining on an inclined side persists in DWG model data",log);
                        const double radius=150, halfWidth=80;
                        double chordX=Math.Sqrt(radius*radius-halfWidth*halfWidth);
                        var curvedRib=new PartDefinition{Name="Опорный лист по трубе",Kind=PartKind.PolygonPlate,
                            PolygonPlate=new PolygonPlateShape{Thickness=12,
                                Outer=new List<KotNode.Core.Point2>{
                                    new KotNode.Core.Point2(chordX,-halfWidth),new KotNode.Core.Point2(400,-halfWidth),
                                    new KotNode.Core.Point2(400,halfWidth),new KotNode.Core.Point2(chordX,halfWidth)},
                                PipeEdge=new PlatePipeEdge{EdgeIndex=3,Bulge=-Math.Tan(Math.Asin(halfWidth/radius)/2)}}};
                        var curvedBlock=(BlockTableRecord)tr.GetObject(AssemblyDrawing.Geometry(cutDb,tr,curvedRib),OpenMode.ForRead);
                        var curvedSolid=curvedBlock.Cast<ObjectId>().Select(id=>tr.GetObject(id,OpenMode.ForRead)).OfType<Solid3d>().Single();
                        double curvedVolume=12*(400*2*halfWidth-halfWidth*chordX-radius*radius*Math.Asin(halfWidth/radius));
                        Assert(Math.Abs(curvedSolid.MassProperties.Volume-curvedVolume)<.03,
                            "Native extrusion preserves the exact curved support notch",log);
                        tr.Commit();
                    }
                });

                // DWG-local nodes: same family IDs must never merge native geometry.
                using(var nodesDb=new Database(true,true))
                WithDatabase(nodesDb,_=>{
                    using(var tr=nodesDb.TransactionManager.StartTransaction())
                    {
                        var baseFamilies=NodeFamilyLibrary.BuiltIn();
                        var templates=new[]{
                            NodeFamilyLibrary.Instantiate(baseFamilies[0],"DWG-01","Первый"),
                            NodeFamilyLibrary.Instantiate(baseFamilies[0],"DWG-02","Второй"),
                            NodeFamilyLibrary.Instantiate(baseFamilies[1],"DWG-03","Другой тип")};
                        var root=(DBDictionary)tr.GetObject(nodesDb.NamedObjectsDictionaryId,OpenMode.ForRead);
                        AssemblyDrawing.Write(root,"KOTNODE_ASSEMBLY_1",templates[0].Mark,tr);
                        Assert(AssemblyDrawing.LoadNodes(nodesDb,tr).Nodes.Count==1&&!root.Contains("KOTNODE_DRAWING_NODES_1"),
                            "Legacy single-node DWG is read without destructive migration",log);
                        for(int index=0;index<templates.Length;index++)
                        {
                            var template=templates[index];
                            if(index>0)NodePlacement.PlaceFamily(template,new Vector3(10000*index,0,0));
                            var mark=template.Mark;var refs=new Dictionary<Guid,BlockReference>();
                            foreach(var part in mark.Parts)
                            {
                                var geometry=AssemblyDrawing.Geometry(nodesDb,tr,part);
                                foreach(var inst in mark.Instances.Where(i=>i.PartId==part.Id))refs[inst.Id]=AssemblyDrawing.Insert(nodesDb,tr,mark,inst,geometry);
                            }
                            AssemblyDrawing.Synchronize(nodesDb,tr,mark);
                            var view=template.Views[0];
                            AssemblyViews.Create(nodesDb,tr,mark,refs,new AssemblyViews.ViewData{Name=view.Name,Frame=view.Frame,ParametricPrototype=true,Hidden=true,AnnotationScale=20},new Point3d(view.OffsetX,view.OffsetY,0));
                            AssemblyDrawing.Save(nodesDb,tr,mark);
                        }
                        var nodes=AssemblyDrawing.LoadNodes(nodesDb,tr);
                        Assert(nodes.Nodes.Count==3&&nodes.ActiveId==templates[2].Mark.Id,"Three independent nodes survive registry migration",log);
                        var a=nodes.Nodes.Single(m=>m.Id==templates[0].Mark.Id);var b=nodes.Nodes.Single(m=>m.Id==templates[1].Mark.Id);
                        Assert(a.Instances[0].Id==b.Instances[0].Id,"Repeated family retains matching internal instance IDs for isolation test",log);
                        var refsA=AssemblyDrawing.Synchronize(nodesDb,tr,a);var refsB=AssemblyDrawing.Synchronize(nodesDb,tr,b);
                        Assert(refsA.Count==a.Instances.Count&&refsB.Count==b.Instances.Count,"Synchronization ignores other nodes instead of deleting or merging instances",log);
                        Assert(!NodeCommands.Owned(nodesDb,tr,a).Intersect(NodeCommands.Owned(nodesDb,tr,b)).Any(),"Owned model and view entity sets are disjoint",log);
                        string savedB=KotNode.Core.Json.Write(b);var blocksB=refsB.ToDictionary(p=>p.Key,p=>p.Value.BlockTableRecord);
                        a.Parameters.First(p=>p.Name=="D").Value=900;
                        ParametricCommands.ApplySolvedMark(nodesDb,tr,a,refsA,ParametricEngine.Solve(a));
                        var bAfter=AssemblyDrawing.LoadNodes(nodesDb,tr).Nodes.Single(m=>m.Id==b.Id);
                        Assert(KotNode.Core.Json.Write(bAfter)==savedB&&refsB.All(p=>p.Value.BlockTableRecord==blocksB[p.Key]),
                            "Re-solving first node leaves second node data and native definitions unchanged",log);
                        var moved=KotNode.Core.Json.Copy(bAfter);NodePlacement.TranslateMark(moved,new Vector3(2000,3000,0));ParametricEngine.Solve(moved);
                        Assert(Math.Abs(moved.Instances[0].Placement.Origin.X-bAfter.Instances[0].Placement.Origin.X-2000)<1e-6,
                            "Placed node formula solve preserves its independent drawing offset",log);
                        var old=AssemblyDrawing.Read<AssemblyMark>(root,"KOTNODE_ASSEMBLY_1",tr);bool rejects=false;
                        try{old.Validate();}catch(System.IO.InvalidDataException){rejects=true;}
                        Assert(rejects,"Compatibility record prevents old readers from overwriting a multi-node DWG",log);
                        nodes=AssemblyDrawing.LoadNodes(nodesDb,tr);nodes.Activate(a.Id);AssemblyDrawing.SaveNodes(nodesDb,tr,nodes);
                        Assert(AssemblyDrawing.Load(nodesDb,tr).Id==a.Id,"Active node selection persists separately from edits to other nodes",log);

                        var auxRef=ReviewBlock(nodesDb,tr,new Point3d(8000,1000,0));
                        AssemblyDrawing.AddAuxiliary(nodesDb,tr,a,new[]{auxRef.ObjectId});
                        bool refused=false;
                        try{AssemblyViews.AttachSnapshot(nodesDb,tr,bAfter,auxRef,new AssemblyViews.ViewData{Name="Wrong owner",Frame=new RigidPlacement()});}
                        catch(InvalidOperationException){refused=true;}
                        Assert(refused&&AssemblyViews.Find(nodesDb,tr,bAfter).All(v=>v.Reference.ObjectId!=auxRef.ObjectId),
                            "Import cannot steal another node's auxiliary block",log);
                        var groups=(DBDictionary)tr.GetObject(nodesDb.GroupDictionaryId,OpenMode.ForWrite);
                        string badKey="NA_AUX_"+bAfter.Id.ToString("N")+"_REVIEW";
                        var shared=new Group("Legacy conflicting group",true);groups.SetAt(badKey,shared);tr.AddNewlyCreatedDBObject(shared,true);
                        var sharedIds=new ObjectIdCollection();sharedIds.Add(auxRef.ObjectId);shared.Append(sharedIds);
                        refused=false;try{NodeCommands.ExclusiveOwned(nodesDb,tr,a);}catch(InvalidOperationException){refused=true;}
                        Assert(refused,"Destructive node actions reject graphics shared through conflicting auxiliary groups",log);
                        groups.Remove(badKey);shared.Erase();

                        var av=AssemblyViews.Find(nodesDb,tr,a).Single();var bv=AssemblyViews.Find(nodesDb,tr,bAfter).Single();
                        var adim=ReviewDimension(nodesDb,tr,a,av);var bdim=ReviewDimension(nodesDb,tr,bAfter,bv);
                        var legacyRef=ReviewBlock(nodesDb,tr,new Point3d(13000,1000,0));
                        bool badFrameRejected=false;
                        try{AssemblyViews.AttachSnapshot(nodesDb,tr,bAfter,legacyRef,new AssemblyViews.ViewData{Name="Missing plane"});}
                        catch(InvalidOperationException){badFrameRejected=true;}
                        Assert(badFrameRejected&&legacyRef.ExtensionDictionary.IsNull,"Snapshot without a projection plane is rejected before metadata is written",log);
                        var legacyData=new AssemblyViews.ViewData{Name="Legacy movable view",Frame=new RigidPlacement()};
                        AssemblyViews.AttachSnapshot(nodesDb,tr,bAfter,legacyRef,legacyData);
                        legacyData.ManualSnapshot=false;AssemblyViews.Save(legacyRef,tr,legacyData);
                        var legacyBefore=legacyRef.Position;var liveBefore=bv.Reference.Position;
                        var dimBefore=((AlignedDimension)tr.GetObject(bdim,OpenMode.ForRead)).DimLinePoint;
                        var delta=new Vector3d(300,400,0);
                        NodeCommands.Translate(nodesDb,tr,bAfter,AssemblyDrawing.Synchronize(nodesDb,tr,bAfter),delta);
                        Assert(legacyRef.Position.DistanceTo(legacyBefore+delta)<1e-6&&bv.Reference.Position.DistanceTo(liveBefore+delta)<1e-6,
                            "Whole-node move handles legacy and managed views together",log);
                        Assert(((AlignedDimension)tr.GetObject(bdim,OpenMode.ForRead)).DimLinePoint.DistanceTo(dimBefore+delta)<1e-5,
                            "Whole-node move carries native dimension without extra offset",log);
                        Assert(AssemblyDrawing.Load(nodesDb,tr).Id==a.Id&&!adim.IsErased,"Moving a non-active node preserves active selection and neighbour annotations",log);
                        AssemblyViews.Erase(nodesDb,tr,a,av);
                        Assert(adim.IsErased&&!bdim.IsErased,"Deleting a view erases only its own native annotations",log);
                        Assert(!auxRef.IsErased,"Deleting a view preserves unrelated auxiliary graphics",log);
                        tr.Commit();
                    }
                });

                // Native references keep their stable slot identities while excluded
                // cells disappear from the visible model and quantities.
                using(var exclusionDb=new Database(true,true))
                WithDatabase(exclusionDb,_=>{
                    exclusionDb.Insunits=UnitsValue.Millimeters;
                    using(var tr=exclusionDb.TransactionManager.StartTransaction())
                    {
                        var mark=new AssemblyMark{Code="E2E-EXCL",Name="Исключения косынок"};
                        var part=new PartDefinition{Name="Косынка",Position="1",IncludeInSpec=true,Kind=PartKind.RectangularPlate,
                            Plate=new RectangularPlateShape{Length=100,Width=80,Thickness=10}};
                        var seed=mark.AddPart(part,new RigidPlacement{Origin=new Vector3(450,0,0)});
                        var array=new PlacementRule{Kind=PlacementRuleKind.CircularArray,TargetInstanceId=seed.Id,ExprCount="8",ExprAngleDeg="45"};
                        mark.PlacementRules.Add(array);ParametricEngine.Solve(mark);
                        var refs=AssemblyDrawing.Synchronize(exclusionDb,tr,mark,true);AssemblyDrawing.Save(exclusionDb,tr,mark);
                        var cells=ArrayAnchors.Cells(mark.PlacementRules.Single());var draft=KotNode.Core.Json.Copy(mark);
                        ArrayExclusions.Set(draft,cells[0],true);ArrayExclusions.Set(draft,cells[4],true);
                        ParametricCommands.ApplyParameterDraft(exclusionDb,tr,mark,draft,refs);
                        Assert(!refs[cells[0]].Visible&&!refs[cells[4]].Visible&&refs.Values.Count(r=>r.Visible)==6,
                            "Excluding two array cells hides exactly two native references",log);
                        var saved=AssemblyDrawing.Load(exclusionDb,tr);
                        Assert(saved.Specification().Single().Count==6,"Saved native array reports six active gussets",log);
                        draft=KotNode.Core.Json.Copy(saved);ArrayExclusions.Set(draft,cells[0],false);
                        ParametricCommands.ApplyParameterDraft(exclusionDb,tr,saved,draft,refs);
                        Assert(refs[cells[0]].Visible&&saved.Specification().Single().Count==7,
                            "Restoring the excluded seed reuses its native reference and quantity",log);
                        tr.Commit();
                    }
                });

                // The same commit path used by NAPARAMS must persist and rebuild a new contour binding.
                using(var contourDb=new Database(true,true))
                WithDatabase(contourDb,_=>{
                    using(var tr=contourDb.TransactionManager.StartTransaction())
                    {
                        var mark=new AssemblyMark{Code="E2E-CONTOUR",Name="Параметрическое ребро"};
                        var rib=new PartDefinition{Name="Ребро",Position="20",Kind=PartKind.PolygonPlate,PolygonPlate=new PolygonPlateShape
                        {Thickness=20,Outer=new List<Point2>{new Point2(0,0),new Point2(1300,0),new Point2(1300,690),new Point2(550,952)}}};
                        var inst=mark.AddPart(rib,new RigidPlacement());
                        AssemblyDrawing.Insert(contourDb,tr,mark,inst,AssemblyDrawing.Geometry(contourDb,tr,rib));
                        AssemblyDrawing.Save(contourDb,tr,mark);
                        var refs=AssemblyDrawing.Synchronize(contourDb,tr,mark);
                        var draft=KotNode.Core.Json.Copy(mark);
                        draft.Parameters.Add(new MarkParameter{Name="Alpha",Value=30});
                        draft.PolygonBindings.Add(new PolygonBinding{PartId=rib.Id,Outer=new List<VertexExpr>{
                            new VertexExpr{ExprX="0",ExprY="0"},new VertexExpr{ExprX="1300",ExprY="0"},
                            new VertexExpr{ExprX="1300",ExprY="690"},new VertexExpr{ExprX="1100*sin(Alpha)",ExprY="1100*cos(Alpha)"}}});
                        ParametricCommands.ApplyParameterDraft(contourDb,tr,mark,draft,refs);
                        var saved=AssemblyDrawing.Load(contourDb,tr);
                        Assert(saved.PolygonBindings.Count==1&&saved.PolygonBindings[0].Outer[3].ExprX=="1100*sin(Alpha)",
                            "NAPARAMS commit path persists edited contour expressions in DWG",log);
                        draft=KotNode.Core.Json.Copy(saved);draft.Parameters.Single(p=>p.Name=="Alpha").Value=45;
                        ParametricCommands.ApplyParameterDraft(contourDb,tr,saved,draft,refs);
                        var p=saved.Parts.Single().PolygonPlate.Outer[3];
                        Assert(Math.Abs(p.X-p.Y)<1e-6&&Math.Abs(p.X-1100/Math.Sqrt(2))<1e-6,
                            "NAPARAMS contour draft changes rib shape at 45 degrees",log);
                        var block=(BlockTableRecord)tr.GetObject(refs[inst.Id].BlockTableRecord,OpenMode.ForRead);
                        var solids=block.Cast<ObjectId>().Select(id=>tr.GetObject(id,OpenMode.ForRead)).OfType<Solid3d>().ToList();
                        double expected=saved.Parts.Single().PolygonPlate.NetAreaMm2()*20;
                        Assert(solids.Count==1&&Math.Abs(solids[0].MassProperties.Volume-expected)<Math.Max(1e-3,expected*1e-7),
                            "Edited contour rebuilds native ACIS volume",log);
                        tr.Commit();
                    }
                });

                using(var barDb=new Database(true,true))
                WithDatabase(barDb,_=>{
                    using(var tr=barDb.TransactionManager.StartTransaction())
                    {
                        var mark=new AssemblyMark{Code="E2E-BAR",Name="Гнутый анкер"};
                        var part=new PartDefinition{Name="Анкер",Position="24",Kind=PartKind.Rebar,
                            Rebar=new RebarShape{Diameter=20,Points=new List<Vector3>{new Vector3(0,0,0),new Vector3(-100,0,0),new Vector3(-966,0,-500)},BendRadii=new List<double>{90}}};
                        var inst=mark.AddPart(part,new RigidPlacement());
                        AssemblyDrawing.Insert(barDb,tr,mark,inst,AssemblyDrawing.Geometry(barDb,tr,part));AssemblyDrawing.Save(barDb,tr,mark);
                        var refs=AssemblyDrawing.Synchronize(barDb,tr,mark);var draft=KotNode.Core.Json.Copy(mark);
                        draft.Parameters.Add(new MarkParameter{Name="Angle",Value=45});
                        draft.RebarBindings.Add(new RebarPathBinding{PartId=part.Id,Profile=RebarBendProfile.Periodic,Points=new List<RebarPointExpr>{
                            new RebarPointExpr{X="0",Y="0",Z="0"},new RebarPointExpr{X="-100",Y="0",Z="0"},
                            new RebarPointExpr{X="-100-1000*cos(Angle)",Y="0",Z="-1000*sin(Angle)"}},MandrelDiameters=new List<string>{"160"}});
                        ParametricCommands.ApplyParameterDraft(barDb,tr,mark,draft,refs);
                        var saved=AssemblyDrawing.Load(barDb,tr);var shape=saved.Parts.Single().Rebar;
                        Assert(saved.Schema==13&&saved.RebarBindings.Count==1&&Math.Abs(shape.BendRadii.Single()-90)<1e-8&&Math.Abs(shape.Points[1].Z)<1e-8,
                            "NAPARAMS persists bent-bar formulas, tooling conversion and horizontal branch",log);
                        var block=(BlockTableRecord)tr.GetObject(refs[inst.Id].BlockTableRecord,OpenMode.ForRead);
                        var solids=block.Cast<ObjectId>().Select(id=>tr.GetObject(id,OpenMode.ForRead)).OfType<Solid3d>().ToList();
                        double volume=Math.PI*100*shape.CenterlineLengthMm();
                        Assert(solids.Count==3&&Math.Abs(solids.Sum(b=>b.MassProperties.Volume)-volume)<volume*1e-6,
                            "Formula-driven bar rebuilds two straight solids and a circular bend with analytic volume",log);
                        string before=KotNode.Core.Json.Write(saved);draft=KotNode.Core.Json.Copy(saved);draft.RebarBindings[0].MandrelDiameters[0]="100";
                        bool rejected=false;
                        try{ParametricCommands.ApplyParameterDraft(barDb,tr,saved,draft,refs);}catch(System.IO.InvalidDataException){rejected=true;}
                        Assert(rejected&&KotNode.Core.Json.Write(AssemblyDrawing.Load(barDb,tr))==before,
                            "Undersized mandrel is rejected before DWG data is overwritten",log);
                        tr.Commit();
                    }
                });

                // --- TEST 2: All 4 Built-In Families + Live 3D Angled Pipe-to-Waler Re-Solve + SaveAs DWG ---
                var families=NodeFamilyLibrary.BuiltIn();
                for(int fi=0;fi<3;fi++)
                {
                    using(var fdb=new Database(true,true))
                    WithDatabase(fdb,_=>{
                        fdb.Insunits=UnitsValue.Millimeters;
                        using(var tr=fdb.TransactionManager.StartTransaction())
                        {
                            var instFam=NodeFamilyLibrary.Instantiate(families[fi],"F-"+(fi+1),families[fi].Name);
                            var refs=new Dictionary<Guid,BlockReference>();
                            var gByP=instFam.Mark.Parts.ToDictionary(p=>p.Id,p=>AssemblyDrawing.Geometry(fdb,tr,p));
                            foreach(var inst in instFam.Mark.Instances)refs[inst.Id]=AssemblyDrawing.Insert(fdb,tr,instFam.Mark,inst,gByP[inst.PartId]);
                            foreach(var vt in instFam.Views)
                                AssemblyViews.Create(fdb,tr,instFam.Mark,refs,new AssemblyViews.ViewData{Name=vt.Name,IsSection=vt.IsSection,FullCut=vt.FullCut,Hidden=vt.Hidden,NoHatch=vt.NoHatch,AnnotationScale=vt.AnnotationScale,ParametricPrototype=true,Frame=vt.Frame,FrameAnchorId=vt.FrameAnchorId,RelativeFrame=vt.RelativeFrame},new Point3d(vt.OffsetX,vt.OffsetY,0));
                            tr.Commit();
                        }
                        Assert(true,"Built-in family #"+(fi+1)+" ('"+families[fi].Name+"') built ACIS + views cleanly in AutoCAD",log);
                    });
                }

                // Family #4 (3D Angled Pipe-to-Waler) into ACTIVE document -> Solve Alpha=60->45, Beta=10->20 -> SaveAs DWG!
                var angled=NodeFamilyLibrary.Instantiate(families[3],"У-04-E2E","Примыкание 3D E2E");
                using(var tr=db.TransactionManager.StartTransaction())
                {
                    var mark=angled.Mark;
                    var refs=new Dictionary<Guid,BlockReference>();
                    var gByP=mark.Parts.ToDictionary(p=>p.Id,p=>AssemblyDrawing.Geometry(db,tr,p));
                    foreach(var inst in mark.Instances)refs[inst.Id]=AssemblyDrawing.Insert(db,tr,mark,inst,gByP[inst.PartId]);
                    foreach(var vt in angled.Views)
                        AssemblyViews.Create(db,tr,mark,refs,new AssemblyViews.ViewData{Name=vt.Name,IsSection=vt.IsSection,FullCut=vt.FullCut,Hidden=vt.Hidden,NoHatch=vt.NoHatch,AnnotationScale=vt.AnnotationScale,ParametricPrototype=true,Frame=vt.Frame,FrameAnchorId=vt.FrameAnchorId,RelativeFrame=vt.RelativeFrame},new Point3d(vt.OffsetX,vt.OffsetY,0));
                    var space=AssemblyDrawing.ModelSpace(db,tr,OpenMode.ForWrite);
                    var sp=AssemblyTableDrawing.RenderTable(db,tr,space,null,new Point3d(8200,400,0),20,AssemblyReporting.BuildMarkSpec(mark));
                    sp.CreateExtensionDictionary();
                    AssemblyDrawing.Write((DBDictionary)tr.GetObject(sp.ExtensionDictionary,OpenMode.ForRead),AssemblyTableDrawing.TableKey,new AssemblyTableDrawing.TableTag{MarkId=mark.Id,Kind="spec",AnnotationScale=20,SelfHandle=sp.Handle.ToString()},tr);
                    var vr=AssemblyTableDrawing.RenderTable(db,tr,space,null,AssemblyTableDrawing.PositionBelow(sp,20),20,AssemblyReporting.BuildMarkVrs(mark));
                    vr.CreateExtensionDictionary();
                    AssemblyDrawing.Write((DBDictionary)tr.GetObject(vr.ExtensionDictionary,OpenMode.ForRead),AssemblyTableDrawing.TableKey,new AssemblyTableDrawing.TableTag{MarkId=mark.Id,Kind="vrs",AnnotationScale=20,SelfHandle=vr.Handle.ToString()},tr);
                    vr.RecomputeTableBlock(true);
                    Assert(vr.GeometricExtents.MaxPoint.Y<sp.GeometricExtents.MinPoint.Y,"Demonstration spec and VRS tables have a real gap",log);
                    AssemblyDrawing.Save(db,tr,mark);
                    tr.Commit();
                }
                Assert(true,"Family #4 (3D Angled Pipe-to-Waler Alpha=60, Beta=10) inserted in active DWG",log);

                // Live parametric re-solve: change Alpha 60->35, Beta 10->20 (adds 6th stiffener, morphs gusset, tilts pipe & pipe-anchored view, updates tables!)
                using(var tr=db.TransactionManager.StartTransaction())
                {
                    var mark=AssemblyDrawing.Load(db,tr);
                    var refs=AssemblyDrawing.Synchronize(db,tr,mark);
                    int beforeCount=mark.Instances.Count;
                    mark.Parameters.Single(p=>p.Name=="Alpha").Value=35;
                    mark.Parameters.Single(p=>p.Name=="Beta").Value=20;
                    var report=ParametricEngine.Solve(mark);
                    ParametricCommands.ApplySolvedMark(db,tr,mark,refs,report);
                    Assert(mark.Instances.Count>beforeCount&&report.AddedInstances.Count>=1,"Live 3D re-solve (Alpha=35, Beta=20) added stiffener in ModelSpace ("+beforeCount+" -> "+mark.Instances.Count+")",log);
                    var views=AssemblyViews.Find(db,tr,mark);
                    Assert(views.Count==4,"All 4 views (including pipe-anchored 3D view & 1-1 section) rebuilt cleanly",log);
                    var demoTables=AssemblyDrawing.ModelSpace(db,tr).Cast<ObjectId>().Where(id=>!id.IsErased)
                        .Select(id=>tr.GetObject(id,OpenMode.ForRead) as Table).Where(t=>t!=null&&AssemblyTableDrawing.ReadTag(t,tr)?.MarkId==mark.Id).ToList();
                    var spec=demoTables.Single(t=>AssemblyTableDrawing.ReadTag(t,tr).Kind=="spec");
                    var vrs=demoTables.Single(t=>AssemblyTableDrawing.ReadTag(t,tr).Kind=="vrs");
                    if(!vrs.IsWriteEnabled)vrs.UpgradeOpen();
                    vrs.Position=AssemblyTableDrawing.PositionBelow(spec,20);
                    vrs.RecomputeTableBlock(true);
                    Assert(vrs.GeometricExtents.MaxPoint.Y<spec.GeometricExtents.MinPoint.Y,"Demonstration table gap survives live parameter re-solve",log);
                    tr.Commit();
                }

                // Each run owns a new directory: a previous result may still be open in AutoCAD.
                string outputDirectory=Path.Combine(Path.GetTempPath(),"Knot-E2E",Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(outputDirectory);
                string dwgPath=Path.Combine(outputDirectory,"kotnode_e2e_verified.dwg");
                db.SaveAs(dwgPath,DwgVersion.Current);
                Assert(File.Exists(dwgPath)&&new FileInfo(dwgPath).Length>10000,"Saved verified DWG: "+dwgPath,log);
                doc.Editor.WriteMessage("\nПроверенный DWG для NAE2ERELOAD: "+dwgPath+"\n");
                log.Add("ALL_E2E_PASSED");
            }
            catch(System.Exception ex)
            {
                log.Add("EXCEPTION: "+ex.ToString());
            }
            finally
            {
                File.WriteAllLines(reportPath,log,new UTF8Encoding(true));
            }
        }

        [CommandMethod("NAE2ERELOAD",CommandFlags.Modal)]
        public void VerifyReload()
        {
            string reportPath=Path.Combine(Path.GetTempPath(),"kotnode_e2e_reload_report.txt");
            var log=new List<string>();
            var doc=AcApp.DocumentManager.MdiActiveDocument;
            try
            {
                var db=doc.Database;
                using(var tr=db.TransactionManager.StartTransaction())
                {
                    var mark=AssemblyDrawing.Load(db,tr);
                    Assert(mark!=null&&mark.Code=="У-04-E2E","Reloaded saved DWG mark '"+(mark?.Code)+"'",log);
                    var refs=AssemblyDrawing.Synchronize(db,tr,mark);
                    Assert(refs.Count==mark.Instances.Count&&refs.Count>=9,"Synchronized all "+refs.Count+" instances after DWG reopen",log);
                    var views=AssemblyViews.Find(db,tr,mark);
                    Assert(views.Count==4,"Found all 4 parametric views after DWG reopen",log);
                    foreach(var v in views)ViewShell.RequireUnchanged(tr,v);
                    Assert(true,"ViewShell integrity stamp verified on all 4 views after DWG reopen",log);
                    int updatedViews=AssemblyViews.Update(db,tr,mark,refs);
                    int updatedTables=AssemblyTableDrawing.UpdateMarkTables(db,tr,mark);
                    Assert(updatedViews==4&&updatedTables==2,"Rebuilt all 4 views and 2 tables cleanly on reopened DWG",log);
                    tr.Commit();
                }
                log.Add("ALL_RELOAD_PASSED");
            }
            catch(System.Exception ex)
            {
                log.Add("EXCEPTION: "+ex.ToString());
            }
            finally
            {
                File.WriteAllLines(reportPath,log,new UTF8Encoding(true));
            }
        }
    }
}
