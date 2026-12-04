using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

namespace KotNode.Core
{
    public enum AnnotationScopeKind { Instance=0, Array=1, Role=2, SelectedCells=3 }
    public sealed class AnnotationScope
    {
        public AnnotationScopeKind Kind { get; set; }
        public Guid InstanceId { get; set; }
        public Guid ArrayRuleId { get; set; }
        public ArrayAnchorRole ColumnRole { get; set; }
        public ArrayAnchorRole RowRole { get; set; }
        public int Column { get; set; }
        public int Row { get; set; }
        public ArraySliceKind SliceKind { get; set; }
        public List<ArrayCell> Cells { get; set; }=new List<ArrayCell>();
    }
    // One typed payload. Weld images reference a separate logical connection rule.
    public sealed class AnnotationTemplate
    {
        public ViewWeldOverlay Weld { get; set; }
        public ViewDimension Dimension { get; set; }
        public ViewLeader Leader { get; set; }
        public ViewAxisMark Axis { get; set; }
        public ViewBreak Break { get; set; }
        public ViewSectionCallout Callout { get; set; }
        public ViewLineOverride Line { get; set; }
        public object Value()=> (object)Dimension??(object)Leader??(object)Axis??(object)Break??(object)Callout??(object)Line??Weld;
        public IEnumerable<ViewAnchor> Anchors()
        {
            if(Dimension!=null){yield return Dimension.AnchorA;if(Dimension.AnchorB!=null)yield return Dimension.AnchorB;if(Dimension.Vertex!=null)yield return Dimension.Vertex;}
            if(Leader!=null){yield return Leader.Target;foreach(var a in Leader.ExtraTargets??new List<ViewAnchor>())yield return a;}
            if(Axis!=null){yield return Axis.Center;if(Axis.End!=null)yield return Axis.End;}
            if(Break!=null){yield return Break.A;yield return Break.B;}
            if(Callout!=null){yield return Callout.Start;yield return Callout.End;}
            if(Weld!=null)foreach(var a in new[]{Weld.SectionAnchor,Weld.SecondSectionAnchor,Weld.EndSectionAnchor,Weld.StartBoundary?.Edge,Weld.EndBoundary?.Edge}.Where(a=>a!=null))yield return a;
        }
        public void Validate()
        {
            Guard.Require(new object[]{Dimension,Leader,Axis,Break,Callout,Line,Weld}.Count(x=>x!=null)==1,"У правила должен быть ровно один шаблон оформления.");
            if(Dimension!=null){ViewAnnotations.ValidateDimension(Dimension);Guard.Require(Dimension.Chain==null,"Цепочка уже относится к массиву и не может быть повторяемым шаблоном.");}
            if(Leader!=null){ViewAnnotations.ValidateLeader(Leader);Guard.Require(Leader.Kind!=ViewLeaderKind.Weld&&Leader.TargetArrayId==Guid.Empty,"Повторяемое обозначение шва требует правила соединения; гребёнка массива уже имеет область действия.");}
            foreach(var a in Anchors())ViewAnnotations.ValidateAnchor(a);
            if(Axis!=null)Guard.Require(Axis.Id!=Guid.Empty&&Guard.Positive(Axis.OverhangScale),"Повреждён шаблон осей.");
            if(Break!=null)Guard.Require(Break.Id!=Guid.Empty&&Guard.Positive(Break.AmplitudeRatio)&&Break.AmplitudeRatio<=.5&&Math.Abs(Break.Side)==1,"Повреждён шаблон обрыва.");
            if(Callout!=null)Guard.Require(Callout.Id!=Guid.Empty&&Math.Abs(Callout.DirectionSign)==1,"Повреждён шаблон разреза.");
            if(Line!=null)ViewLineOverrides.Validate(Line);
            if(Weld!=null)ViewWelds.Validate(Weld);
        }
        internal void SetId(Guid id)
        {
            if(Dimension!=null)Dimension.Id=id;if(Leader!=null)Leader.Id=id;if(Axis!=null)Axis.Id=id;
            if(Break!=null)Break.Id=id;if(Callout!=null)Callout.Id=id;if(Line!=null)Line.BatchId=id;if(Weld!=null){Weld.Id=id;Weld.BatchId=id;Weld.GroupId=Guid.Empty;}
        }
    }
    public sealed class AnnotationMemberEdits
    {
        public List<string> Fields { get; set; }=new List<string>();
        public AnnotationTemplate Values { get; set; }
    }
    public sealed class AnnotationRuleMember
    {
        public Guid Id { get; set; }
        public bool Suppressed { get; set; }
        public AnnotationMemberEdits Edits { get; set; }=new AnnotationMemberEdits();
        // Last rendered values permit grip capture without freezing inherited properties.
        public AnnotationTemplate Content { get; set; }
        public AnnotationTemplate Baseline { get; set; }
    }
    public sealed class AnnotationRule
    {
        public int Schema { get; set; }=1;
        public Guid Id { get; set; }=Guid.NewGuid();
        public Guid OwnerViewId { get; set; }
        public Guid SourceInstanceId { get; set; }
        public Guid ConnectionRuleId { get; set; }
        // View-level switch, independent of per-cell overrides and the physical rule.
        public bool? ModelPresentationDisabled { get; set; }
        public AnnotationScope Scope { get; set; }=new AnnotationScope();
        public AnnotationTemplate Template { get; set; }
        public Dictionary<string,AnnotationRuleMember> Members { get; set; }=new Dictionary<string,AnnotationRuleMember>();
    }
    public sealed class AnnotationRuleExpansion
    {
        public List<AnnotationTemplate> Contents { get; }=new List<AnnotationTemplate>();
        public List<ViewWeldOverlay> Welds { get; }=new List<ViewWeldOverlay>();
        public List<ViewDimension> Dimensions { get; }=new List<ViewDimension>();
        public List<ViewLeader> Leaders { get; }=new List<ViewLeader>();
        public List<ViewAxisMark> Axes { get; }=new List<ViewAxisMark>();
        public List<ViewBreak> Breaks { get; }=new List<ViewBreak>();
        public List<ViewSectionCallout> Callouts { get; }=new List<ViewSectionCallout>();
        public List<ViewLineOverride> Lines { get; }=new List<ViewLineOverride>();
        public int LostRules { get; internal set; }
        public List<string> LostDetails { get; }=new List<string>();
        internal void Lost(AnnotationRule rule,string reason)
        {LostRules++;if(LostDetails.Count<200)LostDetails.Add("Правило "+rule.Id.ToString("N").Substring(0,8)+": "+reason);}
        internal void Add(AnnotationTemplate t)
        {
            Contents.Add(t);if(t.Weld!=null)Welds.Add(t.Weld);
            if(t.Dimension!=null)Dimensions.Add(t.Dimension);if(t.Leader!=null)Leaders.Add(t.Leader);
            if(t.Axis!=null)Axes.Add(t.Axis);if(t.Break!=null)Breaks.Add(t.Break);
            if(t.Callout!=null)Callouts.Add(t.Callout);if(t.Line!=null)Lines.Add(t.Line);
        }
    }
    public static class AnnotationRules
    {
        // General annotation tools do not own weld images or the line-edit journal.
        public static bool IsAnnotationCategory(AnnotationRule rule,string category)
        {
            var t=rule?.Template;if(t==null)return false;
            return t.Dimension!=null&&(category=="All"||category=="Dimensions")||
                t.Leader!=null&&(category=="All"||category=="Leaders")||
                t.Axis!=null&&(category=="All"||category=="Axes")||
                t.Break!=null&&(category=="All"||category=="Breaks")||
                t.Callout!=null&&(category=="All"||category=="Callouts");
        }
        static IEnumerable<PropertyInfo> Editable(AnnotationTemplate t)
            =>t.Value().GetType().GetProperties().Where(p=>p.CanWrite&&p.Name!="Layout"&&p.Name!="TextPlacement"&&p.Name!="Id"&&p.Name!="BatchId"&&p.Name!="Chain"&&p.Name!="TargetArrayId"&&(t.Weld==null||!new[]{"DefinitionId","ConnectionId","ConnectionRuleId","ConnectionSlotKey","GroupId","LegMm","Style"}.Contains(p.Name)));
        static bool Same(object a,object b,Type type)
        {
            if(a==null||b==null)return a==b;
            if(a is double da&&b is double db)return Math.Abs(da-db)<=1e-6;
            if(type.IsValueType||a is string)return a.Equals(b);
            Func<object,string> write=value=>{using(var s=new MemoryStream()){new DataContractJsonSerializer(type).WriteObject(s,value);return Encoding.UTF8.GetString(s.ToArray());}};
            return write(a)==write(b);
        }
        public static void Validate(IEnumerable<AnnotationRule> source,Guid viewId)
        {
            var rules=(source??Enumerable.Empty<AnnotationRule>()).ToList();var ids=new HashSet<Guid>();
            Guard.Require(rules.Count<=1000&&rules.Sum(r=>r?.Members?.Count??0)<=40000,"Слишком много правил или сохранённых мест оформления.");
            foreach(var r in rules)
            {
                Guard.Require(r!=null&&(r.Schema==1||r.Schema==2)&&r.Id!=Guid.Empty&&ids.Add(r.Id)&&r.OwnerViewId==viewId&&viewId!=Guid.Empty&&r.SourceInstanceId!=Guid.Empty&&r.Scope!=null&&r.Template!=null,"Повреждено правило оформления или его версия/владелец.");
                r.Template.Validate();var scope=r.Scope;
                Guard.Require(r.Template.Weld==null?r.Schema==1&&r.ConnectionRuleId==Guid.Empty:r.Schema==2&&r.ConnectionRuleId!=Guid.Empty,"Изображение соединения требует правила версии 2 и ссылки на соединение.");
                Guard.Require(r.Template.Anchors().Any(a=>Uses(a,r.SourceInstanceId))||r.Template.Line?.InstanceId==r.SourceInstanceId||r.Template.Weld?.InstanceId==r.SourceInstanceId,"Шаблон не содержит привязки к исходному экземпляру.");
                ValidateScope(scope);
                foreach(var pair in r.Members??new Dictionary<string,AnnotationRuleMember>())
                {
                    var m=pair.Value;
                    Guard.Require(!string.IsNullOrWhiteSpace(pair.Key)&&m!=null&&m.Id==MemberId(viewId,r.Id,pair.Key)&&m.Edits!=null&&m.Edits.Fields!=null,"Повреждено место правила оформления.");
                    Guard.Require(m.Edits.Fields.Distinct().Count()==m.Edits.Fields.Count&&m.Edits.Fields.All(f=>Editable(r.Template).Any(p=>p.Name==f)),"Неподдерживаемая индивидуальная правка оформления.");
                    foreach(var t in new[]{m.Content,m.Baseline,m.Edits.Values}.Where(t=>t!=null))
                    {t.Validate();Guard.Require(t.Value().GetType()==r.Template.Value().GetType(),"Тип правки не соответствует шаблону.");}
                    Guard.Require(m.Edits.Fields.Count==0||m.Edits.Values!=null,"Отсутствуют значения индивидуальных правок.");
                }
            }
        }
        public static void ValidateScope(AnnotationScope scope)
        {
            Guard.Require(scope!=null,"Не задана область действия оформления.");
                Guard.Require(Enum.IsDefined(typeof(AnnotationScopeKind),scope.Kind)&&
                    (scope.Kind==AnnotationScopeKind.Instance?scope.InstanceId!=Guid.Empty:scope.ArrayRuleId!=Guid.Empty),"Не задана область действия оформления.");
                Guard.Require(Enum.IsDefined(typeof(ArrayAnchorRole),scope.ColumnRole)&&Enum.IsDefined(typeof(ArrayAnchorRole),scope.RowRole)&&
                    Enum.IsDefined(typeof(ArraySliceKind),scope.SliceKind)&&scope.Column>=0&&scope.Column<200&&scope.Row>=0&&scope.Row<200,"Повреждена роль оформления.");
                var cells=scope.Cells??new List<ArrayCell>();
                Guard.Require(cells.Count<=200&&cells.All(c=>c!=null&&c.Column>=0&&c.Column<200&&c.Row>=0&&c.Row<200)&&cells.Select(c=>c.Column+":"+c.Row).Distinct().Count()==cells.Count&&
                    (scope.Kind!=AnnotationScopeKind.SelectedCells||cells.Count>0),"Неверные выбранные ячейки оформления.");
        }
        public static Guid MemberId(Guid view,Guid rule,string slot)
        {
            using(var hash=SHA256.Create())return new Guid(hash.ComputeHash(Encoding.UTF8.GetBytes(view.ToString("N")+rule.ToString("N")+":"+slot)).Take(16).ToArray());
        }
        static IEnumerable<Guid> ReferenceInstances(ViewAnchor a)
        {if(a==null)yield break;yield return a.InstanceId;foreach(var id in ReferenceInstances(a.Secondary))yield return id;}
        static bool Uses(ViewAnchor a,Guid id)=>a!=null&&(a.InstanceId==id||Uses(a.Secondary,id));
        static void Remap(ViewAnchor a,Guid from,Guid to)
        {
            if(a==null)return;
            if(a.InstanceId==from){a.InstanceId=to;a.ArrayRuleId=Guid.Empty;}
            Remap(a.Secondary,from,to);
        }
        internal static bool MatchesSlice(AnnotationScope scope,PlacementRule array,int x,int y)
        {
            if(scope==null||scope.SliceKind==ArraySliceKind.All||array==null)return true;
            int columns=ArrayAnchors.Columns(array),rows=(ArrayAnchors.Cells(array).Count+columns-1)/columns;
            if(scope.SliceKind==ArraySliceKind.Perimeter)
                return x==0||x==columns-1||(array.Kind==PlacementRuleKind.RectangularArray&&(y==0||y==rows-1));
            int count=scope.SliceKind==ArraySliceKind.Row?rows:columns;
            var role=scope.SliceKind==ArraySliceKind.Row?scope.RowRole:scope.ColumnRole;
            int idx=scope.SliceKind==ArraySliceKind.Row?scope.Row:scope.Column;
            int target;
            switch(role){case ArrayAnchorRole.First:target=0;break;case ArrayAnchorRole.Last:target=Math.Max(0,count-1);break;case ArrayAnchorRole.Middle:target=Math.Max(0,(count-1)/2);break;default:target=idx;break;}
            return (scope.SliceKind==ArraySliceKind.Row?y:x)==target;
        }
        internal static IEnumerable<KeyValuePair<string,Guid>> Targets(AssemblyMark mark,AnnotationRule rule)
        {
            var scope=rule.Scope;
            if(scope.Kind==AnnotationScopeKind.Instance){yield return new KeyValuePair<string,Guid>("instance:"+scope.InstanceId.ToString("N"),scope.InstanceId);yield break;}
            var array=mark.PlacementRules.FirstOrDefault(r=>r.Id==scope.ArrayRuleId&&PlacementArrays.IsArray(r.Kind));
            if(array==null)yield break;
            var cells=ArrayAnchors.Cells(array);int columns=ArrayAnchors.Columns(array);
            if(scope.Kind==AnnotationScopeKind.Role)
            {
                var role=new ViewAnchor{ColumnRole=scope.ColumnRole,RowRole=scope.RowRole,Column=scope.Column,Row=scope.Row};
                var id=ArrayAnchors.Slot(array,role);if(id!=Guid.Empty)yield return new KeyValuePair<string,Guid>("role",id);yield break;
            }
            for(int i=0;i<cells.Count;i++)
            {
                int x=i%columns,y=i/columns;
                if(scope.Kind==AnnotationScopeKind.SelectedCells&&!(scope.Cells??new List<ArrayCell>()).Any(c=>c.Column==x&&c.Row==y))continue;
                if(scope.Kind==AnnotationScopeKind.Array&&!MatchesSlice(scope,array,x,y))continue;
                yield return new KeyValuePair<string,Guid>(x+":"+y,cells[i]);
            }
        }
        public static bool IsModelPresentation(AnnotationRule rule)
            =>rule?.Template?.Weld!=null&&rule.ConnectionRuleId!=Guid.Empty&&rule.Template.Weld.SourceKey==ModelWelds.Source(rule.ConnectionRuleId);

