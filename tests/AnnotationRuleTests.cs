using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KotNode.Core;

static class AnnotationRuleTests
{
    static void Check(bool value,string message){if(!value)throw new Exception(message);Console.WriteLine("PASS annotation rules: "+message);}
    static void Reject(Action action,string message){bool rejected=false;try{action();}catch(InvalidDataException){rejected=true;}Check(rejected,message);}
    static ViewAnchor Anchor(Guid id,double t=.5)=>new ViewAnchor{InstanceId=id,SourceKey="edge",Param=t};
    static List<ParametricProjection.Curve2> Curves(AssemblyMark mark)
        =>mark.Instances.Where(i=>ArrayExclusions.IsActive(mark,i.Id)).Select((i,n)=>new ParametricProjection.Curve2{
            InstanceId=i.Id,SourceKey="edge",SourceFrom=0,SourceTo=1,X0=n*100,Y0=0,X1=n*100+40,Y1=0}).ToList();
    static void Size(AssemblyMark mark,int x,int y)
    {mark.PlacementRules[0].ExprCount=x.ToString();mark.PlacementRules[0].ExprCountY=y.ToString();ParametricEngine.Solve(mark);}
    public static void Run()
    {
        var mark=new AssemblyMark{Schema=30};
        var support=mark.AddPart(new PartDefinition{Name="Опора",Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=1500,Width=1500,Thickness=20}},new RigidPlacement());
        var rib=mark.AddPart(new PartDefinition{Name="Ребро",Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=40,Width=80,Thickness=8}},new RigidPlacement());
        mark.PlacementRules.Add(new PlacementRule{Kind=PlacementRuleKind.RectangularArray,TargetInstanceId=rib.Id,ExprX="100",ExprY="100",ExprCount="10",ExprCountY="10"});ParametricEngine.Solve(mark);
        var array=mark.PlacementRules[0];var source=ArrayAnchors.Cells(array).Last();var view=Guid.NewGuid();
        var rule=new AnnotationRule{OwnerViewId=view,SourceInstanceId=source,Scope=new AnnotationScope{Kind=AnnotationScopeKind.Array,ArrayRuleId=array.Id},
            Template=new AnnotationTemplate{Dimension=new ViewDimension{AnchorA=Anchor(source),AnchorB=Anchor(support.Id),OffsetY=70}}};
        var rules=new List<AnnotationRule>{rule};
        var expanded=AnnotationRules.Expand(mark,view,rules);
        Check(expanded.Dimensions.Count==100&&expanded.Dimensions.Select(d=>d.Id).Distinct().Count()==100,"explicit array rule produces 100 unique dimensions");
        Check(expanded.Dimensions.All(d=>d.AnchorB.InstanceId==support.Id)&&expanded.Dimensions.Select(d=>d.AnchorA.InstanceId).Distinct().Count()==100,"only source-part anchors repeat; support stays fixed");
        string before=Json.Write(rules);AnnotationRules.Expand(mark,view,rules,false);
        Check(Json.Write(rules)==before,"preview preserves saved content and grip baseline");
        var originalId=rule.Members["9:9"].Id;
        rule.Members["9:9"].Content.Dimension.OffsetY=123;
        rule.Members["9:9"].Content.Dimension.TextOverride="особый";
        rule.Members["9:9"].Content.Dimension.TextOffsetX=21;rule.Members["9:9"].Content.Dimension.TextOffsetY=22;
        rule.Members["1:1"].Content.Dimension.OffsetX=35;
        AnnotationRules.CaptureEdits(rules);
        Check(rule.Members["9:9"].Edits.Fields.Contains("TextOffsetX")&&!rule.Members["9:9"].Edits.Fields.Contains("AnchorA"),"grip/text overrides store only changed fields");
        rule.Members["2:1"].Suppressed=true;
        rule.Template.Dimension.OffsetY=90;rule.Template.Dimension.TextOverride="общий";
        expanded=AnnotationRules.Expand(mark,view,rules);
        var special=expanded.Dimensions.Single(d=>d.Id==originalId);
        Check(special.OffsetY==123&&special.TextOverride=="особый"&&special.TextOffsetX==21&&special.TextOffsetY==22,"individual settings take precedence over changed template");
        Check(expanded.Dimensions.Single(d=>d.Id==rule.Members["1:1"].Id).OffsetY==90&&expanded.Dimensions.Single(d=>d.Id==rule.Members["1:1"].Id).OffsetX==35,"unmodified fields still inherit template after an individual edit");
        Check(expanded.Dimensions.Count==99,"deleting one result suppresses one logical cell");
        foreach(var size in new[]{new[]{2,3},new[]{1,1},new[]{12,4},new[]{10,10}})
        {
            Size(mark,size[0],size[1]);rules=Json.Copy(rules);rule=rules[0];
            expanded=AnnotationRules.Expand(mark,view,rules);
            bool excluded=size[0]>2&&size[1]>1;
            Check(expanded.Dimensions.Count==size[0]*size[1]-(excluded?1:0),"growth/shrink follows explicit scope at "+size[0]+"x"+size[1]);
            before=Json.Write(rules);var repeated=AnnotationRules.Expand(mark,view,rules);
            Check(repeated.Dimensions.Select(d=>d.Id).SequenceEqual(expanded.Dimensions.Select(d=>d.Id))&&before==Json.Write(rules),"repeated rebuild does not change IDs, edits or membership");
        }
        Check(rule.Members["9:9"].Id==originalId&&expanded.Dimensions.Single(d=>d.Id==originalId).OffsetY==123&&rule.Members["2:1"].Suppressed,"restore returns the original edited and suppressed cells");
        var selected=Json.Copy(rule);selected.Id=Guid.NewGuid();selected.Members.Clear();selected.Scope.Kind=AnnotationScopeKind.SelectedCells;
        selected.Scope.Cells=new List<ArrayCell>{new ArrayCell{Column=9,Row=9},new ArrayCell{Column=11,Row=2}};
        Check(AnnotationRules.Expand(mark,view,new[]{selected}).Dimensions.Count==1,"selected out-of-range cell waits without creating a replacement");
        Size(mark,12,4);
        var chosen=AnnotationRules.Expand(mark,view,new[]{selected});
        Check(chosen.Dimensions.Count==1&&chosen.Dimensions[0].AnchorA.InstanceId==ArrayAnchors.Cells(mark.PlacementRules[0])[2*12+11],"selected cells follow coordinates when grid width changes");
        var role=Json.Copy(selected);role.Id=Guid.NewGuid();role.Members.Clear();role.Scope.Kind=AnnotationScopeKind.Role;role.Scope.ColumnRole=ArrayAnchorRole.Last;role.Scope.RowRole=ArrayAnchorRole.Last;
        var roleResult=AnnotationRules.Expand(mark,view,new[]{role});var roleId=roleResult.Dimensions.Single().Id;
        Check(roleResult.Dimensions[0].AnchorA.InstanceId==ArrayAnchors.Cells(mark.PlacementRules[0]).Last(),"last role repeats the source template at the current last cell");
        ArrayExclusions.Set(mark,ArrayAnchors.Cells(mark.PlacementRules[0]).Last(),true);
        Check(AnnotationRules.Expand(mark,view,new[]{role}).Dimensions.Count==0,"last role sleeps instead of moving to a different active cell");
        ArrayExclusions.Set(mark,ArrayAnchors.Cells(mark.PlacementRules[0]).Last(),false);Size(mark,2,3);
        Check(AnnotationRules.Expand(mark,view,new[]{role}).Dimensions.Single().Id==roleId,"role has stable identity after switching physical targets");
        role.Scope.ColumnRole=ArrayAnchorRole.Cell;role.Scope.Column=10;
        Check(AnnotationRules.Expand(mark,view,new[]{role}).Dimensions.Count==0,"fixed role outside current bounds is dormant");
        var single=Json.Copy(rule);single.Id=Guid.NewGuid();single.Members.Clear();single.Scope=new AnnotationScope{Kind=AnnotationScopeKind.Instance,InstanceId=source};
        Check(AnnotationRules.Expand(mark,view,new[]{single}).Dimensions.Count==0,"single-instance scope does not expand or replace dormant target");
        Size(mark,10,10);Check(AnnotationRules.Expand(mark,view,new[]{single}).Dimensions.Count==1,"single-instance scope restores exactly one target");

        var leaderRule=new AnnotationRule{OwnerViewId=view,SourceInstanceId=source,Scope=new AnnotationScope{Kind=AnnotationScopeKind.Array,ArrayRuleId=array.Id},
            Template=new AnnotationTemplate{Leader=new ViewLeader{Kind=ViewLeaderKind.Note,CustomText="Ребро",Target=Anchor(source),LandingOffsetX=25}}};
        var leaderRules=new List<AnnotationRule>{leaderRule};AnnotationRules.Expand(mark,view,leaderRules);
        var child=leaderRule.Members["9:9"];child.Content.Leader.LandingOffsetX=91;child.Content.Leader.HasArrowOverride=true;child.Content.Leader.ArrowBlockHandle="AB";AnnotationRules.CaptureEdits(leaderRules);
        Size(mark,2,3);leaderRules=Json.Copy(leaderRules);Size(mark,10,10);leaderRule=leaderRules[0];
        var leaders=AnnotationRules.Expand(mark,view,leaderRules);
        Check(leaders.Leaders.Single(l=>l.Id==leaderRule.Members["9:9"].Id).LandingOffsetX==91&&leaders.Leaders.Single(l=>l.Id==leaderRule.Members["9:9"].Id).ArrowBlockHandle=="AB","leader landing and arrow overrides survive shrink and serialization");
        leaderRule.Template.Leader.CustomText="Новый текст";
        Check(AnnotationRules.Expand(mark,view,leaderRules).Leaders.Single(l=>l.Id==leaderRule.Members["9:9"].Id).CustomText=="Новый текст","leader text still inherits common settings after landing override");

        foreach(var t in new[]{new AnnotationTemplate{Axis=new ViewAxisMark{Center=Anchor(source)}},new AnnotationTemplate{Break=new ViewBreak{A=Anchor(source,0),B=Anchor(source,1)}},
            new AnnotationTemplate{Callout=new ViewSectionCallout{Start=Anchor(source,0),End=Anchor(source,1)}},
            new AnnotationTemplate{Line=new ViewLineOverride{InstanceId=source,SourceKey="edge",Mode=ViewLineMode.Hidden}}})
        {
            var r=new AnnotationRule{OwnerViewId=view,SourceInstanceId=source,Scope=Json.Copy(rule.Scope),Template=t};
            var e=AnnotationRules.Expand(mark,view,new[]{r});var raw=Curves(mark);
            if(t.Axis!=null)Check(ViewAnnotations.BuildAxes(e.Axes,raw,20,out var missing,mark).Count==200&&missing==0,"axis uses the same scope engine");
            if(t.Break!=null)Check(e.Breaks.Count==100&&e.Breaks.All(b=>ViewBreaks.Build(b,raw,mark).Count>0),"breaks repeat both source anchors together");
            if(t.Callout!=null)Check(ViewAnnotations.BuildSectionCallouts(e.Callouts,raw,null,20,out var missing,mark).Labels.Count==200&&missing==0,"section callouts use the same scope engine");
            if(t.Line!=null)
            {
                var direct=new ViewLineOverride{InstanceId=rib.Id,SourceKey="edge",Mode=ViewLineMode.Visible};
                var curves=ViewLineOverrides.Apply(raw,e.Lines.Concat(new[]{direct}),true,out var missing,mark);
                Check(missing==0&&curves.Single(c=>c.InstanceId==rib.Id).Hidden==false&&curves.Where(c=>c.InstanceId!=rib.Id&&c.InstanceId!=support.Id).All(c=>c.Hidden),"individual line edit takes precedence over inherited line rule");
            }
        }
        var familyView=new FamilyViewTemplate{Id=view,AnnotationRules=new List<AnnotationRule>{rule,leaderRule}};
        var family=new NodeFamilyTemplate{Schema=4,Name="Правила",Mark=mark,Views=new List<FamilyViewTemplate>{familyView}};family.Validate();
        var first=NodeFamilyLibrary.Instantiate(family,"У-1","Узел");var second=NodeFamilyLibrary.Instantiate(family,"У-2","Узел");
        var firstView=first.Views.Single();var secondView=second.Views.Single();
        var firstExpansion=AnnotationRules.Expand(first.Mark,firstView.Id,firstView.AnnotationRules);
        var secondExpansion=AnnotationRules.Expand(second.Mark,secondView.Id,secondView.AnnotationRules);
        Check(!firstExpansion.Dimensions.Select(d=>d.Id).Intersect(secondExpansion.Dimensions.Select(d=>d.Id)).Any(),"two instances of one family have independent generated annotation IDs");
        Check(firstExpansion.Dimensions.Count==99&&firstExpansion.Dimensions.Single(d=>d.Id==firstView.AnnotationRules[0].Members["9:9"].Id).OffsetY==123,"family insertion preserves dormant edits and suppressed results");
        Check(firstExpansion.Leaders.All(l=>!l.HasArrowOverride&&l.ArrowBlockHandle==null),"family insertion clears native arrow handles from individual overrides");
        var portable=Json.Copy(family);portable.Schema=7;
        portable.ArrowSymbols=new FamilyArrowSymbols{Drawing="cGF5bG9hZA==",Handles=new Dictionary<string,string>{{"AB","BA"}}};
        var portableView=portable.Views.Single();
        portableView.Leaders.Add(new ViewLeader{Target=Anchor(rib.Id),HasArrowOverride=true});
        var portableCopy=NodeFamilyLibrary.Instantiate(Json.Copy(portable),"У-3",null);
        var insertedView=portableCopy.Views.Single();
        var portableExpansion=AnnotationRules.Expand(portableCopy.Mark,insertedView.Id,insertedView.AnnotationRules);
        Check(portableExpansion.Leaders.Single(l=>l.Id==insertedView.AnnotationRules[1].Members["9:9"].Id).ArrowBlockHandle=="AB"&&
            insertedView.Leaders.Single().HasArrowOverride&&insertedView.Leaders.Single().ArrowBlockHandle==null,
            "portable family preserves arrow overrides for array members and explicit default arrows");
        firstView.AnnotationRules[0].Template.Dimension.OffsetY=250;
        AnnotationRules.Expand(first.Mark,firstView.Id,firstView.AnnotationRules);
        Check(secondView.AnnotationRules[0].Template.Dimension.OffsetY==90&&familyView.AnnotationRules[0].Template.Dimension.OffsetY==90,"editing one family instance leaves another and source template unchanged");
        var old=Json.Copy(family);old.Schema=3;Reject(old.Validate,"old family schema cannot silently carry new rules");
        var file=Path.Combine(Path.GetTempPath(),"knot-rule-family-"+Guid.NewGuid()+".knfamily.json");
        try
        {
            NodeFamilyLibrary.Save(file,family);var saved=NodeFamilyLibrary.Load(file);
            Check(saved.Views.Single().AnnotationRules[0].Members["9:9"].Id==originalId&&saved.Views.Single().AnnotationRules[0].Members["2:1"].Suppressed,
                "family file save/load preserves rule IDs and deletion exceptions");
        }
        finally{if(File.Exists(file))File.Delete(file);}
        var linked=Json.Copy(family);var target=new FamilyViewTemplate{Name="Разрез"};linked.Views.Add(target);
        var linkedRule=new AnnotationRule{OwnerViewId=view,SourceInstanceId=source,Scope=Json.Copy(rule.Scope),
            Template=new AnnotationTemplate{Callout=new ViewSectionCallout{Start=Anchor(source,0),End=Anchor(source,1),TargetViewId=target.Id}}};
        linked.Views[0].AnnotationRules.Add(linkedRule);AnnotationRules.Expand(mark,view,new[]{linkedRule});
        var inserted=NodeFamilyLibrary.Instantiate(linked,"У-3","Разрез");
        Check(inserted.Views[0].AnnotationRules.Last().Template.Callout.TargetViewId==inserted.Views[1].Id,"rule callout targets follow remapped family view IDs");
        old=Json.Copy(family);old.Mark.Schema=29;Reject(old.Validate,"old model schema cannot silently carry new rules");
        old=Json.Copy(family);old.Schema=8;Reject(old.Validate,"future family schema rejected");
        var bad=Json.Copy(rule);bad.Schema=2;before=Json.Write(bad);Reject(()=>AnnotationRules.Expand(mark,view,new[]{bad}),"future rule schema rejected");Check(before==Json.Write(bad),"rejected rule is not mutated");
        bad=Json.Copy(rule);bad.OwnerViewId=Guid.NewGuid();Reject(()=>AnnotationRules.Expand(mark,view,new[]{bad}),"rule with wrong view owner rejected");
        bad=Json.Copy(rule);bad.Members["9:9"].Edits.Fields.Add("Id");Reject(()=>AnnotationRules.Expand(mark,view,new[]{bad}),"identity cannot be overridden as a manual property");
        bad=Json.Copy(rule);bad.Template.Dimension=null;bad.Template.Axis=new ViewAxisMark{Center=Anchor(rib.Id)};Reject(()=>AnnotationRules.Expand(mark,view,new[]{bad}),"unrelated template source rejected");
        before=Json.Write(rules);Reject(()=>AnnotationRules.Expand(mark,view,new[]{rule,Json.Copy(rule)}),"duplicate rule ID rejected before mutation");Check(before==Json.Write(rules),"duplicate rejection leaves existing rules unchanged");
        var valid=Json.Copy(rule);valid.Template.Dimension.OffsetX=999;
        bad=Json.Copy(rule);bad.Id=Guid.NewGuid();bad.Members.Clear();AnnotationRules.Expand(mark,view,new[]{bad});
        var invalidMember=bad.Members["9:9"];invalidMember.Edits.Values=Json.Copy(invalidMember.Content);
        invalidMember.Edits.Values.Dimension.Kind=ViewDimensionKind.Angular;invalidMember.Edits.Values.Dimension.Vertex=Anchor(rib.Id);
        invalidMember.Edits.Fields.Add("Kind");
        var transaction=new[]{valid,bad};before=Json.Write(transaction);
        Reject(()=>AnnotationRules.Expand(mark,view,transaction),"invalid expanded combination rejects the entire rebuild");
        Check(before==Json.Write(transaction),"failed later expansion leaves earlier rule caches unchanged");
        var gone=Json.Copy(mark);gone.PlacementRules.Clear();
        Check(AnnotationRules.Expand(gone,view,new[]{rule}).LostRules==1,"deleted array is reported as a lost rule");
        var restore=Json.Copy(rule);restore.Members["9:9"].Edits=new AnnotationMemberEdits();restore.Members["2:1"].Suppressed=false;
        var reset=AnnotationRules.Expand(mark,view,new[]{restore});Check(reset.Dimensions.Count==100&&reset.Dimensions.Single(d=>d.Id==originalId).OffsetY==90,"reset restores inherited properties and deliberately deleted results");
    }
}
