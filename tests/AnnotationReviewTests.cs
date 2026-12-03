using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KotNode.Core;
static class AnnotationReviewTests
{
    static int checks;
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);checks++;Console.WriteLine("PASS annotation review: "+message);}
    static ViewAnchor Point(Guid id)=>new ViewAnchor{InstanceId=id,SourceKey="edge",Param=.5};
    public static void Run()
    {
        var mark=new AssemblyMark{Schema=31};
        var primary=mark.AddPart(new PartDefinition{Name="Ребро",Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=40,Width=80,Thickness=8}},new RigidPlacement());
        var secondary=mark.AddPart(new PartDefinition{Name="Опора",Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=400,Width=400,Thickness=20}},new RigidPlacement());
        var view=Guid.NewGuid();
        var external=new ViewWeldOverlay{InstanceId=secondary.Id,SourceKey="edge"};
        var rule=new AnnotationRule{OwnerViewId=view,SourceInstanceId=primary.Id,Scope=new AnnotationScope{InstanceId=primary.Id},Template=new AnnotationTemplate{Dimension=new ViewDimension{AnchorA=Point(primary.Id),AnchorB=new ViewAnchor{Kind=ViewAnchorKind.WeldMidpoint,WeldId=external.Id}}}};
        AnnotationRules.Expand(mark,view,new[]{rule});
        var rows=AnnotationRuleDiagnostics.Inspect(mark,rule,null,null,new[]{external});
        Check(rows.Single().State==AnnotationReferenceState.Active,"rule diagnostics resolve welds owned by other annotations");
        rows=AnnotationRuleDiagnostics.Inspect(mark,rule,new[]{secondary.Id},null,new[]{external});
        Check(rows.Single().State==AnnotationReferenceState.Dormant,"external weld dependencies inherit omitted view composition");
        Check(AnnotationRuleDiagnostics.Inspect(mark,rule).Single().State==AnnotationReferenceState.Lost,"deleted external weld remains a lost dependency");
        var combRule=new AnnotationRule{OwnerViewId=view,SourceInstanceId=primary.Id,Scope=new AnnotationScope{InstanceId=primary.Id},Template=new AnnotationTemplate{Leader=new ViewLeader{Kind=ViewLeaderKind.Note,CustomText="Ребро",Target=Point(primary.Id),ExtraTargets=new List<ViewAnchor>{Point(secondary.Id)}}}};
        Check(AnnotationRuleDiagnostics.Inspect(mark,combRule,new[]{secondary.Id}).Single().State==AnnotationReferenceState.Active,"partly omitted comb is active while one target remains visible");
        mark.Instances.Remove(secondary);
        Check(AnnotationRuleDiagnostics.Inspect(mark,combRule).Single().State==AnnotationReferenceState.Lost,"partial comb still reports a deleted target");
        mark.Instances.Add(secondary);
        // Source replacement rejection must leave the original template and history intact.
        var replacement=Json.Copy(rule);var oldKey=replacement.Members.Keys.Single();var newKey="instance:"+secondary.Id.ToString("N");
        replacement.Members.Add(newKey,new AnnotationRuleMember{Id=AnnotationRules.MemberId(view,replacement.Id,newKey)});
        var before=Json.Write(replacement);bool rejected=false;
        try{AnnotationRuleDiagnostics.ReplaceSource(mark,replacement,secondary.Id);}catch(InvalidDataException){rejected=true;}
        Check(rejected&&Json.Write(replacement)==before,"conflicting source replacement is atomic");
        var definition=new WeldDefinition();mark.WeldDefinitions.Add(definition);
        var root=new WeldConnectionRule{SourcePrimaryId=primary.Id,SourceSecondaryId=secondary.Id,FixedSecondaryId=secondary.Id,DefinitionId=definition.Id,PrimaryScope=new AnnotationScope{InstanceId=primary.Id}};mark.WeldConnectionRules.Add(root);
        string slot="instance:"+primary.Id.ToString("N");root.SuppressedSlots.Add(slot);
        Check(WeldConnections.Resolve(mark,root).Single().State==AnnotationReferenceState.Dormant,"user-suppressed existing pair is dormant");
        mark.Instances.Remove(secondary);
        Check(WeldConnections.Resolve(mark,root).Single().State==AnnotationReferenceState.Lost,"pair suppression cannot mask a deleted participant");
        mark.Instances.Add(secondary);
        var third=mark.AddPart(new PartDefinition{Name="Новая деталь",Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=60,Width=80,Thickness=8}},new RigidPlacement());
        var image=new AnnotationRule{Schema=2,OwnerViewId=view,SourceInstanceId=primary.Id,ConnectionRuleId=root.Id,Scope=Json.Copy(root.PrimaryScope),Template=new AnnotationTemplate{Weld=new ViewWeldOverlay{InstanceId=primary.Id,SourceKey="edge"}}};
        root.SuppressedSlots.Clear();AnnotationRules.Expand(mark,view,new[]{image});image.Members[slot].Content.Weld.OffsetMm=19;AnnotationRules.CaptureEdits(new[]{image});
        var reference=WeldConnections.Anchor(image.Members[slot].Content.Weld);
        // A per-member binding override is also a canonical connection reference.
        var dependent=new AnnotationRule{OwnerViewId=view,SourceInstanceId=third.Id,Scope=new AnnotationScope{InstanceId=third.Id},Template=new AnnotationTemplate{Dimension=new ViewDimension{AnchorA=Point(third.Id),AnchorB=Point(secondary.Id)}}};
        AnnotationRules.Expand(mark,view,new[]{dependent});var child=dependent.Members.Values.Single();child.Content.Dimension.AnchorB=Json.Copy(reference);AnnotationRules.CaptureEdits(new[]{dependent});
        AnnotationRuleDiagnostics.ReplaceParticipants(mark,root,third.Id,secondary.Id,new[]{image,dependent},new[]{reference});
        string newSlot="instance:"+third.Id.ToString("N");
        Check(reference.WeldConnectionSlot==newSlot&&image.Members.ContainsKey(newSlot)&&image.Members[newSlot].Edits.Values.Weld.OffsetMm==19,"single pair replacement transfers identity and graphic overrides to its new slot");
        Check(dependent.Members.Values.Single().Edits.Values.Dimension.AnchorB.WeldConnectionSlot==newSlot,"single pair replacement remaps canonical references inside individual edits");
        var savedRules=Json.Copy(new[]{image,dependent});
        var restored=AnnotationRules.Expand(Json.Copy(mark),view,savedRules);
        Check(restored.Dimensions.Single().AnchorB.WeldConnectionSlot==newSlot&&restored.Welds.Single().OffsetMm==19,
            "participant repairs and manual offsets survive serialization and regeneration together");
        // Unrelated line and weld rules must survive the general annotation reset.
        var line=new AnnotationRule{Template=new AnnotationTemplate{Line=new ViewLineOverride()}};
        var weld=new AnnotationRule{Template=new AnnotationTemplate{Weld=new ViewWeldOverlay()}};
        Check(!AnnotationRules.IsAnnotationCategory(line,"All")&&!AnnotationRules.IsAnnotationCategory(weld,"All")&&AnnotationRules.IsAnnotationCategory(rule,"All"),"annotation reset All respects the separate line and weld tools");
        Console.WriteLine(checks+" annotation review checks passed");
    }
}
