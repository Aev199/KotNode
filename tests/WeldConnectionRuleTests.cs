using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KotNode.Core;
static class WeldConnectionRuleTests
{
    static void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS weld connection rules: "+name);}
    static void Reject(Action action,string name){bool rejected=false;try{action();}catch(InvalidDataException){rejected=true;}Check(rejected,name);}
    static ViewAnchor Edge(Guid id,string key="edge",double t=.5)=>new ViewAnchor{InstanceId=id,SourceKey=key,Param=t};
    static void Size(AssemblyMark mark,int x,int y)
    {mark.PlacementRules[0].ExprCount=x.ToString();mark.PlacementRules[0].ExprCountY=y.ToString();ParametricEngine.Solve(mark);}
    static List<ParametricProjection.Curve2> Curves(AssemblyMark mark)
        =>mark.Instances.Where(i=>ArrayExclusions.IsActive(mark,i.Id)).Select((i,n)=>new ParametricProjection.Curve2{InstanceId=i.Id,SourceKey="edge",SourceFrom=0,SourceTo=1,X0=n*100,Y0=0,X1=n*100+40,Y1=0}).ToList();
    public static void Run()
    {
        var mark=new AssemblyMark{Schema=31};
        var support=mark.AddPart(new PartDefinition{Name="Опора",Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=1500,Width=1500,Thickness=20}},new RigidPlacement());
        var seed=mark.AddPart(new PartDefinition{Name="Анкер",Kind=PartKind.Pipe,Pipe=new PipeShape{OuterDiameter=20,Thickness=2,Length=200}},new RigidPlacement());
        mark.PlacementRules.Add(new PlacementRule{Kind=PlacementRuleKind.RectangularArray,TargetInstanceId=seed.Id,ExprX="100",ExprY="100",ExprCount="10",ExprCountY="10"});ParametricEngine.Solve(mark);
        var array=mark.PlacementRules[0];var prototype=ArrayAnchors.Cells(array).Last();
        var definition=new WeldDefinition{LegMm=6,Style=ViewWeldStyle.Factory};mark.WeldDefinitions.Add(definition);
        var rule=new WeldConnectionRule{SourcePrimaryId=prototype,SourceSecondaryId=support.Id,DefinitionId=definition.Id,
            PrimaryScope=new AnnotationScope{Kind=AnnotationScopeKind.Array,ArrayRuleId=array.Id},FixedSecondaryId=support.Id};mark.WeldConnectionRules.Add(rule);
        var view1=Guid.NewGuid();var view2=Guid.NewGuid();
        var first=new AnnotationRule{Schema=2,OwnerViewId=view1,SourceInstanceId=prototype,ConnectionRuleId=rule.Id,Scope=Json.Copy(rule.PrimaryScope),
            Template=new AnnotationTemplate{Weld=new ViewWeldOverlay{InstanceId=prototype,SourceKey="edge",DefinitionId=definition.Id}}};
        var second=Json.Copy(first);second.Id=Guid.NewGuid();second.OwnerViewId=view2;
        var one=AnnotationRules.Expand(mark,view1,new[]{first});var two=AnnotationRules.Expand(mark,view2,new[]{second});
        Check(one.Welds.Count==100&&WeldConnections.Resolve(mark,rule).Count(c=>c.State==AnnotationReferenceState.Active)==100,"one logical connection per primary cell without leaders");
        Check(one.Welds.Select(w=>w.ConnectionId).SequenceEqual(two.Welds.Select(w=>w.ConnectionId))&&!one.Welds.Select(w=>w.Id).Intersect(two.Welds.Select(w=>w.Id)).Any(),"two views share logical connections and have independent presentation IDs");
        Check(one.Welds.All(w=>w.DefinitionId==definition.Id)&&mark.WeldDefinitions.Count==1,"one shared weld definition supplies all views and cells");
        var last=one.Welds.Single(w=>w.ConnectionSlotKey=="9:9");var logical=last.ConnectionId;var image=last.Id;
        var label=new ViewLeader{Kind=ViewLeaderKind.Weld,Target=WeldConnections.Anchor(last),LandingOffsetX=91,LandingOffsetY=47};
        var raw=Curves(mark);
        Check(ViewAnnotations.ResolveLeaders(new[]{label},mark,raw,one.Welds,20,out var lost).Count==1&&lost==0,"leader binds to the connection independently of presentation ID");
        var automatic=new ViewLeader{Kind=ViewLeaderKind.Weld,TargetConnectionRuleId=rule.Id,Target=WeldConnections.Anchor(last),CombLanding=new Point2(-100,-100)};
        var automaticResult=ViewAnnotations.ResolveLeaders(new[]{automatic},mark,raw,one.Welds.Concat(two.Welds),20,out lost);
        Check(automaticResult.Single().Tips.Count==100&&lost==0,"one automatic comb follows all 100 logical connections");
        var point=WeldConnections.BindAnchor(mark,rule.Id,"9:9",Edge(prototype,t:.2));
        Check(ViewAnnotations.ResolveAnchor(point,raw,one.Welds,20,out _,null,mark)!=null,"connection leader can retain a chosen semantic edge point");
        first.Members["9:9"].Content.Weld.OffsetMm=3;first.Members["9:9"].Content.Weld.IsHidden=true;AnnotationRules.CaptureEdits(new[]{first});
        first.Members["1:1"].Suppressed=true;
        // A disabled view owns the same saved members. The physical connection
        // and independent presentation in another view must stay untouched.
        var toggle=Json.Copy(first);toggle.Template.Weld.SourceKey=ModelWelds.Source(rule.Id);
        toggle.Members["9:9"].Content.Weld.ObstacleClearanceMm=30;AnnotationRules.CaptureEdits(new[]{toggle});
        toggle.ModelPresentationDisabled=true;toggle=Json.Copy(toggle);
        var disabled=AnnotationRules.DisabledModelConnections(new[]{toggle});
        Check(disabled.SetEquals(new[]{rule.Id})&&AnnotationRules.Expand(mark,view1,new[]{toggle}).Welds.Count==0&&toggle.Members.Count==100,
            "disabled model presentation keeps saved members without expanding graphics");
        Check(ViewAnnotations.ResolveLeaders(new[]{label,automatic},mark,raw,two.Welds,20,out lost,disabledModelConnections:disabled).Count==0&&lost==0,
            "disabled view sleeps both individual and automatic weld leaders without diagnostics");
        var smaller=Json.Copy(mark);Size(smaller,2,3);
        Check(AnnotationRules.Expand(smaller,view1,new[]{toggle}).Welds.Count==0&&toggle.Members.Count==100,
            "resizing while hidden preserves dormant graphic edits");
        toggle.ModelPresentationDisabled=null;toggle=Json.Copy(toggle);
        var restored=AnnotationRules.Expand(mark,view1,new[]{toggle});
        Check(restored.Welds.Count==99&&restored.Welds.Single(w=>w.ConnectionSlotKey=="9:9").Id==image&&
            restored.Welds.Single(w=>w.ConnectionSlotKey=="9:9").ObstacleClearanceMm==30&&
            restored.Welds.Single(w=>w.ConnectionSlotKey=="9:9").OffsetMm==3,
            "reenabling restores identity, clearance, offset and cell deletion exceptions");
        Check(AnnotationRules.DisabledModelConnections(new[]{toggle}).Count==0&&AnnotationRules.Expand(mark,view2,new[]{second}).Welds.Count==100,
            "other view and physical rule remain independent of toggle");
        // Simulate grouping after the view templates were saved. Two physical
        // rules share the live definition but their cached definitions differ.
        var visibilityMark=Json.Copy(mark);Size(visibilityMark,3,1);
        var visibilityRoot=visibilityMark.WeldConnectionRules.Single();
        var otherRoot=Json.Copy(visibilityRoot);otherRoot.Id=Guid.NewGuid();visibilityMark.WeldConnectionRules.Add(otherRoot);
        var independentRoot=Json.Copy(visibilityRoot);independentRoot.Id=Guid.NewGuid();
        var independentDef=new WeldDefinition();visibilityMark.WeldDefinitions.Add(independentDef);independentRoot.DefinitionId=independentDef.Id;visibilityMark.WeldConnectionRules.Add(independentRoot);
        var va=new AnnotationRule{Schema=2,OwnerViewId=view1,SourceInstanceId=prototype,ConnectionRuleId=visibilityRoot.Id,Scope=Json.Copy(visibilityRoot.PrimaryScope),
            Template=new AnnotationTemplate{Weld=new ViewWeldOverlay{InstanceId=prototype,SourceKey=ModelWelds.Source(visibilityRoot.Id),DefinitionId=Guid.NewGuid()}}};
        var vb=Json.Copy(va);vb.Id=Guid.NewGuid();vb.ConnectionRuleId=otherRoot.Id;vb.Template.Weld.SourceKey=ModelWelds.Source(otherRoot.Id);
        var vc=Json.Copy(va);vc.Id=Guid.NewGuid();vc.ConnectionRuleId=independentRoot.Id;vc.Template.Weld.SourceKey=ModelWelds.Source(independentRoot.Id);
        var vd=Json.Copy(va);vd.Id=Guid.NewGuid();vd.OwnerViewId=view2;
        var visibleRules=new[]{va,vb,vc};
        AnnotationRules.Expand(visibilityMark,view1,visibleRules);
        va.Members["0:0"].Content.Weld.ModelVisibility=ModelWeldVisibility.Visible;
        va.Members["0:0"].Content.Weld.OffsetMm=17;AnnotationRules.CaptureEdits(visibleRules);
        var groupTargets=AnnotationRules.ModelVisibilityTargets(visibilityMark,visibleRules,visibilityRoot.Id,true);
        Check(groupTargets.Count==2&&AnnotationRules.ModelVisibilityTargets(visibilityMark,visibleRules,visibilityRoot.Id,false).Count==1,"visibility scope follows live group membership");
        AnnotationRules.SetModelVisibility(groupTargets,ModelWeldVisibility.VisibleOnly);
        AnnotationRules.SetModelVisibilityRange(groupTargets,0,.3,ModelWeldVisibility.Suppressed);
        Size(visibilityMark,4,1);visibleRules=Json.Copy(visibleRules);
        var grown=AnnotationRules.Expand(visibilityMark,view1,visibleRules);
        var groupImages=grown.Welds.Where(w=>w.ConnectionRuleId!=independentRoot.Id).ToList();
        Check(groupImages.Count==8&&groupImages.All(w=>ViewWelds.Visibility(w)==ModelWeldVisibility.VisibleOnly&&w.ModelVisibilityFragments.Single().Mode==ModelWeldVisibility.Suppressed),
            "group visibility and fragment suppression inherited by fourth rib on both sides");
        Check(groupImages.Single(w=>w.ConnectionRuleId==visibilityRoot.Id&&w.ConnectionSlotKey=="0:0").OffsetMm==17,
            "group visibility edit keeps unrelated individual offset");
        Check(grown.Welds.Where(w=>w.ConnectionRuleId==independentRoot.Id).All(w=>ViewWelds.Visibility(w)==ModelWeldVisibility.Auto)&&
            AnnotationRules.Expand(visibilityMark,view2,new[]{vd}).Welds.All(w=>ViewWelds.Visibility(w)==ModelWeldVisibility.Auto),
            "unrelated rule and another view remain unchanged");
        var labels=new List<ViewLeader>{label};labels.Clear();
        Check(WeldConnections.Resolve(mark,rule).Count(c=>c.State==AnnotationReferenceState.Active)==100,"deleting a leader does not delete its connection or weld");
        foreach(var size in new[]{new[]{2,3},new[]{1,1},new[]{12,4},new[]{10,10}})
        {
            Size(mark,size[0],size[1]);mark=Json.Copy(mark);first=Json.Copy(first);second=Json.Copy(second);rule=mark.WeldConnectionRules.Single();
            one=AnnotationRules.Expand(mark,view1,new[]{first});two=AnnotationRules.Expand(mark,view2,new[]{second});
            int active=size[0]*size[1];bool suppressed=size[0]>1&&size[1]>1;
            Check(one.Welds.Count==active-(suppressed?1:0)&&two.Welds.Count==active,"each view retains its own deleted-image exception at "+size[0]+"x"+size[1]);
            Check(one.LostRules==0&&two.LostRules==0,"dormant connection slots do not become lost rules");
            var leaders=ViewAnnotations.ResolveLeaders(new[]{label},mark,Curves(mark),one.Welds,20,out lost);
            Check(lost==0&&leaders.Count==(size[0]==10&&size[1]==10?1:0),"connection leader sleeps and restores with its pair");
            automaticResult=ViewAnnotations.ResolveLeaders(new[]{automatic},mark,Curves(mark),one.Welds.Concat(two.Welds),20,out lost);
            Check(automaticResult.Single().Tips.Count==active&&automaticResult.Single().Landing.X==-100&&automaticResult.Single().Landing.Y==-100&&lost==0,
                "automatic comb updates tooth count and retains shelf at "+size[0]+"x"+size[1]);
        }
        last=one.Welds.Single(w=>w.ConnectionSlotKey=="9:9");
        Check(last.Id==image&&last.ConnectionId==logical&&last.OffsetMm==3&&last.IsHidden,"regrowth restores logical ID, presentation ID and individual graphic properties");
        WeldCatalog.Set(mark,definition.Id,8,ViewWeldStyle.Site);
        Check(WeldCatalog.Effective(mark,last).LegMm==8&&WeldCatalog.Effective(mark,two.Welds.Single(w=>w.ConnectionSlotKey=="9:9")).LegMm==8,"leg updates propagate to all views via shared definition");
        rule.SuppressedSlots.Add("9:9");
        Check(AnnotationRules.Expand(mark,view1,new[]{first}).Welds.All(w=>w.ConnectionSlotKey!="9:9")&&AnnotationRules.Expand(mark,view2,new[]{second}).Welds.All(w=>w.ConnectionSlotKey!="9:9"),"logical suppression hides all presentations without deleting the rule");
        Check(new AnnotationLifecycle(mark,one.Welds).Anchor(label.Target)==AnnotationReferenceState.Dormant,"suppressed logical connection leaves an inactive leader reference");
        rule.SuppressedSlots.Clear();
        var partner=mark.AddPart(new PartDefinition{Name="Ответная деталь",Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=40,Width=40,Thickness=8}},new RigidPlacement());
        mark.PlacementRules.Add(new PlacementRule{Kind=PlacementRuleKind.RectangularArray,TargetInstanceId=partner.Id,ExprX="100",ExprY="100",ExprCount="10",ExprCountY="10"});ParametricEngine.Solve(mark);
        rule=mark.WeldConnectionRules.Single();rule.SourceSecondaryId=ArrayAnchors.Cells(mark.PlacementRules[1]).Last();rule.SecondaryArrayId=mark.PlacementRules[1].Id;rule.PartnerKind=WeldPartnerKind.CorrespondingArrayCell;
        var paired=WeldConnections.Resolve(mark,rule).Where(c=>c.State==AnnotationReferenceState.Active).ToList();
        Check(paired.Count==100&&paired.Select(c=>c.SecondaryId).Distinct().Count()==100,"two 10x10 arrays produce 100 pairs rather than 10000 combinations");
        mark.PlacementRules[1].ExprCount="2";mark.PlacementRules[1].ExprCountY="3";ParametricEngine.Solve(mark);rule=mark.WeldConnectionRules.Single();
        paired=WeldConnections.Resolve(mark,rule);
        var currentPrimary=new HashSet<Guid>(ArrayAnchors.Cells(mark.PlacementRules[0]));
        Check(paired.Count(c=>c.State==AnnotationReferenceState.Active)==6&&paired.Count(c=>currentPrimary.Contains(c.PrimaryId)&&c.State==AnnotationReferenceState.Dormant)==94,"missing paired slots sleep while corresponding coordinates stay active");
        var partnerCells=ArrayAnchors.Cells(mark.PlacementRules[1]);
        Check(paired.Single(c=>c.SlotKey=="1:2").SecondaryId==partnerCells[5],"paired grid correspondence follows coordinates after width change");
        ArrayExclusions.Set(mark,partnerCells[5],true);
        Check(WeldConnections.Resolve(mark,rule).Single(c=>c.SlotKey=="1:2").State==AnnotationReferenceState.Dormant,"excluding either partner hides that connection only");
        ArrayExclusions.Set(mark,partnerCells[5],false);
        rule.SecondaryColumnOffset=1;
        var shifted=WeldConnections.Resolve(mark,rule);
        Check(shifted.Count(c=>c.State==AnnotationReferenceState.Active)==3&&shifted.Single(c=>c.SlotKey=="0:2").SecondaryId==partnerCells[5],
            "offset links a primary cell to its next neighbour without pairing all cells");
        rule.SecondaryColumnOffset=-1;
        Check(WeldConnections.Resolve(mark,rule).Single(c=>c.SlotKey=="1:2").SecondaryId==partnerCells[4],
            "negative neighbour offset follows preceding cell");
        rule.SecondaryColumnOffset=null;
        ArrayExclusions.Set(mark,partnerCells[5],true);
        var missing=Json.Copy(mark);missing.PlacementRules.RemoveAt(1);
        Check(WeldConnections.Resolve(missing,missing.WeldConnectionRules.Single()).All(c=>c.State==AnnotationReferenceState.Lost),"deleted partner array remains a lost dependency even while some primary slots are dormant");
        rule.PartnerKind=WeldPartnerKind.FixedInstance;rule.SourceSecondaryId=support.Id;rule.FixedSecondaryId=support.Id;rule.PrimaryScope.Kind=AnnotationScopeKind.Role;rule.PrimaryScope.ColumnRole=ArrayAnchorRole.Last;rule.PrimaryScope.RowRole=ArrayAnchorRole.Last;
        var role=AnnotationRules.Expand(mark,view1,new[]{first}).Welds.Single();var roleLabel=WeldConnections.Anchor(role);var rolePoint=WeldConnections.BindAnchor(mark,rule.Id,"role",Edge(role.InstanceId));
        Size(mark,2,3);rule=mark.WeldConnectionRules.Single();
        var moved=AnnotationRules.Expand(mark,view1,new[]{first}).Welds.Single();
        Check(moved.ConnectionId==role.ConnectionId&&moved.InstanceId!=role.InstanceId,"role keeps logical identity while changing actual primary member");
        var current=WeldConnections.CurrentAnchor(mark,rolePoint);
        Check(current.InstanceId==moved.InstanceId&&ViewAnnotations.ResolveAnchor(rolePoint,Curves(mark),new[]{moved},20,out _,null,mark)!=null,"chosen edge-point leader follows a role through participant remapping");
        var family=new NodeFamilyTemplate{Schema=5,Name="Соединения",Mark=mark,Views=new List<FamilyViewTemplate>{new FamilyViewTemplate{Id=view1,AnnotationRules=new List<AnnotationRule>{first},Leaders=new List<ViewLeader>{new ViewLeader{Kind=ViewLeaderKind.Weld,Target=roleLabel}}},new FamilyViewTemplate{Id=view2,AnnotationRules=new List<AnnotationRule>{second}}}};
        family.Validate();var copy=NodeFamilyLibrary.Instantiate(family,"У-2","Копия");
        var copyWelds=AnnotationRules.Expand(copy.Mark,copy.Views[0].Id,copy.Views[0].AnnotationRules).Welds;
        Check(copyWelds.Single().ConnectionId!=moved.ConnectionId&&copyWelds.Single().Id!=moved.Id,"family copy has independent logical connection and presentation IDs");
        var copyLeader=copy.Views[0].Leaders.Single();
        Check(ViewAnnotations.ResolveLeaders(new[]{copyLeader},copy.Mark,Curves(copy.Mark),copyWelds,20,out lost).Count==1&&lost==0,"family copy rebinds logical leaders to the new node ID");
        var autoFamily=Json.Copy(family);autoFamily.Views[0].Leaders=new List<ViewLeader>{Json.Copy(automatic)};
        var autoCopy=NodeFamilyLibrary.Instantiate(autoFamily,"У-3","Гребёнка");
        var autoWelds=AnnotationRules.Expand(autoCopy.Mark,autoCopy.Views[0].Id,autoCopy.Views[0].AnnotationRules).Welds;
        var autoLeaders=ViewAnnotations.ResolveLeaders(autoCopy.Views[0].Leaders,autoCopy.Mark,Curves(autoCopy.Mark),autoWelds,20,out lost);
        Check(autoLeaders.Single().Tips.Count==1&&autoLeaders.Single().Landing.X==-100&&lost==0,"automatic comb retains its rule and shelf in a copied family");
        var old=Json.Copy(family);old.Schema=4;Reject(old.Validate,"old family schema cannot silently carry connections");
        var invalid=Json.Copy(mark);invalid.Schema=30;Reject(invalid.Validate,"old model schema rejects connection rules");
        invalid=Json.Copy(mark);invalid.WeldConnectionRules[0].Schema=2;Reject(invalid.Validate,"future connection schema rejected");
        invalid=Json.Copy(mark);invalid.WeldConnectionRules[0].SourceSecondaryId=invalid.WeldConnectionRules[0].SourcePrimaryId;Reject(invalid.Validate,"same source participant cannot define both sides");
        invalid=Json.Copy(mark);invalid.WeldConnectionRules[0].DefinitionId=Guid.NewGuid();Reject(invalid.Validate,"missing shared definition rejected");
        var before=Json.Write(mark);var only=Json.Copy(first);only.ConnectionRuleId=Guid.NewGuid();
        Check(AnnotationRules.Expand(mark,view1,new[]{only}).LostRules==1&&Json.Write(mark)==before,"missing connection rule is diagnosed without mutating node");
        var fragment=Json.Copy(first);fragment.Id=Guid.NewGuid();fragment.Members.Clear();
        fragment.Template.Weld=new ViewWeldOverlay{InstanceId=support.Id,SourceKey="edge",DefinitionId=definition.Id,StartBoundary=new WeldBoundary{Edge=Edge(prototype,"left")},EndBoundary=new WeldBoundary{Edge=Edge(prototype,"right")}};
        var fragmentWeld=AnnotationRules.Expand(mark,view1,new[]{fragment}).Welds.Single();
        Check(fragmentWeld.InstanceId==support.Id&&fragmentWeld.StartBoundary.Edge.InstanceId==moved.InstanceId&&fragmentWeld.EndBoundary.Edge.InstanceId==moved.InstanceId,"fragment on fixed support repeats both bounds on the current rib");
        var secondaryId=fragmentWeld.StartBoundary.Edge.InstanceId;ArrayExclusions.Set(mark,secondaryId,true);
        Check(AnnotationRules.Expand(mark,view1,new[]{fragment}).Welds.Count==0&&WeldConnections.State(mark,rule.Id,"role")==AnnotationReferenceState.Dormant,"fragment sleeps when the bounding rib is excluded");
        var sectionMark=Json.Copy(mark);var sectionRule=sectionMark.WeldConnectionRules.Single();sectionRule.PrimaryScope.Kind=AnnotationScopeKind.Array;
        foreach(var id in ArrayAnchors.Cells(sectionMark.PlacementRules[0]))ArrayExclusions.Set(sectionMark,id,false);
        var sectionPresentation=new AnnotationRule{Schema=2,OwnerViewId=view2,SourceInstanceId=prototype,ConnectionRuleId=sectionRule.Id,Scope=Json.Copy(sectionRule.PrimaryScope),
            Template=new AnnotationTemplate{Weld=new ViewWeldOverlay{SectionOnly=true,InstanceId=prototype,SourceKey="up",DefinitionId=definition.Id,
                SectionAnchor=Edge(prototype,"up"),SecondSectionAnchor=Edge(support.Id)}}};
        var sectionWelds=AnnotationRules.Expand(sectionMark,view2,new[]{sectionPresentation}).Welds.Select(w=>WeldCatalog.Effective(sectionMark,w)).ToList();
        var sectionRaw=ArrayAnchors.Cells(sectionMark.PlacementRules[0]).Select((id,i)=>new ParametricProjection.Curve2{InstanceId=id,SourceKey="up",SourceFrom=0,SourceTo=1,X0=i*100,Y0=0,X1=i*100,Y1=50}).ToList();
        sectionRaw.Add(new ParametricProjection.Curve2{InstanceId=support.Id,SourceKey="edge",SourceFrom=0,SourceTo=1,X0=0,Y0=0,X1=1000,Y1=0});
        var patches=WeldSections.BuildLocal(sectionRaw,sectionWelds,out lost,sectionMark);
        Check(sectionWelds.Count==6&&patches.Count==6&&lost==0&&sectionWelds.All(w=>w.LegMm==8),"section presentations build six real triangles with the shared leg");
        var sectionLabel=new ViewLeader{Kind=ViewLeaderKind.Weld,Target=WeldConnections.Anchor(sectionWelds[0])};
        Check(ViewAnnotations.ResolveLeaders(new[]{sectionLabel},sectionMark,sectionRaw,sectionWelds,20,out lost,patches).Count==1&&lost==0,"logical leader resolves through a section patch presentation");
        ArrayExclusions.Set(mark,secondaryId,false);
        var activeFragment=AnnotationRules.Expand(mark,view1,new[]{fragment});
        fragment.Members["role"].Content.Weld.StartBoundary.Edge=Edge(partnerCells[5]);
        AnnotationRules.CaptureEdits(new[]{fragment});
        activeFragment=AnnotationRules.Expand(mark,view1,new[]{fragment});
        Check(new AnnotationLifecycle(mark,activeFragment.Welds).Weld(activeFragment.Welds.Single())==AnnotationReferenceState.Dormant,
            "a dormant individual fragment boundary suspends its presentation independently of the logical pair");
        var fragmentLabel=new ViewLeader{Kind=ViewLeaderKind.Weld,Target=WeldConnections.Anchor(activeFragment.Welds.Single())};
        Check(ViewAnnotations.ResolveLeaders(new[]{fragmentLabel},mark,Curves(mark),activeFragment.Welds,20,out lost).Count==0&&lost==0,
            "a leader waits for its temporarily inactive fragment presentation without a false error");
        var grouped=AnnotationRules.Expand(mark,view1,new[]{first}).Welds.Concat(AnnotationRules.Expand(mark,view2,new[]{second}).Welds).ToList();
        var group=WeldGroups.Join(mark,grouped,new[]{grouped[0].Id},"Соединения",9,ViewWeldStyle.Factory);
        Check(rule.DefinitionId==group&&AnnotationRules.Expand(mark,view1,new[]{first}).Welds.All(w=>WeldCatalog.Effective(mark,w).LegMm==9),
            "joining a weld group updates the logical rule so future presentations inherit its definition");
        foreach(var id in ArrayAnchors.Cells(mark.PlacementRules[0]))ArrayExclusions.Set(mark,id,true);
        var dormantComb=ViewAnnotations.ResolveLeaders(new[]{automatic},mark,Curves(mark),Array.Empty<ViewWeldOverlay>(),20,out lost);
        Check(dormantComb.Count==0&&lost==0,"automatic comb with all inactive connections sleeps without a lost-leader error");
    }
}