        // Resolve the live definition from the physical rule: cached templates
        // may still refer to the definition that preceded grouping.
        public static List<AnnotationRule> ModelVisibilityTargets(AssemblyMark mark,IEnumerable<AnnotationRule> source,Guid selectedRule,bool group)
        {
            var roots=mark.WeldConnectionRules??new List<WeldConnectionRule>();
            var selected=roots.Single(r=>r.Id==selectedRule);
            var ids=new HashSet<Guid>(roots.Where(r=>r.Id==selectedRule||group&&r.DefinitionId==selected.DefinitionId).Select(r=>r.Id));
            return (source??Enumerable.Empty<AnnotationRule>()).Where(r=>IsModelPresentation(r)&&ids.Contains(r.ConnectionRuleId)).ToList();
        }

        public static void SetModelVisibility(IEnumerable<AnnotationRule> targets,ModelWeldVisibility mode)
        {
            Guard.Require(Enum.IsDefined(typeof(ModelWeldVisibility),mode),"Неверный режим видимости.");
            Action<ViewWeldOverlay> apply=w=>{if(w==null)return;w.ModelVisibility=mode;w.ModelHiddenOverride=null;w.IsHidden=false;};
            foreach(var rule in targets.Where(IsModelPresentation))
            {
                apply(rule.Template.Weld);
                foreach(var m in Members(new[]{rule}))
                {
                    m.Edits?.Fields?.RemoveAll(x=>x==nameof(ViewWeldOverlay.ModelVisibility)||x==nameof(ViewWeldOverlay.ModelHiddenOverride)||x==nameof(ViewWeldOverlay.IsHidden));
                    apply(m.Content?.Weld);apply(m.Baseline?.Weld);
                }
            }
        }

