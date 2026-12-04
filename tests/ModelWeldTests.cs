using System;
using System.Linq;
using System.Collections.Generic;
using KotNode.Core;

static class ModelWeldTests
{
    static void Check(bool condition,string message)
    {if(!condition)throw new Exception(message);Console.WriteLine("PASS model weld: "+message);}

    // Reduced regression fixture from the supplied family: exact bent-bar
    // dimensions, plate thickness, 3x4 spacing and section 2-2 through bar axis.
    // Coordinates translated to the plate origin; no project data is stored.
    static void BentAnchorFullSection()
    {
        var mark=new AssemblyMark{Schema=32};
        var plate=mark.AddPart(new PartDefinition{Name="Plate",Kind=PartKind.RectangularPlate,
            Plate=new RectangularPlateShape{Length=1200,Width=1100,Thickness=22}},new RigidPlacement());
        var bar=mark.AddPart(new PartDefinition{Name="Bent anchor",Kind=PartKind.Rebar,
            Rebar=new RebarShape{Diameter=20,BendRadii=new List<double>{90},
                Points=new List<Vector3>{new Vector3(0,0,0),new Vector3(-124.11542731880104,0,0),
                    new Vector3(-837.820323027551,0,-412.05771365940046)}}},
            new RigidPlacement{Origin=new Vector3(250,205,-10)});
        var array=new PlacementRule{Kind=PlacementRuleKind.RectangularArray,TargetInstanceId=bar.Id,
            ExprX="400",ExprY="230",ExprCount="3",ExprCountY="4"};
        mark.PlacementRules.Add(array);ParametricEngine.Solve(mark);
        var def=new WeldDefinition{LegMm=6};mark.WeldDefinitions.Add(def);
        var rule=new WeldConnectionRule{SourcePrimaryId=bar.Id,SourceSecondaryId=plate.Id,
            FixedSecondaryId=plate.Id,DefinitionId=def.Id,
            PrimaryScope=new AnnotationScope{Kind=AnnotationScopeKind.Array,ArrayRuleId=array.Id},
            ModelPath=new ModelWeldPath{Top=false,FaceKey="spatial:Rebar:cut:seg:0"}};
        mark.WeldConnectionRules.Add(rule);
        var frame=new RigidPlacement{Origin=new Vector3(1050,195,-10),
            AxisX=new Vector3(1,0,0),AxisY=new Vector3(0,-1,0)};
        var visibility=ModelWelds.CreateVisibility(mark,frame,true);
        var pairs=WeldConnections.Resolve(mark,rule).Where(c=>c.State==AnnotationReferenceState.Active).ToList();
        Check(pairs.Count==12,"bent anchor fixture has twelve active array connections");
        foreach(var pair in pairs)
        {
            var inst=mark.Instances.Single(i=>i.Id==pair.PrimaryId);
            double center=frame.Origin.Y-inst.Placement.Origin.Y;
            var image=new ViewWeldOverlay{InstanceId=pair.PrimaryId,SourceKey=ModelWelds.Source(rule.Id),LegMm=6};
            var projected=ModelWelds.Project(pair.Path,frame,true,pair.PrimaryId,rule.Id,visibility,10,true).ToList();
            var strokes=ViewWelds.Build(projected,new[]{image},20,out var unmatched);
            Check(unmatched==0&&strokes.Any(s=>s.Y0>center+10.01||s.Y1>center+10.01)&&
                strokes.Any(s=>s.Y0<center-10.01||s.Y1<center-10.01)&&
                strokes.All(s=>Math.Min(s.Y0,s.Y1)>=center+10-1e-6||Math.Max(s.Y0,s.Y1)<=center-10+1e-6),
                "full section 2-2 draws both rows outside bent anchor "+pair.SlotKey);
            Check(!WeldSections.ModelSection(pair.Path,frame,image).Any(),
                "longitudinal weld behind cut is not a transverse weld patch");
        }
        var removed=new RigidPlacement{Origin=new Vector3(0,0,1),AxisX=frame.AxisX,AxisY=frame.AxisY};
        // Normal points down; weld root at z=0 is in the removed half-space.
        Check(!ModelWelds.Project(pairs[0].Path,removed,true,pairs[0].PrimaryId,rule.Id,null,10,true).Any(),
            "full section still clips welds in front of cutting plane");
    }

