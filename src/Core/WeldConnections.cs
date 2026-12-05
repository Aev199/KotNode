using System;
using System.Collections.Generic;
using System.Linq;

namespace KotNode.Core
{
    public enum WeldPartnerKind { FixedInstance=0, CorrespondingArrayCell=1 }
    // A logical connection belongs to the node, independently of views/leaders.
    public sealed class WeldConnectionRule
    {
        public int Schema { get; set; }=1;
        public Guid Id { get; set; }=Guid.NewGuid();
        public Guid SourcePrimaryId { get; set; }
        public Guid SourceSecondaryId { get; set; }
        public Guid DefinitionId { get; set; }
        public AnnotationScope PrimaryScope { get; set; }=new AnnotationScope();
        public WeldPartnerKind PartnerKind { get; set; }
        public Guid FixedSecondaryId { get; set; }
        public Guid SecondaryArrayId { get; set; }
        public int? SecondaryColumnOffset { get; set; }
        public int? SecondaryRowOffset { get; set; }
        public ModelWeldPath ModelPath { get; set; }
        public List<string> SuppressedSlots { get; set; }=new List<string>();
    }
    public sealed class WeldConnection
    {
        public Guid Id { get; internal set; }
        public Guid RuleId { get; internal set; }
        public string SlotKey { get; internal set; }
        public Guid PrimaryId { get; internal set; }
        public Guid SecondaryId { get; internal set; }
        public AnnotationReferenceState State { get; internal set; }
        public List<ModelWeldSegment> Path { get; internal set; }
    }
    public static class WeldConnections
    {
        public static void Validate(AssemblyMark mark)
        {
            Guard.Require(mark!=null&&mark.Id!=Guid.Empty,"Не задан узел для сварных соединений.");
            var rules=mark.WeldConnectionRules??new List<WeldConnectionRule>();
            Guard.Require(rules.Count<=1000&&(rules.Count==0||mark.Schema>=31),"Правила соединений требуют модели версии 31.");
            var ids=new HashSet<Guid>();
            foreach(var rule in rules)
            {
                Guard.Require(rule!=null&&rule.Schema==1&&rule.Id!=Guid.Empty&&ids.Add(rule.Id)&&rule.SourcePrimaryId!=Guid.Empty&&rule.SourceSecondaryId!=Guid.Empty&&rule.SourcePrimaryId!=rule.SourceSecondaryId&&
                    rule.DefinitionId!=Guid.Empty&&(mark.WeldDefinitions??new List<WeldDefinition>()).Any(d=>d.Id==rule.DefinitionId),"Повреждено правило сварного соединения или общее определение шва.");
                AnnotationRules.ValidateScope(rule.PrimaryScope);
                if(rule.ModelPath!=null)
                {
                    Guard.Require(mark.Schema>=32 && !string.IsNullOrWhiteSpace(rule.ModelPath.FaceKey),
                        "Траектория 3D-шва требует версии модели 32 и выбранной грани.");
                    Guard.Require(rule.ModelPath.FaceKey!=ModelWelds.PipeFitFaceKey||mark.Schema>=40,
                        "Шов по дуге контакта с трубой требует модели версии 40.");
                    Guard.Require(!ModelWelds.IsPipeEndFace(rule.ModelPath.FaceKey)||mark.Schema>=49,
                        "Шов по контуру торца трубы требует модели версии 49.");
                    Guard.Require(!ModelWelds.IsPipeFlank(rule.ModelPath.FaceKey)||mark.Schema>=50,
                        "Двусторонний продольный шов по трубе требует модели версии 50.");
                }
                Guard.Require(Enum.IsDefined(typeof(WeldPartnerKind),rule.PartnerKind)&&
                    (rule.PartnerKind==WeldPartnerKind.FixedInstance?rule.FixedSecondaryId!=Guid.Empty:rule.SecondaryArrayId!=Guid.Empty),"Не задан второй участник соединения.");
                Guard.Require(Math.Abs((long)(rule.SecondaryColumnOffset??0))<200&&Math.Abs((long)(rule.SecondaryRowOffset??0))<200,"Смещение ячейки сварного соединения вне диапазона.");
                var suppressed=rule.SuppressedSlots??new List<string>();
                Guard.Require(suppressed.Count<=40000&&suppressed.All(ValidKey)&&suppressed.Distinct().Count()==suppressed.Count,"Повреждены исключения сварных соединений.");
            }
        }
        public static bool ValidKey(string key)
        {
            if(key=="role")return true;
            if(key!=null&&key.StartsWith("instance:")&&Guid.TryParseExact(key.Substring(9),"N",out var id))return id!=Guid.Empty&&key=="instance:"+id.ToString("N");
            var pair=(key??"").Split(':');
            return pair.Length==2&&int.TryParse(pair[0],out var x)&&int.TryParse(pair[1],out var y)&&x>=0&&x<200&&y>=0&&y<200&&key==x+":"+y;
        }
        sealed class Slot
        {
            internal string Key;internal Guid Id;internal int X,Y;
            internal bool Lost;
        }
        static PlacementRule Array(AssemblyMark mark,Guid id)
            =>mark.PlacementRules.FirstOrDefault(r=>r.Id==id&&PlacementArrays.IsArray(r.Kind));
        static Guid At(PlacementRule rule,int x,int y)
        {
            var cells=ArrayAnchors.Cells(rule);int columns=ArrayAnchors.Columns(rule);
            if(x<0||x>=columns||y<0||y*columns+x>=cells.Count)return Guid.Empty;
            return cells[y*columns+x];
        }
        static IEnumerable<Slot> Slots(AssemblyMark mark,AnnotationScope scope)
        {
            if(scope.Kind==AnnotationScopeKind.Instance)
            {
                var owner=Array(mark,scope.ArrayRuleId)??ArrayAnchors.Owner(mark,scope.InstanceId);
                int columns=owner==null?1:ArrayAnchors.Columns(owner),index=owner==null?0:ArrayAnchors.Cells(owner).IndexOf(scope.InstanceId);
                var dormant=owner?.DormantCells?.FirstOrDefault(c=>c.InstanceId==scope.InstanceId);
                yield return new Slot{Key="instance:"+scope.InstanceId.ToString("N"),Id=scope.InstanceId,X=dormant?.Column??Math.Max(0,index)%columns,Y=dormant?.Row??Math.Max(0,index)/columns};yield break;
            }
            var array=Array(mark,scope.ArrayRuleId);
            if(array==null){yield return new Slot{Key="role",Lost=true};yield break;}
            var cells=ArrayAnchors.Cells(array);int count=ArrayAnchors.Columns(array);
            if(scope.Kind==AnnotationScopeKind.Role)
            {
                var id=ArrayAnchors.Slot(array,new ViewAnchor{ColumnRole=scope.ColumnRole,RowRole=scope.RowRole,Column=scope.Column,Row=scope.Row});
                int index=cells.IndexOf(id);
                yield return new Slot{Key="role",Id=id,X=index<0?scope.Column:index%count,Y=index<0?scope.Row:index/count};yield break;
            }
            if(scope.Kind==AnnotationScopeKind.SelectedCells)
            {
                foreach(var cell in scope.Cells)
                {
                    var id=At(array,cell.Column,cell.Row);
                    if(id==Guid.Empty)id=array.DormantCells?.FirstOrDefault(c=>c.Column==cell.Column&&c.Row==cell.Row)?.InstanceId??Guid.Empty;
                    yield return new Slot{Key=cell.Column+":"+cell.Row,Id=id,X=cell.Column,Y=cell.Row};
                }
                yield break;
            }
            for(int i=0;i<cells.Count;i++)
            {
                int sx=i%count,sy=i/count;
                if(!AnnotationRules.MatchesSlice(scope,array,sx,sy))continue;
                yield return new Slot{Key=sx+":"+sy,Id=cells[i],X=sx,Y=sy};
            }
            foreach(var cell in array.DormantCells??new List<ArraySlotIdentity>())
                yield return new Slot{Key=cell.Column+":"+cell.Row,Id=cell.InstanceId,X=cell.Column,Y=cell.Row};
        }
        public static Guid ConnectionId(AssemblyMark mark,Guid ruleId,string slot)
            =>AnnotationRules.MemberId(mark.Id,ruleId,slot);
        // Read-only scope for a solved model during one drawing operation.
        // Never keep geometry caches across parameter edits or transactions.
        [ThreadStatic] static ReadBatch current;
        public sealed class ReadBatch : IDisposable
        {
            internal AssemblyMark Mark;
            internal ReadBatch Previous,Shared;
            internal Dictionary<Guid,List<WeldConnection>> Results=new Dictionary<Guid,List<WeldConnection>>();
            internal Func<Guid,Guid,List<ModelWeldSegment>,List<ModelWeldSegment>> Trimmer;
            internal int Hits;
            public int ResolvedRules=>Shared.Results.Count;
            public int CacheHits=>Shared.Hits;
            internal ReadBatch(AssemblyMark mark)
            {
                Mark=mark;Previous=current;Shared=Previous!=null&&ReferenceEquals(Previous.Mark,mark)?Previous.Shared:this;
                if(Shared==this)Validate(mark);
                current=this;
            }
            public void Dispose(){if(ReferenceEquals(current,this))current=Previous;}
        }
        public static ReadBatch BeginReadBatch(AssemblyMark mark)=>new ReadBatch(mark);
        public static List<WeldConnection> Resolve(AssemblyMark mark,WeldConnectionRule rule)
        {
            var batch=current!=null&&ReferenceEquals(current.Mark,mark)?current.Shared:null;
            if(batch==null)return ResolveCore(mark,rule,null);
            if(batch.Results.TryGetValue(rule.Id,out var cached)){batch.Hits++;return cached;}
            var result=ResolveCore(mark,rule,batch);batch.Results.Add(rule.Id,result);return result;
        }
        static List<WeldConnection> ResolveCore(AssemblyMark mark,WeldConnectionRule rule,ReadBatch batch)
        {
            if(batch==null)Validate(mark);Guard.Require((mark.WeldConnectionRules??new List<WeldConnectionRule>()).Any(r=>r.Id==rule.Id),"Соединение не относится к этому узлу.");
            var lifecycle=new AnnotationLifecycle(mark);var result=new List<WeldConnection>();
            var partner=rule.PartnerKind==WeldPartnerKind.CorrespondingArrayCell?Array(mark,rule.SecondaryArrayId):null;
            Func<Guid,Guid,List<ModelWeldSegment>,List<ModelWeldSegment>> trim=null;
            if(rule.ModelPath!=null&&rule.ModelPath.TrimObstacles!=false)
                trim=batch==null?ModelWelds.CreateTrimmer(mark):batch.Trimmer??(batch.Trimmer=ModelWelds.CreateTrimmer(mark));
            foreach(var slot in Slots(mark,rule.PrimaryScope))
            {
                Guid second=rule.PartnerKind==WeldPartnerKind.FixedInstance?rule.FixedSecondaryId:partner==null?Guid.Empty:At(partner,slot.X+(rule.SecondaryColumnOffset??0),slot.Y+(rule.SecondaryRowOffset??0));
                var a=slot.Lost?AnnotationReferenceState.Lost:slot.Id==Guid.Empty?AnnotationReferenceState.Dormant:lifecycle.Instance(slot.Id);
                var b=rule.PartnerKind==WeldPartnerKind.CorrespondingArrayCell&&partner==null?AnnotationReferenceState.Lost:second==Guid.Empty?AnnotationReferenceState.Dormant:lifecycle.Instance(second);
                var state=AnnotationLifecycle.Combine(new[]{a,b});
                if(slot.Id!=Guid.Empty&&slot.Id==second)state=AnnotationReferenceState.Lost;
                if(state!=AnnotationReferenceState.Lost&&(rule.SuppressedSlots?.Contains(slot.Key)==true||rule.SuppressedSlots?.Contains("instance:"+slot.Id.ToString("N"))==true))state=AnnotationReferenceState.Dormant;
                List<ModelWeldSegment> path=null;
                if(state==AnnotationReferenceState.Active&&rule.ModelPath!=null)
                {
                    path=ModelWelds.Contact(mark,slot.Id,second,rule.ModelPath.Top,rule.ModelPath.FaceKey);
                    if(path.Count==0)
                        state=(rule.ModelPath.FaceKey==ModelWelds.PipeFitFaceKey&&ModelWelds.IsPipeFitPair(mark,slot.Id,second)||
                            (ModelWelds.IsPipeEndFace(rule.ModelPath.FaceKey)||ModelWelds.IsPipeFlank(rule.ModelPath.FaceKey))&&
                            ModelWelds.CanUsePipeEnd(mark,slot.Id,second))
                            ?AnnotationReferenceState.Dormant:AnnotationReferenceState.Lost;
                    else if(trim!=null)
                    {
                        path=trim(slot.Id,second,path);
                        if(path.Count==0)state=AnnotationReferenceState.Dormant;
                    }
                }
                result.Add(new WeldConnection{Id=ConnectionId(mark,rule.Id,slot.Key),RuleId=rule.Id,SlotKey=slot.Key,PrimaryId=slot.Id,SecondaryId=second,State=state,Path=path});
            }
            return result;
        }
        public static ViewAnchor Anchor(ViewWeldOverlay weld)
            =>new ViewAnchor{Kind=ViewAnchorKind.WeldMidpoint,WeldId=weld.ConnectionId==Guid.Empty?weld.Id:weld.ConnectionId,
                WeldConnectionRuleId=weld.ConnectionRuleId,WeldConnectionSlot=weld.ConnectionSlotKey};
        static void MapAnchor(ViewAnchor anchor,Guid first,Guid firstTarget,Guid second,Guid secondTarget)
        {
            if(anchor==null)return;
            if(anchor.InstanceId==first&&firstTarget!=Guid.Empty){anchor.InstanceId=firstTarget;anchor.ArrayRuleId=Guid.Empty;}
            else if(anchor.InstanceId==second&&secondTarget!=Guid.Empty){anchor.InstanceId=secondTarget;anchor.ArrayRuleId=Guid.Empty;}
            MapAnchor(anchor.Secondary,first,firstTarget,second,secondTarget);
        }
        public static ViewAnchor BindAnchor(AssemblyMark mark,Guid ruleId,string slot,ViewAnchor point)
        {
            var rule=mark.WeldConnectionRules.Single(r=>r.Id==ruleId);
            var pair=Resolve(mark,rule).FirstOrDefault(c=>c.SlotKey==slot);
            var copy=Json.Copy(point);copy.WeldId=ConnectionId(mark,ruleId,slot);copy.WeldConnectionRuleId=ruleId;copy.WeldConnectionSlot=slot;
            if(pair!=null)MapAnchor(copy,pair.PrimaryId,rule.SourcePrimaryId,pair.SecondaryId,rule.SourceSecondaryId);
            return copy;
        }
        public static ViewAnchor CurrentAnchor(AssemblyMark mark,ViewAnchor anchor)
        {
            if(anchor==null||anchor.WeldConnectionRuleId==Guid.Empty||mark==null)return anchor;
            var copy=Json.Copy(anchor);copy.WeldId=ConnectionId(mark,copy.WeldConnectionRuleId,copy.WeldConnectionSlot);
            var rule=mark.WeldConnectionRules?.FirstOrDefault(r=>r.Id==copy.WeldConnectionRuleId);
            var pair=rule==null?null:Resolve(mark,rule).FirstOrDefault(c=>c.SlotKey==copy.WeldConnectionSlot);
            if(pair!=null)MapAnchor(copy,rule.SourcePrimaryId,pair.PrimaryId,rule.SourceSecondaryId,pair.SecondaryId);
            return copy;
        }
        public static AnnotationReferenceState State(AssemblyMark mark,Guid ruleId,string slot)
        {
            var rule=mark?.WeldConnectionRules?.FirstOrDefault(r=>r.Id==ruleId);
            if(rule==null)return AnnotationReferenceState.Lost;
            if(!ValidKey(slot))return AnnotationReferenceState.Lost;
            var connections=Resolve(mark,rule);
            return connections.FirstOrDefault(c=>c.SlotKey==slot)?.State??
                (connections.Any(c=>c.State==AnnotationReferenceState.Lost)?AnnotationReferenceState.Lost:AnnotationReferenceState.Dormant);
        }
    }
}