        public static void SetModelVisibilityRange(IEnumerable<AnnotationRule> targets,double from,double to,ModelWeldVisibility mode,bool reset=false)
        {
            Action<ViewWeldOverlay> apply=w=>{
                if(w==null)return;
                if(reset)w.ModelVisibilityFragments=null;
                else ViewWelds.SetVisibilityFragment(w,from,to,mode);
            };
            foreach(var rule in targets.Where(IsModelPresentation))
            {
                apply(rule.Template.Weld);
                foreach(var m in Members(new[]{rule}))
                {
                    // Keep unrelated manual intervals. An explicit per-cell
                    // override remains explicit, with the new range merged in.
                    if(reset)m.Edits?.Fields?.RemoveAll(x=>x==nameof(ViewWeldOverlay.ModelVisibilityFragments));
                    else if(m.Edits?.Fields?.Contains(nameof(ViewWeldOverlay.ModelVisibilityFragments))==true)apply(m.Edits.Values?.Weld);
                    apply(m.Content?.Weld);apply(m.Baseline?.Weld);
                }
            }
        }

        public static HashSet<Guid> DisabledModelConnections(IEnumerable<AnnotationRule> source)
            =>new HashSet<Guid>((source??Enumerable.Empty<AnnotationRule>()).Where(IsModelPresentation)
                .GroupBy(r=>r.ConnectionRuleId).Where(g=>g.All(r=>r.ModelPresentationDisabled==true)).Select(g=>g.Key));

