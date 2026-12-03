using System;
using System.Collections.Generic;
using System.Linq;
namespace KotNode.Core
{
    public sealed class AnnotationMemberDiagnostic
    {
        public string Slot { get; internal set; }
        public Guid Id { get; internal set; }
        public AnnotationReferenceState State { get; internal set; }
        public string Reason { get; internal set; }
    }
    public static class AnnotationRuleDiagnostics
    {
        public static List<AnnotationMemberDiagnostic> Inspect(AssemblyMark mark,AnnotationRule rule,
            IEnumerable<Guid> omittedInstances=null,Func<AnnotationTemplate,bool> geometryValid=null,IEnumerable<ViewWeldOverlay> welds=null)
        {
            var copy=Json.Copy(rule);
            foreach(var member in (copy.Members??new Dictionary<string,AnnotationRuleMember>()).Values)member.Suppressed=false;
            var preview=AnnotationRules.Expand(mark,rule.OwnerViewId,new[]{copy},false);
            var contents=preview.Contents.ToDictionary(t=>Id(t));
            var omitted=new HashSet<Guid>(omittedInstances??Enumerable.Empty<Guid>());
            var contextWelds=preview.Welds.Concat(welds??Enumerable.Empty<ViewWeldOverlay>()).GroupBy(w=>w.Id).Select(g=>g.First()).ToList();
            var model=new AnnotationLifecycle(mark,contextWelds);
            var view=new AnnotationLifecycle(mark,contextWelds,omitted);
            var targets=AnnotationRules.Targets(mark,rule).ToDictionary(p=>p.Key,p=>p.Value);
            var slots=new HashSet<string>(targets.Keys);
            foreach(var key in (rule.Members??new Dictionary<string,AnnotationRuleMember>()).Keys)slots.Add(key);
            var array=mark.PlacementRules.FirstOrDefault(r=>r.Id==rule.Scope.ArrayRuleId&&PlacementArrays.IsArray(r.Kind));
            if(rule.Scope.Kind==AnnotationScopeKind.Role)slots.Add("role");
            if(rule.Scope.Kind==AnnotationScopeKind.SelectedCells)foreach(var cell in rule.Scope.Cells)slots.Add(cell.Column+":"+cell.Row);
            if(rule.Scope.Kind==AnnotationScopeKind.Array&&array!=null)foreach(var cell in array.DormantCells??new List<ArraySlotIdentity>())slots.Add(cell.Column+":"+cell.Row);
            var root=mark.WeldConnectionRules?.FirstOrDefault(r=>r.Id==rule.ConnectionRuleId);
            var pairs=root==null?new Dictionary<string,WeldConnection>():WeldConnections.Resolve(mark,root).ToDictionary(c=>c.SlotKey);
            if(rule.Template.Weld!=null){slots.Clear();foreach(var key in pairs.Keys)slots.Add(key);foreach(var key in (rule.Members??new Dictionary<string,AnnotationRuleMember>()).Keys)slots.Add(key);}
            if(slots.Count==0)slots.Add("role");
            var result=new List<AnnotationMemberDiagnostic>();
            foreach(var slot in slots.OrderBy(s=>s,StringComparer.Ordinal))
            {
                var id=AnnotationRules.MemberId(rule.OwnerViewId,rule.Id,slot);
                var row=new AnnotationMemberDiagnostic{Slot=slot,Id=id,State=AnnotationReferenceState.Active,Reason="Зависимости существуют"};
                bool missing=rule.Template.Weld!=null?root==null:rule.Scope.Kind!=AnnotationScopeKind.Instance&&array==null;
                var dependency=contents.TryGetValue(id,out var dependentContent)?State(model,dependentContent):targets.TryGetValue(slot,out var dependentId)?model.Instance(dependentId):pairs.TryGetValue(slot,out var dependentPair)?dependentPair.State:AnnotationReferenceState.Dormant;
                if(missing||dependency==AnnotationReferenceState.Lost){row.State=AnnotationReferenceState.Lost;row.Reason=missing?"Удалено исходное правило массива / соединения":"Удалена зависимая деталь / ссылка";}
                else if(rule.Members!=null&&rule.Members.TryGetValue(slot,out var saved)&&saved.Suppressed)
                {row.State=AnnotationReferenceState.Dormant;row.Reason="Изображение отключено пользователем";}
                else if(contents.TryGetValue(id,out var content))
                {
                    var state=State(model,content);var visible=State(view,content);
                    if(state!=AnnotationReferenceState.Active){row.State=state;row.Reason=state==AnnotationReferenceState.Lost?"Удалена зависимая деталь / ссылка":"Зависимая ячейка уменьшена или исключена";}
                    else if(visible==AnnotationReferenceState.Dormant){row.State=visible;row.Reason="Деталь исключена из состава вида";}
                    else if(visible==AnnotationReferenceState.Lost){row.State=visible;row.Reason="Удалена зависимая ссылка";}
                    else if(geometryValid!=null&&!geometryValid(content)){row.State=AnnotationReferenceState.Lost;row.Reason="Кромка / геометрическая привязка не найдена на виде";}
                    else if(geometryValid!=null)row.Reason="Геометрия привязок проверена";
                }
                else
                {
                    var state=targets.TryGetValue(slot,out var target)?model.Instance(target):pairs.TryGetValue(slot,out var pair)?pair.State:AnnotationReferenceState.Dormant;
                    row.State=state==AnnotationReferenceState.Active?AnnotationReferenceState.Dormant:state;
                    row.Reason=row.State==AnnotationReferenceState.Lost?"Удалена исходная деталь":"Место вне текущей области, уменьшено или исключено";
                }
                result.Add(row);
            }
            return result;
        }
        static Guid Id(AnnotationTemplate t)=>t.Dimension?.Id??t.Leader?.Id??t.Axis?.Id??t.Break?.Id??t.Callout?.Id??t.Line?.BatchId??t.Weld.Id;
        static AnnotationReferenceState State(AnnotationLifecycle lifecycle,AnnotationTemplate t)
        {
            if(t.Line!=null)return lifecycle.Instance(t.Line.InstanceId);
            if(t.Weld!=null)return lifecycle.Weld(t.Weld);
            if(t.Dimension!=null)return lifecycle.Dimension(t.Dimension);
            if(t.Leader!=null)
            {
                var states=t.Anchors().Select(lifecycle.Anchor).ToList();
                if(states.Contains(AnnotationReferenceState.Lost))return AnnotationReferenceState.Lost;
                return states.Contains(AnnotationReferenceState.Active)?AnnotationReferenceState.Active:AnnotationReferenceState.Dormant;
            }
            return AnnotationLifecycle.Combine(t.Anchors().Select(lifecycle.Anchor));
        }
        public static void Suppress(AnnotationRule rule,string slot,bool suppressed)
        {
            Guard.Require(WeldConnections.ValidKey(slot),"Неверное место оформления.");
            if(rule.Members==null)rule.Members=new Dictionary<string,AnnotationRuleMember>();
            if(!rule.Members.TryGetValue(slot,out var member))
            {Guard.Require(rule.Members.Count<40000,"Слишком много сохранённых мест.");member=new AnnotationRuleMember{Id=AnnotationRules.MemberId(rule.OwnerViewId,rule.Id,slot)};rule.Members.Add(slot,member);}
            member.Suppressed=suppressed;
        }
        public static void Reset(AnnotationRule rule,string slot,bool bindingsOnly)
        {
            if(rule.Members==null||!rule.Members.TryGetValue(slot,out var member))return;
            if(!bindingsOnly){member.Edits=new AnnotationMemberEdits();member.Suppressed=false;}
            else member.Edits?.Fields?.RemoveAll(IsBinding);
            // Do not recapture discarded properties from the old drawing during the next rebuild.
            member.Content=null;member.Baseline=null;
        }
        static bool IsBinding(string field)=>new[]{"AnchorA","AnchorB","Vertex","Target","ExtraTargets","Center","A","B","Start","End","InstanceId","SourceKey","SectionAnchor","SecondSectionAnchor","EndSectionAnchor","StartBoundary","EndBoundary"}.Contains(field);
        public static void ReplaceParticipants(AssemblyMark mark,WeldConnectionRule root,Guid primary,Guid secondary,
            IEnumerable<AnnotationRule> presentations,IEnumerable<ViewAnchor> references)
        {
            var lifecycle=new AnnotationLifecycle(mark);
            Guard.Require(primary!=secondary&&primary!=Guid.Empty&&secondary!=Guid.Empty&&lifecycle.Instance(primary)==AnnotationReferenceState.Active&&lifecycle.Instance(secondary)==AnnotationReferenceState.Active,"Выберите две действующие различные детали.");
            var first=ArrayAnchors.Owner(mark,primary);var second=ArrayAnchors.Owner(mark,secondary);
            Guard.Require(root.PrimaryScope.Kind==AnnotationScopeKind.Instance||first!=null,"Первый участник должен быть элементом массива.");
            Guard.Require(root.PartnerKind!=WeldPartnerKind.CorrespondingArrayCell||second!=null,"Второй участник должен быть элементом массива.");
            var allRules=presentations.ToList();
            var rules=allRules.Where(r=>r.ConnectionRuleId==root.Id).ToList();
            if(root.SuppressedSlots==null)root.SuppressedSlots=new List<string>();
            var oldFirst=root.SourcePrimaryId;var oldSecond=root.SourceSecondaryId;
            string oldKey="instance:"+root.PrimaryScope.InstanceId.ToString("N"),newKey="instance:"+primary.ToString("N");
            if(root.PrimaryScope.Kind==AnnotationScopeKind.Instance&&oldKey!=newKey)
                Guard.Require(rules.All(r=>r.Members==null||!r.Members.ContainsKey(oldKey)||!r.Members.ContainsKey(newKey)),"Новое место уже содержит индивидуальные правки.");
            Func<Guid,Guid> map=id=>id==oldFirst?primary:id==oldSecond?secondary:id;
            var anchors=new HashSet<ViewAnchor>();
            Action<ViewAnchor> add=null;add=a=>{if(a==null||!anchors.Add(a))return;add(a.Secondary);};
            foreach(var r in rules)foreach(var a in r.Template.Anchors())add(a);
            Action<ViewAnchor> addReference=null;addReference=a=>{if(a==null)return;if(a.WeldConnectionRuleId==root.Id)add(a);else addReference(a.Secondary);};
            foreach(var a in references??Enumerable.Empty<ViewAnchor>())addReference(a);
            foreach(var rule in allRules)
            {
                foreach(var a in rule.Template.Anchors())addReference(a);
                foreach(var member in (rule.Members??new Dictionary<string,AnnotationRuleMember>()).Values)
                    foreach(var template in new[]{member.Edits?.Values,member.Content,member.Baseline}.Where(t=>t!=null))
                        foreach(var a in template.Anchors())addReference(a);
            }
            foreach(var a in anchors)
            {
                a.InstanceId=map(a.InstanceId);
                if(a.WeldConnectionRuleId==root.Id&&root.PrimaryScope.Kind==AnnotationScopeKind.Instance&&a.WeldConnectionSlot==oldKey){a.WeldConnectionSlot=newKey;a.WeldId=WeldConnections.ConnectionId(mark,root.Id,newKey);}
            }
            root.SourcePrimaryId=primary;root.SourceSecondaryId=secondary;root.PrimaryScope.InstanceId=primary;root.PrimaryScope.ArrayRuleId=first?.Id??Guid.Empty;
            root.FixedSecondaryId=secondary;root.SecondaryArrayId=second?.Id??Guid.Empty;
            if(root.PrimaryScope.Kind==AnnotationScopeKind.Instance&&oldKey!=newKey&&root.SuppressedSlots.Contains(oldKey))
            {root.SuppressedSlots.Remove(oldKey);if(!root.SuppressedSlots.Contains(newKey))root.SuppressedSlots.Add(newKey);}
            foreach(var rule in rules)
            {
                rule.SourceInstanceId=primary;rule.Scope=Json.Copy(root.PrimaryScope);rule.Template.Weld.InstanceId=map(rule.Template.Weld.InstanceId);
                if(root.PrimaryScope.Kind==AnnotationScopeKind.Instance&&oldKey!=newKey&&rule.Members!=null&&rule.Members.TryGetValue(oldKey,out var member))
                {rule.Members.Remove(oldKey);member.Id=AnnotationRules.MemberId(rule.OwnerViewId,rule.Id,newKey);rule.Members.Add(newKey,member);}
                foreach(var savedMember in (rule.Members??new Dictionary<string,AnnotationRuleMember>()).Values){savedMember.Content=null;savedMember.Baseline=null;}
            }
        }
        public static void ReplaceSource(AssemblyMark mark,AnnotationRule rule,Guid instanceId)
        {
            Guard.Require(rule.Template.Weld==null,"Участники сварного соединения изменяются в правиле соединения.");
            Guard.Require(new AnnotationLifecycle(mark).Instance(instanceId)==AnnotationReferenceState.Active&&instanceId!=Guid.Empty,"Выберите действующую деталь.");
            var array=ArrayAnchors.Owner(mark,instanceId);var previous=rule.SourceInstanceId;var previousArray=rule.Scope.ArrayRuleId;
            Guard.Require(rule.Scope.Kind==AnnotationScopeKind.Instance||array!=null,"Для этой области выберите деталь массива.");
            string oldKey="instance:"+rule.Scope.InstanceId.ToString("N"),newKey="instance:"+instanceId.ToString("N");
            if(rule.Scope.Kind==AnnotationScopeKind.Instance&&oldKey!=newKey&&rule.Members!=null&&rule.Members.ContainsKey(oldKey))
                Guard.Require(!rule.Members.ContainsKey(newKey),"Новое место уже содержит индивидуальные правки.");
            Action<ViewAnchor> remap=null;remap=a=>{if(a==null)return;if(a.InstanceId==previous){a.InstanceId=instanceId;if(a.ArrayRuleId!=Guid.Empty&&a.ArrayRuleId==previousArray)a.ArrayRuleId=array?.Id??Guid.Empty;}remap(a.Secondary);};
            foreach(var a in rule.Template.Anchors())remap(a);
            if(rule.Template.Line!=null&&rule.Template.Line.InstanceId==previous)rule.Template.Line.InstanceId=instanceId;
            if(rule.Scope.Kind==AnnotationScopeKind.Instance&&rule.Members!=null)
            {
                if(oldKey!=newKey&&rule.Members.TryGetValue(oldKey,out var member))
                {rule.Members.Remove(oldKey);member.Id=AnnotationRules.MemberId(rule.OwnerViewId,rule.Id,newKey);rule.Members.Add(newKey,member);}
            }
            rule.SourceInstanceId=instanceId;rule.Scope.InstanceId=instanceId;rule.Scope.ArrayRuleId=array?.Id??Guid.Empty;
            foreach(var savedMember in (rule.Members??new Dictionary<string,AnnotationRuleMember>()).Values){savedMember.Content=null;savedMember.Baseline=null;}
        }
    }
}
