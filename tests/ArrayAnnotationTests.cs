using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KotNode.Core;

static class ArrayAnnotationTests
{
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS array annotation: "+message);}
    static ViewAnchor Anchor(Guid id,string key="anchor")=>new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=id,SourceKey=key,Param=0};
    static List<ParametricProjection.Curve2> Curves(AssemblyMark mark)
    {
        var rule=mark.PlacementRules.Last();var active=ArrayAnchors.Cells(rule).Where(id=>ArrayExclusions.IsActive(mark,id));
        var curves=active.Select(id=>{var p=mark.Instances.Single(i=>i.Id==id).Placement.Origin;return new ParametricProjection.Curve2{InstanceId=id,SourceKey="anchor",X0=p.X,Y0=p.Y,X1=p.X+10,Y1=p.Y,SourceFrom=0,SourceTo=1};}).ToList();
        var support=mark.Instances[0];double width=mark.Parts[0].Plate.Length;
        curves.Add(new ParametricProjection.Curve2{InstanceId=support.Id,SourceKey="left",X0=0,Y0=0,X1=0,Y1=1100,SourceTo=1});
        curves.Add(new ParametricProjection.Curve2{InstanceId=support.Id,SourceKey="right",X0=width,Y0=1100,X1=width,Y1=0,SourceTo=1});
        return curves;
    }
    static List<ResolvedDimension> Resolve(ViewDimension d,AssemblyMark mark,out int lost)=>ViewAnnotations.ResolveDimensions(new[]{d},Curves(mark),null,20,out lost,null,mark);
    static bool Sizes(List<ResolvedDimension> dims,params double[] values)=>dims.Count==values.Length&&dims.Select(d=>Math.Abs(d.B.X-d.A.X)).Zip(values,(a,b)=>Math.Abs(a-b)<1e-6).All(x=>x);
    public static void Run()
    {
        var m=new AssemblyMark();
        var support=m.AddPart(new PartDefinition{Name="Лист",Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=1400,Width=1100,Thickness=22}},new RigidPlacement());
        var bolt=m.AddPart(new PartDefinition{Name="Анкер",Position="2",IncludeInSpec=true,Kind=PartKind.Pipe,Pipe=new PipeShape{OuterDiameter=20,Thickness=2,Length=200}},new RigidPlacement());
        m.Parameters.Add(new MarkParameter{Name="Nx",Value=3});
        m.PlacementRules.Add(new PlacementRule{TargetInstanceId=bolt.Id,ExprX="200",ExprY="205"});
        m.PlacementRules.Add(new PlacementRule{Kind=PlacementRuleKind.RectangularArray,TargetInstanceId=bolt.Id,ExprX="500",ExprY="230",ExprCount="Nx",ExprCountY="4"});ParametricEngine.Solve(m);
        var rule=m.PlacementRules.Last();
        var chain=new ViewDimension{Kind=ViewDimensionKind.Horizontal,AnchorA=Anchor(bolt.Id),OffsetY=-100,
            Chain=new ViewDimensionChain{ArrayRuleId=rule.Id,Start=Anchor(support.Id,"left"),End=Anchor(support.Id,"right")}};
        var dims=Resolve(chain,m,out var lost);
        Check(lost==0&&Sizes(dims,200,500,500,200),"3 columns produce 200–500–500–200");
        Check(dims.All(d=>Math.Abs(d.LinePoint.Y-105)<1e-6),"all intervals share one baseline despite different boundary heights");
        var stable=dims[1].Source.Id;dims[1].Source.TextOffsetX=10;dims[1].Source.TextOffsetY=20;
        m.Parameters[0].Value=4;m.Parts[0].Plate.Length=1900;ParametricEngine.Solve(m);
        dims=Resolve(chain,m,out lost);Check(lost==0&&Sizes(dims,200,500,500,500,200),"column growth adds exactly one interval");
        Check(dims[1].Source.Id==stable&&dims[1].Source.TextOffsetX==10,"unchanged interval retains identity and manual text position");
        rule=m.PlacementRules.Last();var cells=ArrayAnchors.Cells(rule);ArrayExclusions.Set(m,cells[1],true);
        Check(Sizes(Resolve(chain,m,out lost),200,500,500,500,200),"excluding a single grid cell retains its surviving column");
        foreach(var id in cells.Where((id,i)=>i%4==1))ArrayExclusions.Set(m,id,true);
        dims=Resolve(chain,m,out lost);Check(Sizes(dims,200,1000,500,200),"excluding a whole intermediate column gives its actual 1000 gap");
        foreach(var id in cells.Where((id,i)=>i%4==0))ArrayExclusions.Set(m,id,true);
        dims=Resolve(chain,m,out lost);Check(Sizes(dims,1200,500,200),"excluding first column transfers boundary distance to first survivor");
        foreach(var id in cells)ArrayExclusions.Set(m,id,false);
        chain=Json.Copy(chain);m=Json.Copy(m);dims=Resolve(chain,m,out lost);
        Check(dims[1].Source.Id==stable&&dims[1].Source.TextOffsetY==20,"restoring a column and reopening restores its stored text offset");
        var ownerOffset=chain.OffsetY;ArrayAnnotations.CaptureChainOffset(chain,dims[1].Source,dims[1].Source.OffsetX,dims[1].Source.OffsetY+35);
        Check(Resolve(chain,m,out lost).All(d=>Math.Abs(d.LinePoint.Y-140)<1e-6)&&chain.OffsetY==ownerOffset+35,"moving one child moves the common baseline");
        var vertical=new ViewDimension{Kind=ViewDimensionKind.Vertical,AnchorA=Anchor(bolt.Id),OffsetX=-70,Chain=new ViewDimensionChain{ArrayRuleId=rule.Id,AcrossColumns=false}};
        var vd=Resolve(vertical,m,out lost);Check(vd.Count==3&&vd.All(d=>Math.Abs(d.B.Y-d.A.Y-230)<1e-6)&&vd.All(d=>Math.Abs(d.LinePoint.X-130)<1e-6),"four rows produce three vertical 230 intervals");
        var missing=Curves(m);missing.RemoveAll(c=>cells.Where((id,i)=>i%4==2).Contains(c.InstanceId));
        Check(ViewAnnotations.ResolveDimensions(new[]{chain},missing,null,20,out lost,null,m).Count==0&&lost>0,"unresolved live station does not silently create a misleading gap");
        var comb=new ViewLeader{Kind=ViewLeaderKind.Position,Target=Anchor(bolt.Id),TargetArrayId=rule.Id,CombLanding=new Point2(-100,-100),LandingOffsetX=-100,LandingOffsetY=-100};
        var leaders=ViewAnnotations.ResolveLeaders(new[]{comb},m,Curves(m),null,20,out lost);
        Check(leaders.Single().Tips.Count==16&&leaders.Single().Text=="2","one label resolves all 16 live array anchors");
        ArrayExclusions.Set(m,cells[0],true);leaders=ViewAnnotations.ResolveLeaders(new[]{comb},m,Curves(m),null,20,out lost);
        Check(leaders.Single().Landing.X==-100&&leaders.Single().Landing.Y==-100,"excluding the first instance preserves the common shelf position");
        Check(leaders.Single().Tips.Count==15&&leaders.Single().Text=="2","excluding the seed retains remaining comb teeth and correct position");
        var manual=new ViewLeader{Kind=ViewLeaderKind.Note,CustomText="H1-РШ\\PГОСТ 14098-91",Target=Anchor(cells[0]),ExtraTargets=new List<ViewAnchor>{Anchor(cells[1]),Anchor(cells[2])}};
        leaders=ViewAnnotations.ResolveLeaders(new[]{manual},m,Curves(m),null,20,out lost);
        Check(leaders.Single().Tips.Count==2&&lost==0,"excluded manually selected tip stays dormant without an error while remaining comb survives");
        var raw=Curves(m);var weld1=new ViewWeldOverlay{InstanceId=cells[1],SourceKey="anchor",From=0,To=1,LegMm=6,Style=ViewWeldStyle.Factory};
        var weld2=Json.Copy(weld1);weld2.Id=Guid.NewGuid();weld2.InstanceId=cells[2];
        var common=new ViewLeader{Kind=ViewLeaderKind.Weld,Target=new ViewAnchor{Kind=ViewAnchorKind.WeldMidpoint,WeldId=weld1.Id},
            ExtraTargets=new List<ViewAnchor>{new ViewAnchor{Kind=ViewAnchorKind.WeldMidpoint,WeldId=weld2.Id}},FullWeldLabel=true};
        Check(ViewAnnotations.ResolveLeaders(new[]{common},m,raw,new[]{weld1,weld2},20,out lost).Single().Tips.Count==2&&lost==0,"matching welds share one label");
        weld2.LegMm=8;
        Check(ViewAnnotations.ResolveLeaders(new[]{common},m,raw,new[]{weld1,weld2},20,out lost).Single().Tips.Count==1&&lost==1,"changed weld leg cannot retain an incorrect shared label");
        var repeatMark=new AssemblyMark();
        var seed=repeatMark.AddPart(new PartDefinition{Name="Повтор",Kind=PartKind.Pipe,Pipe=new PipeShape{OuterDiameter=20,Thickness=2,Length=200}},new RigidPlacement());
        repeatMark.PlacementRules.Add(new PlacementRule{Kind=PlacementRuleKind.LinearArray,TargetInstanceId=seed.Id,ExprX="100",ExprCount="3"});
        ParametricEngine.Solve(repeatMark);
        var before=Json.Copy(repeatMark);var rr=repeatMark.PlacementRules.Last();
        var repeatWelds=ArrayAnchors.Cells(rr).Select(id=>new ViewWeldOverlay{InstanceId=id,SourceKey="anchor",Style=ViewWeldStyle.Factory}).ToList();
        foreach(var w in repeatWelds)WeldCatalog.Register(repeatMark,w);
        before=Json.Copy(repeatMark);
        var repeatLeader=new ViewLeader{Kind=ViewLeaderKind.Weld,CombLanding=new Point2(50,-100),Target=new ViewAnchor{Kind=ViewAnchorKind.WeldMidpoint,WeldId=repeatWelds[0].Id},ExtraTargets=repeatWelds.Skip(1).Select(w=>new ViewAnchor{Kind=ViewAnchorKind.WeldMidpoint,WeldId=w.Id}).ToList()};
        var partial=Json.Copy(repeatLeader);partial.ExtraTargets.RemoveAt(1);
        rr.ExprCount="4";ParametricEngine.Solve(repeatMark);
        Check(!ArrayWeldAnnotations.Update(before,repeatMark,repeatWelds,new[]{partial})&&repeatWelds.Count==3,"partial comb does not imply repeated welding");
        Check(ArrayWeldAnnotations.Update(before,repeatMark,repeatWelds,new[]{repeatLeader})&&repeatWelds.Count==4&&repeatLeader.TargetArrayId==rr.Id,"complete homogeneous comb grows from three to four");
        var added=repeatWelds.Last().Id;before=Json.Copy(repeatMark);repeatMark.PlacementRules.Last().ExprCount="2";ParametricEngine.Solve(repeatMark);
        ArrayWeldAnnotations.Update(before,repeatMark,repeatWelds,new[]{repeatLeader});
        Check(ArrayWeldAnnotations.Targets(repeatLeader,repeatMark,repeatWelds).Count==2&&repeatWelds.Count==4,"shrink hides dormant targets without erasing stored welding");
        before=Json.Copy(repeatMark);repeatMark.PlacementRules.Last().ExprCount="4";ParametricEngine.Solve(repeatMark);
        ArrayWeldAnnotations.Update(before,repeatMark,repeatWelds,new[]{repeatLeader});
        Check(repeatWelds.Count==4&&repeatWelds.Last().Id==added&&ArrayWeldAnnotations.Targets(repeatLeader,repeatMark,repeatWelds).Count==4,"regrowth restores identical weld ID without duplication");
        // Real side projection: local plate thickness projects along world X.
        var ribMark=new AssemblyMark();
        var rib=ribMark.AddPart(new PartDefinition{Name="Ребро",Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=80,Width=120,Thickness=8}},
            new RigidPlacement{AxisX=new Vector3(0,0,-1),AxisY=new Vector3(0,1,0)});
        ribMark.PlacementRules.Add(new PlacementRule{Kind=PlacementRuleKind.LinearArray,TargetInstanceId=rib.Id,ExprX="100",ExprCount="3"});
        ParametricEngine.Solve(ribMark);
        var ribRule=ribMark.PlacementRules.Last();var lastRib=ArrayAnchors.Cells(ribRule).Last();
        var ribCurves=ParametricProjection.BuildStable(ribMark,new RigidPlacement(),false,true).Curves;
        var ribSnaps=ViewMidlineAnchors.AnnotationCandidates(ViewLineOverrides.Chain(ribCurves),ribCurves,ribMark,204,120,6,false,false);
        var endCenter=ribSnaps.Single(c=>c.Anchor.InstanceId==lastRib&&c.Anchor.Kind==ViewAnchorKind.PartExtremum);
        Check(Math.Abs(endCenter.Point.X-204)<1e-6&&Math.Abs(endCenter.Point.Y-120)<1e-6,"real third rib has an explicit projected end centre");
        var axisSnap=ribSnaps.First(c=>c.Anchor.InstanceId==lastRib&&c.Anchor.Kind==ViewAnchorKind.EdgeMidline);
        var roleCenter=ArrayAnchors.Bind(endCenter.Anchor,ribRule,ArrayAnchorRole.Last,ArrayAnchorRole.First,2,0);
        var roleAxis=ArrayAnchors.Bind(axisSnap.Anchor,ribRule,ArrayAnchorRole.Last,ArrayAnchorRole.First,2,0);
        Check(Math.Abs(ViewAnnotations.ResolveAnchor(roleAxis,ribCurves,null,20,out _,null,ribMark).X-204)<1e-6,"array role resolves both semantic midline edges");
        // Even if one side is missing from the displayed chains, raw geometry
        // provides the same candidate; the ordinary corner still works.
        var visibleRibs=ribCurves.Where(c=>c.InstanceId!=lastRib||Math.Abs(c.X0-208)>1e-6||Math.Abs(c.X1-208)>1e-6).ToList();
        Check(ViewMidlineAnchors.AnnotationCandidates(ViewLineOverrides.Chain(visibleRibs),ribCurves,ribMark,204,120,6,false,false)
            .Any(c=>c.Anchor.InstanceId==lastRib&&c.Anchor.Kind==ViewAnchorKind.EdgeMidline),"raw geometry restores axis candidate when a displayed side is suppressed");
        ribMark.PlacementRules.Last().ExprCount="4";ribMark.Parts[0].Plate.Thickness=12;ParametricEngine.Solve(ribMark);
        ribCurves=ParametricProjection.BuildStable(ribMark,new RigidPlacement(),false,true).Curves;
        Check(Math.Abs(ViewAnnotations.ResolveAnchor(Json.Copy(roleCenter),ribCurves,null,20,out _,null,ribMark).X-306)<1e-6,"last rib end centre follows count and thickness after serialization");
        Check(Math.Abs(ViewAnnotations.ResolveAnchor(Json.Copy(roleAxis),ribCurves,null,20,out _,null,ribMark).X-306)<1e-6,"both midline edges follow new last rib after resize");
        var scene=ViewComposition.Scene(m,null);var projected=ParametricProjection.BuildStable(scene,new RigidPlacement(),false,true).Curves;
        var actual=new ViewDimension{Kind=ViewDimensionKind.Horizontal,AnchorA=new ViewAnchor{Kind=ViewAnchorKind.PartExtremum,InstanceId=bolt.Id,Axis=0,Sign=1},
            Chain=new ViewDimensionChain{ArrayRuleId=rule.Id},OffsetY=-100};
        var actualDims=ViewAnnotations.ResolveDimensions(new[]{actual},projected,null,20,out lost,null,m);
        Check(lost==0&&actualDims.Count==3&&actualDims.All(d=>Math.Abs(d.B.X-d.A.X-500)<1e-6),"chain resolves real stable projected geometry across partially excluded grid");
        var family=new NodeFamilyTemplate{Schema=3,Name="Цепочка",Mark=m,Views=new List<FamilyViewTemplate>{new FamilyViewTemplate{Dimensions=new List<ViewDimension>{chain},Leaders=new List<ViewLeader>{comb,manual}}}};
        var copy=NodeFamilyLibrary.Instantiate(Json.Copy(family),"НОВЫЙ","Узел");
        Check(copy.Views[0].Dimensions[0].Chain.ArrayRuleId==rule.Id&&copy.Views[0].Leaders[0].TargetArrayId==rule.Id,"family preserves chain and comb array associations");
        m.AnnotationScale=50;m.Schema=22;m.Validate();Check(Json.Copy(m).AnnotationScale==50,"node scale persists in model JSON");
        foreach(var value in new[]{0.0,-1,1001,double.NaN,double.PositiveInfinity})
        {var bad=Json.Copy(m);bad.AnnotationScale=value;bool rejected=false;try{bad.Validate();}catch(InvalidDataException){rejected=true;}Check(rejected,"reject invalid node scale "+value);}

        // Row/column sliced comb leaders, arbitrary grid sizes (1x1..5x6), weld rules, and inclined axes
        var gm=new AssemblyMark{Schema=31};
        gm.Parameters.Add(new MarkParameter{Name="Nx",Value=3});
        gm.Parameters.Add(new MarkParameter{Name="Ny",Value=4});
        var plate=gm.AddPart(new PartDefinition{Name="Плита",Position="1",IncludeInSpec=true,Kind=PartKind.RectangularPlate,
            Plate=new RectangularPlateShape{Length=2000,Width=2000,Thickness=22}},new RigidPlacement());
        var rebar=gm.AddPart(new PartDefinition{Name="Анкер",Position="6",IncludeInSpec=true,Kind=PartKind.Rebar,
            Rebar=new RebarShape{Diameter=20,BendRadii=new List<double>{90},Points=new List<Vector3>{new Vector3(0,0,0),new Vector3(100,0,0),new Vector3(100,0,-800)}}},
            new RigidPlacement{Origin=new Vector3(200,200,0)});
        gm.PlacementRules.Add(new PlacementRule{Kind=PlacementRuleKind.RectangularArray,TargetInstanceId=rebar.Id,ExprX="300",ExprY="300",ExprCount="Nx",ExprCountY="Ny"});
        ParametricEngine.Solve(gm);
        var gRule=gm.PlacementRules.Single();
        var gDef=new WeldDefinition{LegMm=6,Style=ViewWeldStyle.Factory};gm.WeldDefinitions.Add(gDef);
        var gConn=new WeldConnectionRule{SourcePrimaryId=rebar.Id,SourceSecondaryId=plate.Id,FixedSecondaryId=plate.Id,DefinitionId=gDef.Id,
            PrimaryScope=new AnnotationScope{Kind=AnnotationScopeKind.Array,ArrayRuleId=gRule.Id}};
        gm.WeldConnectionRules.Add(gConn);
        var gCurves=ParametricProjection.BuildStable(gm,new RigidPlacement(),false,true).Curves;
        var rebarEdge=gCurves.First(c=>c.InstanceId==rebar.Id&&ViewLineOverrides.HasSource(c));
        var gWeldPres=new AnnotationRule{Schema=2,OwnerViewId=Guid.NewGuid(),SourceInstanceId=rebar.Id,ConnectionRuleId=gConn.Id,Scope=Json.Copy(gConn.PrimaryScope),
            Template=new AnnotationTemplate{Weld=new ViewWeldOverlay{InstanceId=rebar.Id,SourceKey=rebarEdge.SourceKey,DefinitionId=gDef.Id}}};
        var gRowPos=new ViewLeader{Kind=ViewLeaderKind.Position,Target=new ViewAnchor{Kind=ViewAnchorKind.PartExtremum,InstanceId=rebar.Id,Axis=0,Sign=1},
            TargetArrayId=gRule.Id,TargetSliceKind=ArraySliceKind.Row,TargetSliceRole=ArrayAnchorRole.Last,LandingOffsetX=80,LandingOffsetY=-100};
        var gRowWeldSample=AnnotationRules.Expand(gm,gWeldPres.OwnerViewId,new[]{gWeldPres},false).Welds.First();
        var gRowWeld=new ViewLeader{Kind=ViewLeaderKind.Weld,Target=WeldConnections.Anchor(gRowWeldSample),
            TargetConnectionRuleId=gConn.Id,TargetSliceKind=ArraySliceKind.Row,TargetSliceRole=ArrayAnchorRole.First,
            FullWeldLabel=true,WeldDesignation="Н1-Рш",WeldStandard="ГОСТ 14098-91",LandingOffsetX=80,LandingOffsetY=120};
        var gChainX=new ViewDimension{Kind=ViewDimensionKind.Horizontal,AnchorA=new ViewAnchor{Kind=ViewAnchorKind.PartExtremum,InstanceId=rebar.Id,Axis=0,Sign=1},
            OffsetY=-80,Chain=new ViewDimensionChain{ArrayRuleId=gRule.Id,AcrossColumns=true,
                Start=new ViewAnchor{Kind=ViewAnchorKind.PartExtremum,InstanceId=plate.Id,Axis=0,Sign=-1},
                End=new ViewAnchor{Kind=ViewAnchorKind.PartExtremum,InstanceId=plate.Id,Axis=0,Sign=1}}};
        foreach(var cfg in new[]{Tuple.Create(3,4),Tuple.Create(1,1),Tuple.Create(1,4),Tuple.Create(4,1),Tuple.Create(5,6),Tuple.Create(3,4)})
        {
            gm.Parameters[0].Value=cfg.Item1;gm.Parameters[1].Value=cfg.Item2;ParametricEngine.Solve(gm);
            var curCurves=ParametricProjection.BuildStable(gm,new RigidPlacement(),false,true).Curves;
            var expandedWelds=AnnotationRules.Expand(gm,gWeldPres.OwnerViewId,new[]{gWeldPres},false).Welds;
            var resolvedWeldLeaders=ViewAnnotations.ResolveLeaders(new[]{gRowWeld},gm,curCurves,expandedWelds,20,out var lLostW);
            var resolvedPosLeaders=ViewAnnotations.ResolveLeaders(new[]{gRowPos},gm,curCurves,expandedWelds,20,out var lLostP);
            var resolvedGridX=ViewAnnotations.ResolveDimensions(new[]{gChainX},curCurves,expandedWelds,20,out var lLostD,null,gm);
            Check(expandedWelds.Count==cfg.Item1*cfg.Item2&&lLostW==0&&lLostP==0&&lLostD==0&&
                resolvedWeldLeaders.Single().Tips.Count==cfg.Item1&&resolvedPosLeaders.Single().Tips.Count==cfg.Item1&&
                resolvedGridX.Count==cfg.Item1+1,"grid "+cfg.Item1+"x"+cfg.Item2+" keeps row-sliced combs, weld count and chain with zero unmatched");
        }
        // Out-of-cut-plane active cells on section view skip without false unmatched
        var oneRowIds=ArrayAnchors.Cells(gm.PlacementRules.Single()).Take(3).ToList();
        var sectionOnlyCurves=ParametricProjection.BuildStable(gm,new RigidPlacement(),false,true).Curves
            .Where(c=>oneRowIds.Contains(c.InstanceId)||c.InstanceId==plate.Id).ToList();
        var allRowsPos=new ViewLeader{Kind=ViewLeaderKind.Position,Target=new ViewAnchor{Kind=ViewAnchorKind.PartExtremum,InstanceId=rebar.Id,Axis=0,Sign=1},
            TargetArrayId=gRule.Id,LandingOffsetX=80,LandingOffsetY=-100};
        var partialSec=ViewAnnotations.ResolveLeaders(new[]{allRowsPos},gm,sectionOnlyCurves,null,20,out var secLost);
        Check(secLost==0&&partialSec.Single().Tips.Count==3,"section view seeing only one row skips unprojected active cells without unmatched");
        ViewAnnotations.ResolveLeaders(new[]{allRowsPos},gm,new List<ParametricProjection.Curve2>(),null,20,out var allMissingLost);
        Check(allMissingLost>0,"completely absent curves still report lost array leader");
        // Inclined centerline axis and SingleArrow view-direction callout
        var inclPlate=new AssemblyMark();
        var bar=inclPlate.AddPart(new PartDefinition{Name="Труба",Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=100,Width=20,Thickness=10}},new RigidPlacement());
        var iCurves=new List<ParametricProjection.Curve2>{
            new ParametricProjection.Curve2{InstanceId=bar.Id,SourceKey="top:edge:0",X0=0,Y0=0,X1=86.602540378,Y1=50,SourceFrom=0,SourceTo=1}};
        var iAxis=new ViewAxisMark{OverhangScale=1,
            Center=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=bar.Id,SourceKey="top:edge:0",Param=0},
            End=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=bar.Id,SourceKey="top:edge:0",Param=1}};
        var axStrokes=ViewAnnotations.BuildAxes(new[]{iAxis},iCurves,20,out var axLost,inclPlate);
        Check(axLost==0&&axStrokes.Count==1&&Math.Abs((axStrokes[0].X1-axStrokes[0].X0)-(100+40)*Math.Cos(Math.PI/6))<1e-5&&
            Math.Abs((axStrokes[0].Y1-axStrokes[0].Y0)-(100+40)*Math.Sin(Math.PI/6))<1e-5,"inclined axis extends with overhang along rotated endpoints");
        var singleCallout=new ViewSectionCallout{Label="Вид Г",SingleArrow=true,DirectionSign=1,
            Start=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=bar.Id,SourceKey="top:edge:0",Param=0},
            End=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=bar.Id,SourceKey="top:edge:0",Param=1}};
        var cg=ViewAnnotations.BuildSectionCallouts(new[]{singleCallout},iCurves,null,20,out var cLost,inclPlate);
        Check(cLost==0&&cg.ThickLines.Count==0&&cg.ThinLines.Count==1&&cg.Arrows.Count==1&&cg.Labels.Single().Item3=="Г","single-arrow callout renders arrow and short view letter without thick cut strokes");

        // AnnotationScope.SliceKind filters AnnotationRule (Line and Weld) to front row across 3x4 -> 5x6
        var rowLineRule=new AnnotationRule{OwnerViewId=gWeldPres.OwnerViewId,SourceInstanceId=rebar.Id,
            Scope=new AnnotationScope{Kind=AnnotationScopeKind.Array,ArrayRuleId=gRule.Id,SliceKind=ArraySliceKind.Row,RowRole=ArrayAnchorRole.First},
            Template=new AnnotationTemplate{Line=new ViewLineOverride{InstanceId=rebar.Id,SourceKey="anchor",Mode=ViewLineMode.Hidden,Scope=ViewLineScope.Edge}}};
        var rowWeldRule=new AnnotationRule{Schema=2,OwnerViewId=gWeldPres.OwnerViewId,SourceInstanceId=rebar.Id,ConnectionRuleId=gConn.Id,
            Scope=new AnnotationScope{Kind=AnnotationScopeKind.Array,ArrayRuleId=gRule.Id,SliceKind=ArraySliceKind.Row,RowRole=ArrayAnchorRole.First},
            Template=new AnnotationTemplate{Weld=new ViewWeldOverlay{InstanceId=rebar.Id,SourceKey=rebarEdge.SourceKey,DefinitionId=gDef.Id}}};
        gm.Parameters[0].Value=5;gm.Parameters[1].Value=6;ParametricEngine.Solve(gm);
        var sliceExp=AnnotationRules.Expand(gm,gWeldPres.OwnerViewId,new[]{rowLineRule,rowWeldRule},false);
        Check(sliceExp.Lines.Count==5&&sliceExp.Welds.Count==5&&sliceExp.LostRules==0,"AnnotationScope.SliceKind=Row isolates only front row (5 of 30) for lines and welds");

        // EdgeIntersection with AllowExtension=true resolves virtual corner for Angular dimensions across a bend gap
        var gapId=Guid.NewGuid();var platId=Guid.NewGuid();
        double s30=Math.Sin(Math.PI/6),c30=Math.Cos(Math.PI/6);
        var extCurves=new List<ParametricProjection.Curve2>{
            new ParametricProjection.Curve2{InstanceId=platId,SourceKey="plat:bot",X0=0,Y0=0,X1=200,Y1=0,SourceFrom=0,SourceTo=1},
            new ParametricProjection.Curve2{InstanceId=gapId,SourceKey="bar:leg",X0=100,Y0=-13.4,X1=100-200*c30,Y1=-13.4-200*s30,SourceFrom=0,SourceTo=1}
        };
        var strictVtx=new ViewAnchor{Kind=ViewAnchorKind.EdgeIntersection,InstanceId=gapId,SourceKey="bar:leg",Param=0.5,
            Secondary=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=platId,SourceKey="plat:bot",Param=0.1}};
        var extVtx=new ViewAnchor{Kind=ViewAnchorKind.EdgeIntersection,InstanceId=gapId,SourceKey="bar:leg",Param=0.5,AllowExtension=true,
            Secondary=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=platId,SourceKey="plat:bot",Param=0.1}};
        var legEnd=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=gapId,SourceKey="bar:leg",Param=0.5};
        var platEnd=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=platId,SourceKey="plat:bot",Param=0.05};
        ViewAnnotations.ResolveDimensions(new[]{new ViewDimension{Kind=ViewDimensionKind.Angular,Vertex=strictVtx,AnchorA=platEnd,AnchorB=legEnd}},extCurves,null,20,out var strictLost);
        var extDims=ViewAnnotations.ResolveDimensions(new[]{new ViewDimension{Kind=ViewDimensionKind.Angular,Vertex=extVtx,AnchorA=platEnd,AnchorB=legEnd}},extCurves,null,20,out var extLost);
        Check(strictLost==1&&extLost==0&&extDims.Count==1,"EdgeIntersection AllowExtension=true resolves non-touching bend corner");
        double ux=extDims[0].A.X-extDims[0].Center.X,uy=extDims[0].A.Y-extDims[0].Center.Y;
        double vx=extDims[0].B.X-extDims[0].Center.X,vy=extDims[0].B.Y-extDims[0].Center.Y;
        double angDeg=Math.Acos((ux*vx+uy*vy)/(Math.Sqrt(ux*ux+uy*uy)*Math.Sqrt(vx*vx+vy*vy)))*180.0/Math.PI;
        Check(Math.Abs(angDeg-30.0)<1e-4,"Angular dimension over AllowExtension virtual corner measures exact 30 degrees");

        // ViewSectionCallout StartOffset/EndOffset move both section cut strokes and SingleArrow view callouts cleanly
        var movedSection=new ViewSectionCallout{Label="1-1",DirectionSign=1,StartOffsetX=10,StartOffsetY=20,EndOffsetX=-5,EndOffsetY=20,
            Start=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=bar.Id,SourceKey="top:edge:0",Param=0},
            End=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=bar.Id,SourceKey="top:edge:0",Param=1}};
        var resSec=ViewAnnotations.ResolveSectionCallouts(new[]{movedSection},new[]{
            new ParametricProjection.Curve2{InstanceId=bar.Id,SourceKey="top:edge:0",X0=0,Y0=0,X1=100,Y1=0,SourceFrom=0,SourceTo=1}
        },null,20,out var resLost,inclPlate);
        Check(resLost==0&&resSec.Count==1&&Math.Abs(resSec[0].Start.X-10)<1e-6&&Math.Abs(resSec[0].Start.Y-20)<1e-6&&
            Math.Abs(resSec[0].End.X-95)<1e-6&&Math.Abs(resSec[0].End.Y-20)<1e-6,"ResolveSectionCallouts applies StartOffset/EndOffset to 2-sided callouts");
        var movedArrow=new ViewSectionCallout{Label="Вид Г",SingleArrow=true,DirectionSign=-1,StartOffsetY=200,EndOffsetX=40,EndOffsetY=200,
            Start=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=bar.Id,SourceKey="top:edge:0",Param=0.2},
            End=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=bar.Id,SourceKey="top:edge:0",Param=0.8}};
        var resArr=ViewAnnotations.ResolveSectionCallouts(new[]{movedArrow},new[]{
            new ParametricProjection.Curve2{InstanceId=bar.Id,SourceKey="top:edge:0",X0=0,Y0=0,X1=100,Y1=0,SourceFrom=0,SourceTo=1}
        },null,20,out var arrLost,inclPlate);
        Check(arrLost==0&&resArr.Count==1&&Math.Abs(resArr[0].ArrowTip.X-50)<1e-6&&Math.Abs(resArr[0].ArrowTip.Y-200)<1e-6&&
            Math.Abs(resArr[0].ArrowTail.X-90)<1e-6,"ResolveSectionCallouts shifts SingleArrow tip and tail independently");
    }
}