    static void RibObstacles()
    {
        var mark=new AssemblyMark{Schema=32};
        var basePlate=mark.AddPart(new PartDefinition{Name="Base",Kind=PartKind.RectangularPlate,
            Plate=new RectangularPlateShape{Length=500,Width=500,Thickness=20}},new RigidPlacement());
        var rib=mark.AddPart(new PartDefinition{Name="Rib",Kind=PartKind.RectangularPlate,
            Plate=new RectangularPlateShape{Length=400,Width=100,Thickness=20}},
            new RigidPlacement{Origin=new Vector3(20,100,20),AxisX=new Vector3(1,0,0),AxisY=new Vector3(0,0,1)});
        var cross=mark.AddPart(new PartDefinition{Name="Cross",Kind=PartKind.RectangularPlate,
            Plate=new RectangularPlateShape{Length=100,Width=80,Thickness=8}},
            new RigidPlacement{Origin=new Vector3(200,100,20),AxisX=new Vector3(0,1,0),AxisY=new Vector3(0,0,1)});
        var def=new WeldDefinition{LegMm=6};mark.WeldDefinitions.Add(def);
        var roots=ModelWelds.Contact(mark,rib.Id,basePlate.Id,true).Where(s=>Math.Abs(s.B.X-s.A.X)>399).ToList();
        Check(roots.Count==2,"rib has two independent root edges");
        var trim=ModelWelds.CreateTrimmer(mark);
        var split=trim(rib.Id,basePlate.Id,roots);
        Check(split.Count==3&&Math.Abs(split.Sum(s=>Math.Abs(s.B.X-s.A.X))-792)<1e-5,
            "cross rib splits only the obstructed flank by its thickness");
        Check(split.All(s=>s.SourceFrom.HasValue&&s.SourceTo.HasValue),"trimmed pieces retain original source intervals");
        Check(split.Count(s=>s.ObstacleStart)+split.Count(s=>s.ObstacleEnd)==2,"only two sides of the physical gap are flagged");
        var gapRule=Guid.NewGuid();var gapFrame=new RigidPlacement();
        var gapCurves=ModelWelds.Project(split,gapFrame,false,rib.Id,gapRule).ToList();
        var splitSide=split.Where(s=>s.ObstacleStart||s.ObstacleEnd).ToList();
        var gapY=splitSide[0].A.Y;
        foreach(var style in new[]{ViewWeldStyle.Site,ViewWeldStyle.Factory})
        {
            var gapImage=new ViewWeldOverlay{InstanceId=rib.Id,SourceKey=ModelWelds.Source(gapRule),Style=style,ObstacleClearanceMm=30};
            var projectedSide=gapCurves.Where(c=>Math.Abs(c.Y0-gapY)<1e-7).ToList();
            var graphic=ViewWelds.Build(projectedSide,new[]{gapImage},20,out var unmatchedGap);
            Check(unmatchedGap==0&&graphic.Count>0&&graphic.All(s=>Math.Max(s.X0,s.X1)<=170+1e-6||Math.Min(s.X0,s.X1)>=238-1e-6),"full glyphs respect 30 mm clearance around 8 mm obstacle");
            gapImage.ObstacleClearanceMm=1000;
            Check(ViewWelds.Build(projectedSide,new[]{gapImage},20,out unmatchedGap).Count==0&&unmatchedGap==0,"large graphical clearance safely hides short fragments");
        }
        var obstructed=roots.Single(s=>trim(rib.Id,basePlate.Id,new List<ModelWeldSegment>{s}).Count==2);
        var rule=new WeldConnectionRule{SourcePrimaryId=rib.Id,SourceSecondaryId=basePlate.Id,
            FixedSecondaryId=basePlate.Id,DefinitionId=def.Id,PrimaryScope=new AnnotationScope{InstanceId=rib.Id},
            ModelPath=new ModelWeldPath{Top=true,FaceKey=obstructed.FaceKey}};
        mark.WeldConnectionRules.Add(rule);
        var pair=WeldConnections.Resolve(mark,rule).Single();
        Check(pair.State==AnnotationReferenceState.Active&&pair.Path.Count==2,"one connection owns both trimmed fragments");
        var noProjection=new ViewWeldOverlay{InstanceId=rib.Id,SourceKey=ModelWelds.Source(rule.Id),ConnectionRuleId=rule.Id,ConnectionSlotKey=pair.SlotKey,ConnectionId=pair.Id};
        int absent=0,failures=0;
        Check(ViewWelds.Build(new ParametricProjection.Curve2[0],new[]{noProjection},20,out var absentErrors,mark,reportFailure:(w,why)=>failures++,reportNoProjection:w=>absent++).Count==0&&absentErrors==0&&absent==1&&failures==0,
            "active physical seam without a longitudinal projection is not an error");
        var missingEdge=new ViewWeldOverlay{InstanceId=rib.Id,SourceKey="missing-edge"};
        Check(ViewWelds.Build(new ParametricProjection.Curve2[0],new[]{missingEdge},20,out absentErrors,mark,reportFailure:(w,why)=>failures++).Count==0&&absentErrors==1&&failures==1,
            "missing manually referenced 2D edge remains a reported failure");
        using(var batch=WeldConnections.BeginReadBatch(mark))
        {
            for(int i=0;i<20;i++)
            {
                Check(WeldConnections.Resolve(mark,rule).Single().Path.Count==2,"cached path matches uncached path");
                Check(WeldConnections.State(mark,rule.Id,pair.SlotKey)==AnnotationReferenceState.Active,"cached state remains active");
            }
            using(var nested=WeldConnections.BeginReadBatch(mark))
                Check(WeldConnections.Resolve(mark,rule).Single().Id==pair.Id&&nested.ResolvedRules==1,"nested read scope shares one solved rule");
            Check(batch.ResolvedRules==1&&batch.CacheHits==40,"repeated consumers resolve geometry exactly once per batch");
        }
        rule.ModelPath.TrimObstacles=false;
        using(var next=WeldConnections.BeginReadBatch(mark))
            Check(WeldConnections.Resolve(mark,rule).Single().Path.Count==1&&next.ResolvedRules==1,"new read scope sees changed trim option");
        Check(WeldConnections.Resolve(mark,rule).Single().Path.Count==1,"manual trim override restores uninterrupted root");
        rule.ModelPath.TrimObstacles=null;
        cross.Placement.Origin.X=260;
        var moved=WeldConnections.Resolve(mark,rule).Single();
        Check(moved.Id==pair.Id&&moved.Path.Any(s=>Math.Abs(s.A.X-260)<1e-5||Math.Abs(s.B.X-260)<1e-5),"moving obstacle shifts gap without changing connection identity");
        mark.Instances.RemoveAll(i=>i.Id==cross.Id);
        Check(WeldConnections.Resolve(mark,rule).Single().Path.Count==1,"removing cross rib restores root");
    }