        // Preview never overwrites the last rendered state needed for native grip capture.
        public static AnnotationRuleExpansion Expand(AssemblyMark mark,Guid viewId,IEnumerable<AnnotationRule> source,bool remember=true)
        {
            Guard.Require(mark!=null,"Не задан узел для правил оформления.");
            var rules=(source??Enumerable.Empty<AnnotationRule>()).ToList();Validate(rules,viewId);
            var result=new AnnotationRuleExpansion();var lifecycle=new AnnotationLifecycle(mark);
            var pending=new List<Tuple<AnnotationRule,string,AnnotationRuleMember,AnnotationTemplate>>();
            Guard.Require(rules.Sum(r=>Targets(mark,r).Count(t=>r.Members==null||!r.Members.ContainsKey(t.Key)))+rules.Sum(r=>r.Members?.Count??0)<=40000,"Превышено количество сохранённых мест оформления.");
            foreach(var rule in rules)
            {
                if(IsModelPresentation(rule)&&rule.ModelPresentationDisabled==true)continue;
                if(rule.Template.Weld!=null)
                {
                    var connectionRule=mark.WeldConnectionRules?.FirstOrDefault(r=>r.Id==rule.ConnectionRuleId);
                    if(connectionRule==null){result.Lost(rule,"Не найдено правило сварного соединения.");continue;}
                    Guard.Require(rule.SourceInstanceId==connectionRule.SourcePrimaryId,"Исходная деталь изображения не совпадает с соединением.");
                    Guard.Require(new[]{rule.Template.Weld.InstanceId}.Concat(rule.Template.Anchors().SelectMany(ReferenceInstances)).All(id=>id==connectionRule.SourcePrimaryId||id==connectionRule.SourceSecondaryId),"Кромки изображения должны принадлежать двум участникам соединения.");
                    var sliceArray=rule.Scope.Kind==AnnotationScopeKind.Array&&rule.Scope.SliceKind!=ArraySliceKind.All
                        ?mark.PlacementRules.FirstOrDefault(r=>r.Id==rule.Scope.ArrayRuleId&&PlacementArrays.IsArray(r.Kind)):null;
                    foreach(var connection in WeldConnections.Resolve(mark,connectionRule))
                    {
                        if(sliceArray!=null)
                        {
                            var xy=(connection.SlotKey??"").Split(':');
                            if(xy.Length!=2||!int.TryParse(xy[0],out var sx)||!int.TryParse(xy[1],out var sy)||!MatchesSlice(rule.Scope,sliceArray,sx,sy))continue;
                        }
                        if(connection.State!=AnnotationReferenceState.Active){if(connection.State==AnnotationReferenceState.Lost)result.Lost(rule,"Шов, ячейка "+connection.SlotKey+": отсутствует участник или линия контакта ("+(connectionRule.ModelPath?.FaceKey??"2D")+").");continue;}
                        var member=rule.Members!=null&&rule.Members.TryGetValue(connection.SlotKey,out var existing)?existing:null;
                        if(member?.Suppressed==true)continue;
                        var content=Json.Copy(rule.Template);content.SetId(MemberId(viewId,rule.Id,connection.SlotKey));
                        MapConnection(content.Weld,connectionRule,connection);
                        ApplyEdits(content,member);
                        content.Validate();
                        if(remember)pending.Add(Tuple.Create(rule,connection.SlotKey,member,content));
                        result.Add(content);
                    }
                    continue;
                }
                if(rule.Scope.Kind!=AnnotationScopeKind.Instance&&!mark.PlacementRules.Any(r=>r.Id==rule.Scope.ArrayRuleId&&PlacementArrays.IsArray(r.Kind)))
                {result.Lost(rule,"Не найден исходный массив.");continue;}
                foreach(var target in Targets(mark,rule))
                {
                    var state=lifecycle.Instance(target.Value);
                    if(state==AnnotationReferenceState.Lost){result.Lost(rule,"Ячейка "+target.Key+": отсутствует исходная деталь.");continue;}
                    // Excluded cells keep saved edits but do not instantiate new graphics.
                    if(state==AnnotationReferenceState.Dormant)continue;
                    var member=rule.Members!=null&&rule.Members.TryGetValue(target.Key,out var found)?found:null;
                    if(member?.Suppressed==true)continue;
                    var content=Json.Copy(rule.Template);content.SetId(MemberId(viewId,rule.Id,target.Key));
                    foreach(var anchor in content.Anchors())Remap(anchor,rule.SourceInstanceId,target.Value);
                    if(content.Line!=null&&content.Line.InstanceId==rule.SourceInstanceId)content.Line.InstanceId=target.Value;
                    ApplyEdits(content,member);
                    content.Validate();
                    if(remember)pending.Add(Tuple.Create(rule,target.Key,member,content));
                    result.Add(content);
                }
            }
            Guard.Require(rules.Sum(r=>r.Members?.Count??0)+pending.Count(p=>p.Item3==null)<=40000,"Превышено количество сохранённых мест оформления.");
            // Validate every expanded payload before changing any saved member.
            foreach(var item in pending)
            {
                var member=item.Item3;
                if(item.Item1.Members==null)item.Item1.Members=new Dictionary<string,AnnotationRuleMember>();
                if(member==null){member=new AnnotationRuleMember{Id=MemberId(viewId,item.Item1.Id,item.Item2)};item.Item1.Members.Add(item.Item2,member);}
                member.Content=item.Item4;member.Baseline=Json.Copy(item.Item4);
            }
            return result;
        }
        static void ApplyEdits(AnnotationTemplate content,AnnotationRuleMember member)
        {
            if(content.Dimension!=null&&member?.Content?.Dimension!=null)
            {content.Dimension.Layout=Json.Copy(member.Content.Dimension.Layout);content.Dimension.TextPlacement=Json.Copy(member.Content.Dimension.TextPlacement);}
            if(content.Leader!=null&&member?.Content?.Leader!=null)content.Leader.Layout=Json.Copy(member.Content.Leader.Layout);

            if(member?.Edits?.Values==null)return;
            var values=Json.Copy(member.Edits.Values).Value();
            foreach(var p in Editable(content).Where(p=>member.Edits.Fields.Contains(p.Name)))p.SetValue(content.Value(),p.GetValue(values));
        }
        static void MapConnection(ViewWeldOverlay weld,WeldConnectionRule rule,WeldConnection connection)
        {
            Func<Guid,Guid> map=id=>id==rule.SourcePrimaryId?connection.PrimaryId:id==rule.SourceSecondaryId?connection.SecondaryId:id;
            Action<ViewAnchor> remap=null;remap=a=>{if(a==null)return;var id=map(a.InstanceId);if(id!=a.InstanceId||a.InstanceId==rule.SourcePrimaryId||a.InstanceId==rule.SourceSecondaryId){a.InstanceId=id;a.ArrayRuleId=Guid.Empty;}remap(a.Secondary);};
            weld.InstanceId=map(weld.InstanceId);foreach(var a in new[]{weld.SectionAnchor,weld.SecondSectionAnchor,weld.EndSectionAnchor,weld.StartBoundary?.Edge,weld.EndBoundary?.Edge})remap(a);
            weld.DefinitionId=rule.DefinitionId;weld.ConnectionId=connection.Id;weld.ConnectionRuleId=rule.Id;weld.ConnectionSlotKey=connection.SlotKey;
        }
        public static IEnumerable<AnnotationRuleMember> Members(IEnumerable<AnnotationRule> rules)
            =>(rules??Enumerable.Empty<AnnotationRule>()).SelectMany(r=>(r.Members??new Dictionary<string,AnnotationRuleMember>()).Values);
        public static void CaptureEdits(IEnumerable<AnnotationRule> rules)
        {
            foreach(var member in Members(rules).Where(m=>m.Content!=null&&m.Baseline!=null))
            {
                var changed=Editable(member.Content).Where(p=>!Same(p.GetValue(member.Content.Value()),p.GetValue(member.Baseline.Value()),p.PropertyType)).Select(p=>p.Name).ToList();
                if(changed.Count==0)continue;
                member.Edits.Fields=member.Edits.Fields.Union(changed).ToList();member.Edits.Values=Json.Copy(member.Content);
                member.Baseline=Json.Copy(member.Content);
            }
        }
        public static void RebindView(IEnumerable<AnnotationRule> rules,Guid viewId,IDictionary<Guid,Guid> viewIds)
        {
            foreach(var rule in rules??Enumerable.Empty<AnnotationRule>())
            {
                rule.OwnerViewId=viewId;
                Action<AnnotationTemplate> remap=t=>{
                    if(t?.Leader!=null){t.Leader.HasArrowOverride=false;t.Leader.ArrowBlockHandle=null;}
                    if(t?.Callout!=null&&t.Callout.TargetViewId!=Guid.Empty)
                    {Guard.Require(viewIds.TryGetValue(t.Callout.TargetViewId,out var id),"Разрез правила ссылается на вид вне семейства.");t.Callout.TargetViewId=id;}
                };
                remap(rule.Template);
                foreach(var pair in rule.Members??new Dictionary<string,AnnotationRuleMember>())
                {pair.Value.Id=MemberId(viewId,rule.Id,pair.Key);pair.Value.Content=null;pair.Value.Baseline=null;remap(pair.Value.Edits.Values);}
            }
        }
    }
}