    public static void Run()
    {
        BentAnchorFullSection();
        RibObstacles();
        var mark=new AssemblyMark{Schema=32};
        var plate=mark.AddPart(new PartDefinition{Name="Плита",Kind=PartKind.RectangularPlate,
            Plate=new RectangularPlateShape{Length=4000,Width=4000,Thickness=12}},new RigidPlacement{
            Origin=new Vector3(-2000,-2000,0)});
        var physical=new ModelWeldSegment{A=new Vector3(-50,0,-1),B=new Vector3(50,0,-1),
            PlateNormal=new Vector3(0,0,-1),AlongPart=new Vector3(0,0,-1),AlongPlate=new Vector3(0,1,0)};
        var path=new List<ModelWeldSegment>{physical};
        var ruleId=Guid.NewGuid();
        var topView=new RigidPlacement();
        var bottomView=new RigidPlacement{AxisX=new Vector3(1,0,0),AxisY=new Vector3(0,-1,0)};
        var hidden=ModelWelds.Project(path,topView,false,plate.Id,ruleId,ModelWelds.CreateVisibility(mark,topView,false)).ToList();
        var visible=ModelWelds.Project(path,bottomView,false,plate.Id,ruleId,ModelWelds.CreateVisibility(mark,bottomView,false)).ToList();
        Check(hidden.Count>0&&hidden.All(c=>c.Hidden)&&visible.Count>0&&visible.All(c=>!c.Hidden),"plate hides underside weld only from above");
        foreach(var style in new[]{ViewWeldStyle.Factory,ViewWeldStyle.Site})
        {
            var image=new ViewWeldOverlay{InstanceId=plate.Id,SourceKey=ModelWelds.Source(ruleId),Style=style};
            var invisible=ViewWelds.Build(hidden,new[]{image},20,out var unmatchedHidden);
            Check(invisible.Count>0&&invisible.All(s=>s.Hidden)&&unmatchedHidden==0,
                "fully occluded spatial weld is drawn as invisible marks");
            Check(ViewWelds.Build(visible,new[]{image},20,out _).Count>0,"visible spatial weld remains drawn");
            image.ModelHiddenOverride=false;
            Check(ViewWelds.Build(hidden,new[]{image},20,out _).Count>0,"manual visible override still displays occluded seam");
            image.ModelHiddenOverride=true;
            Check(ViewWelds.Build(visible,new[]{image},20,out _).Count==0,"manual hidden override suppresses visible seam");
            Check(ViewWelds.Build(visible,new[]{image},20,out _,includeHiddenModel:true).Count>0,
                "hidden seam remains available to a saved leader");
            image.ModelHiddenOverride=null;
            image.ModelVisibility=ModelWeldVisibility.Hidden;
            Check(ViewWelds.Build(visible,new[]{image},20,out _).All(s=>s.Hidden)&&ViewWelds.Build(visible,new[]{image},20,out _).Count>0,"forced invisible is different from suppression");
            image.ModelVisibility=ModelWeldVisibility.Auto;
            var partial=new[]{new ParametricProjection.Curve2{InstanceId=plate.Id,SourceKey=image.SourceKey,
                X0=0,Y0=0,X1=150,Y1=0,SourceFrom=0,SourceTo=.5,Hidden=true,WeldSideY=1},
                new ParametricProjection.Curve2{InstanceId=plate.Id,SourceKey=image.SourceKey,
                X0=150,Y0=0,X1=300,Y1=0,SourceFrom=.5,SourceTo=1,WeldSideY=1}};
            var both=ViewWelds.Build(partial,new[]{image},20,out var missingPartial);
            Check(missingPartial==0&&both.Any(s=>s.Hidden)&&both.Any(s=>!s.Hidden),"automatic visibility draws both types");
            image.ModelVisibility=ModelWeldVisibility.VisibleOnly;
            var remaining=ViewWelds.Build(partial,new[]{image},20,out missingPartial);
            Check(missingPartial==0&&remaining.Count>0&&remaining.All(s=>s.X0>=150-1e-7&&s.X1>=150-1e-7),"visible-only suppresses occluded fragment");
            image.ModelVisibility=ModelWeldVisibility.Auto;
            ViewWelds.SetVisibilityFragment(image,0,.5,ModelWeldVisibility.Suppressed);
            image=Json.Copy(image);
            remaining=ViewWelds.Build(partial,new[]{image},20,out missingPartial);
            Check(missingPartial==0&&remaining.Count>0&&remaining.All(s=>s.X0>=150-1e-7&&s.X1>=150-1e-7),"saved fragment override suppresses only selected range");
            partial[0].X1=200;partial[1].X0=200;partial[1].X1=400;
            remaining=ViewWelds.Build(partial,new[]{image},20,out _);
            Check(remaining.Count>0&&remaining.All(s=>s.X0>=200-1e-7&&s.X1>=200-1e-7),"fragment fractions follow changed projected length");
            ViewWelds.SetVisibilityFragment(image,0,.25,ModelWeldVisibility.Visible);
            remaining=ViewWelds.Build(partial,new[]{image},20,out _);
            Check(remaining.Any(s=>s.X0<100)&&remaining.All(s=>!s.Hidden),"overlapping edit restores only selected interval");
        }
        foreach(var axis in new[]{new Vector3(1,0,0),new Vector3(-1,0,0)})
        {
            var sideView=new RigidPlacement{AxisX=axis,AxisY=new Vector3(0,0,1)};
            var curves=ModelWelds.Project(path,sideView,false,plate.Id,ruleId).ToList();
            foreach(var style in new[]{ViewWeldStyle.Factory,ViewWeldStyle.Site})
            {
                var image=new ViewWeldOverlay{InstanceId=plate.Id,SourceKey=ModelWelds.Source(ruleId),Style=style,Side=ViewWeldSide.Both};
                var strokes=ViewWelds.Build(curves,new[]{image},20,out var unmatched);
                Check(unmatched==0&&strokes.Count>0&&strokes.All(s=>s.Y0<=-1+1e-7&&s.Y1<=-1+1e-7),"underside glyph stays below plate in either view direction");
                image.ModelAutoSide=false;
                var manual=ViewWelds.Build(curves,new[]{image},20,out _);
                Check(manual.Any(s=>s.Y0>-1||s.Y1>-1),"manual both-side override remains available");
            }
        }
        var stripes=ModelWelds.DisplayStripes(physical,6).ToList();
        Check(stripes.Count==3&&stripes.All(s=>s.Item1.Z<physical.A.Z&&s.Item2.Z<physical.B.Z),"spatial stripes lie outside the plate, not on buried root");
        // A round bar lying along the underside of a plate has a single
        // tangent contact span, with two coincident roots on opposite flanks.
        var tangent=mark.AddPart(new PartDefinition{Name="Касательный анкер",Kind=PartKind.Rebar,
            Rebar=new RebarShape{Diameter=20,Points=new List<Vector3>{new Vector3(-80,0,-10),new Vector3(80,0,-10)}}},
            new RigidPlacement());
        var tangentPath=ModelWelds.Contact(mark,tangent.Id,plate.Id,false);
        Check(tangentPath.Count==2&&tangentPath.Select(s=>s.FaceKey).Distinct().Count()==1&&
            tangentPath[0].AlongPlate.Dot(tangentPath[1].AlongPlate)<-.9,"one tangent contact contains both physical flanks");
        foreach(var segment in tangentPath)
        {
            var display=ModelWelds.DisplayStripes(segment,6).ToList();
            var panels=ModelWelds.DisplayPanels(segment,6).ToList();
            Check(display.Count==3&&panels.Count==2&&panels.All(p=>p.Length==4&&
                (p[1].X-p[0].X)*(p[1].X-p[0].X)>1),"each longitudinal weld flank has two nonzero shaded panels");
            var first=display[0].Item1;var middle=display[1].Item1;var outerRail=display[2].Item1;
            Check(Math.Abs(outerRail.Y-first.Y)>4&&middle.Z<Math.Min(first.Z,outerRail.Z)-1,
                "tangent groove has readable width and raised crown");
            Check(display.All(r=>new[]{r.Item1,r.Item2}.All(p=>p.Y*p.Y+(p.Z+10)*(p.Z+10)>100)),
                "raised ribbon rails stay outside tangent cylindrical body");
        }
        var tangentId=Guid.NewGuid();
        foreach(var view in new[]{bottomView,new RigidPlacement{AxisX=new Vector3(-1,0,0),AxisY=new Vector3(0,1,0)}})
        {
            var projected=ModelWelds.Project(tangentPath,view,false,tangent.Id,tangentId,
                ModelWelds.CreateVisibility(mark,view,false),10).ToList();
            Check(projected.Count==2&&projected.Any(c=>c.Y0>9.999)&&projected.Any(c=>c.Y0< -9.999)&&
                projected.All(c=>!c.Hidden),"bottom view separates visible tangent flanks at both bar outlines");
            foreach(var style in new[]{ViewWeldStyle.Factory,ViewWeldStyle.Site})
            {
                var image=new ViewWeldOverlay{InstanceId=tangent.Id,SourceKey=ModelWelds.Source(tangentId),Style=style};
                var strokes=ViewWelds.Build(projected,new[]{image},20,out var unmatched);
                Check(unmatched==0&&strokes.Any(s=>s.Y0>10.01||s.Y1>10.01)&&strokes.Any(s=>s.Y0< -10.01||s.Y1< -10.01)&&
                    strokes.All(s=>Math.Min(s.Y0,s.Y1)>=10-1e-6||Math.Max(s.Y0,s.Y1)<=-10+1e-6),
                    "both rows of weld signs remain outside the round bar outline");
            }
        }
        // Diameter 22 uses a different facet count; exact tangency must not
        // depend on whether the angular mesh contains the contact generator.
        var tangentPart=mark.Parts.Single(p=>p.Id==tangent.PartId);
        tangentPart.Rebar.Diameter=22;
        foreach(var point in tangentPart.Rebar.Points)point.Z=-11;
        var resized=ModelWelds.Contact(mark,tangent.Id,plate.Id,false,tangentPath[0].FaceKey);
        Check(resized.Count==2&&resized[0].AlongPlate.Dot(resized[1].AlongPlate)<-.9,
            "tangent contact and semantic span survive changed bar diameter");
        var resizedProjection=ModelWelds.Project(resized,bottomView,false,tangent.Id,tangentId,
            ModelWelds.CreateVisibility(mark,bottomView,false),11).ToList();
        Check(resizedProjection.Any(c=>c.Y0>10.999)&&resizedProjection.Any(c=>c.Y0< -10.999),
            "new diameter moves both projected weld rows");

        // A slightly embedded round bar has two distinct longitudinal roots
        // inside its silhouette. Both signs must nevertheless lie outside it.
        foreach(var point in tangentPart.Rebar.Points)point.Z=-9;
        var embedded=ModelWelds.Contact(mark,tangent.Id,plate.Id,false,tangentPath[0].FaceKey);
        Check(embedded.Count==2&&embedded.All(s=>s.BarOutlineA!=null)&&
            embedded.Any(s=>s.A.Y>1)&&embedded.Any(s=>s.A.Y< -1),
            "partially embedded round bar has distinct longitudinal roots");
        var embeddedProjection=ModelWelds.Project(embedded,bottomView,false,tangent.Id,tangentId,
            ModelWelds.CreateVisibility(mark,bottomView,false),11).ToList();
        Check(embeddedProjection.Count==2&&embeddedProjection.Any(c=>c.Y0>10.999)&&embeddedProjection.Any(c=>c.Y0< -10.999),
            "distinct roots use both actual bar outlines");
        var embeddedImage=new ViewWeldOverlay{InstanceId=tangent.Id,SourceKey=ModelWelds.Source(tangentId)};
        var embeddedStrokes=ViewWelds.Build(embeddedProjection,new[]{embeddedImage},20,out _);
        Check(embeddedStrokes.Any(s=>s.Y0>11.01||s.Y1>11.01)&&embeddedStrokes.Any(s=>s.Y0< -11.01||s.Y1< -11.01)&&
            embeddedStrokes.All(s=>Math.Min(s.Y0,s.Y1)>=11-1e-6||Math.Max(s.Y0,s.Y1)<=-11+1e-6),
            "partially embedded anchor shows two external rows");
        var nearBottom=new RigidPlacement{AxisX=new Vector3(1,0,0),AxisY=new Vector3(0,-Math.Cos(.03),Math.Sin(.03))};
        var tilted=ModelWelds.Project(embedded,nearBottom,false,tangent.Id,tangentId,null,11).ToList();
        Check(tilted.Count==2&&tilted.Any(c=>c.Y0>10.9)&&tilted.Any(c=>c.Y0< -10.9),
            "slightly tilted underside view also separates the two flanks");

        var tangentSide=new RigidPlacement{AxisX=new Vector3(1,0,0),AxisY=new Vector3(0,0,1)};
        var edgeCurves=ModelWelds.Project(tangentPath,tangentSide,false,tangent.Id,tangentId,null,10).ToList();
        var edgeImage=new ViewWeldOverlay{InstanceId=tangent.Id,SourceKey=ModelWelds.Source(tangentId)};
        var edgeStrokes=ViewWelds.Build(edgeCurves,new[]{edgeImage},20,out _);
        var oneSide=ViewWelds.Build(edgeCurves.Take(1),new[]{edgeImage},20,out _);
        Check(edgeStrokes.Count>0&&edgeStrokes.Count==oneSide.Count&&edgeStrokes.All(s=>s.Y0<=1e-7&&s.Y1<=1e-7),
            "side view merges coincident tangent flanks, with signs below the plate");

        var bar=mark.AddPart(new PartDefinition{Name="Анкер",Kind=PartKind.Rebar,
            Rebar=new RebarShape{Diameter=20,Points=new List<Vector3>{new Vector3(0,0,-80),new Vector3(0,0,80)}}},new RigidPlacement());
        var array=new PlacementRule{Kind=PlacementRuleKind.RectangularArray,TargetInstanceId=bar.Id,
            ExprX="100",ExprY="100",ExprCount="10",ExprCountY="10"};
        mark.PlacementRules.Add(array);ParametricEngine.Solve(mark);
        var ring=ModelWelds.Contact(mark,bar.Id,plate.Id,true);
        Check(ring.Count>=16&&ring.All(s=>Math.Abs(s.A.Z-12)<1e-6)&&ring.Select(s=>s.FaceKey).Distinct().Count()==1,
            "one closed anchor contact on chosen plate face");
        Check(ModelWelds.Project(ring,new RigidPlacement(),false,bar.Id,Guid.NewGuid()).Count()==ring.Count,
            "contact projects from a different elevation");
        var def=new WeldDefinition();mark.WeldDefinitions.Add(def);
        var rule=new WeldConnectionRule{SourcePrimaryId=bar.Id,SourceSecondaryId=plate.Id,FixedSecondaryId=plate.Id,
            DefinitionId=def.Id,PrimaryScope=new AnnotationScope{Kind=AnnotationScopeKind.Array,ArrayRuleId=array.Id},
            ModelPath=new ModelWeldPath{Top=true,FaceKey=ring[0].FaceKey}};
        mark.WeldConnectionRules.Add(rule);
        Func<List<WeldConnection>> active=()=>WeldConnections.Resolve(mark,rule).Where(c=>c.State==AnnotationReferenceState.Active).ToList();
        var last=active().Single(c=>c.SlotKey=="9:9").Id;
        rule.SuppressedSlots.Add("1:1");
        foreach(var size in new[]{new[]{3,4},new[]{1,1},new[]{6,5},new[]{10,10},new[]{11,10}})
        {
            mark.PlacementRules[0].ExprCount=size[0].ToString();mark.PlacementRules[0].ExprCountY=size[1].ToString();ParametricEngine.Solve(mark);
            Check(active().Count==size[0]*size[1]-(size[0]>1?1:0),"resized physical weld count");
        }
        Check(active().Single(c=>c.SlotKey=="9:9").Id==last,"returned cell keeps logical identity");
        rule.PrimaryScope.SliceKind=ArraySliceKind.Perimeter;
        Check(active().Count==38,"perimeter follows current 11 by 10 array");
        var saved=Json.Copy(mark);saved.Validate();
        saved.Instances.Single(i=>i.Id==plate.Id).Placement.Origin.Z=900;
        Check(WeldConnections.Resolve(saved,saved.WeldConnectionRules[0]).Any(c=>c.State==AnnotationReferenceState.Lost),
            "moving the support away reports lost contact");

        var rib=mark.AddPart(new PartDefinition{Name="Ребро",Kind=PartKind.RectangularPlate,
            Plate=new RectangularPlateShape{Length=80,Width=40,Thickness=8}},new RigidPlacement{
            Origin=new Vector3(0,0,12),AxisX=new Vector3(1,0,0),AxisY=new Vector3(0,0,1)});
        var sides=ModelWelds.Contact(mark,rib.Id,plate.Id,true)
            .Where(s=>Math.Abs(s.B.X-s.A.X)>79).ToList();
        var cut=new RigidPlacement{Origin=new Vector3(40,0,0),AxisX=new Vector3(0,1,0),AxisY=new Vector3(0,0,1)};
        var patches=WeldSections.ModelSection(sides,cut,new ViewWeldOverlay{LegMm=6}).ToList();
        Check(patches.Count==2&&patches.All(p=>p.Points.Count==3),"section crosses both rib toes as independent triangles");
        Check(sides.Count==2&&sides[0].FaceKey!=sides[1].FaceKey,"opposite sides of a rib are independently selectable");
        var endPatches=WeldSections.ModelEndView(sides,cut,new ViewWeldOverlay{LegMm=6}).ToList();
        Check(endPatches.Count==2&&endPatches.All(p=>p.Points.Count==3),"end-on ordinary view shows both triangular profiles");
        Check(!WeldSections.ModelEndView(sides,cut,new ViewWeldOverlay{LegMm=6},
            (a,b)=>new List<Tuple<double,double,bool>>{Tuple.Create(0.0,1.0,true)}).Any(),"occluded end-on weld profile is not drawn solid");
        var longView=new RigidPlacement{AxisX=new Vector3(1,0,0),AxisY=new Vector3(0,0,1)};
        Check(!WeldSections.ModelEndView(sides,longView,new ViewWeldOverlay{LegMm=6}).Any(),"longitudinal view does not add end triangles");
    }
}
