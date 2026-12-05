using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using KotNode.Core;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
namespace KotNode.AutoCAD
{
    public sealed partial class WeldCommands
    {
        enum ConnectionAction { Properties, Completed, Cancelled }
        static IEnumerable<Guid> References(ViewWeldOverlay weld)
        {
            yield return weld.InstanceId;
            var template=new AnnotationTemplate{Weld=weld};
            foreach(var anchor in template.Anchors())
            {yield return anchor.InstanceId;if(anchor.Secondary!=null)yield return anchor.Secondary.InstanceId;}
        }
        static string PartLabel(AssemblyMark mark,Guid id)
        {
            var instance=mark.Instances.FirstOrDefault(i=>i.Id==id);
            var array=ArrayAnchors.Owner(mark,id)??mark.PlacementRules.FirstOrDefault(r=>PlacementArrays.IsArray(r.Kind)&&r.DormantCells?.Any(c=>c.InstanceId==id)==true);
            var exemplar=instance??mark.Instances.FirstOrDefault(i=>i.Id==array?.TargetInstanceId);
            var part=exemplar==null?null:mark.Parts.FirstOrDefault(p=>p.Id==exemplar.PartId);
            return (part?.Name??"Деталь")+(array==null?"":" — массив, место "+(ArrayAnchors.Cells(array).IndexOf(id)+1))+" ["+id.ToString("N").Substring(0,6)+"]";
        }
        static ViewWeldOverlay Canonical(ViewWeldOverlay weld,WeldConnectionRule rule,WeldConnection pair)
        {
            var copy=KotNode.Core.Json.Copy(weld);
            Func<Guid,Guid> map=id=>id==pair.PrimaryId?rule.SourcePrimaryId:id==pair.SecondaryId?rule.SourceSecondaryId:id;
            Action<ViewAnchor> remap=null;remap=a=>{if(a==null)return;var id=map(a.InstanceId);if(id!=a.InstanceId){a.InstanceId=id;a.ArrayRuleId=Guid.Empty;}remap(a.Secondary);};
            copy.InstanceId=map(copy.InstanceId);foreach(var a in new AnnotationTemplate{Weld=copy}.Anchors())remap(a);
            copy.ConnectionId=Guid.Empty;copy.ConnectionRuleId=Guid.Empty;copy.ConnectionSlotKey=null;copy.DefinitionId=rule.DefinitionId;
            return copy;
        }
        static AnnotationRule Presentation(AssemblyViews.Entry owner,WeldConnectionRule rule,ViewWeldOverlay template)
            =>new AnnotationRule{Schema=2,OwnerViewId=owner.Data.Id,SourceInstanceId=rule.SourcePrimaryId,ConnectionRuleId=rule.Id,
                Scope=KotNode.Core.Json.Copy(rule.PrimaryScope),Template=new AnnotationTemplate{Weld=template}};
        static string PrototypeSlot(AssemblyMark mark,WeldConnectionRule rule)
        {
            if(rule.PrimaryScope.Kind==AnnotationScopeKind.Role)return "role";
            if(rule.PrimaryScope.Kind==AnnotationScopeKind.Instance)return "instance:"+rule.PrimaryScope.InstanceId.ToString("N");
            var owner=mark.PlacementRules.First(r=>r.Id==rule.PrimaryScope.ArrayRuleId);
            int index=ArrayAnchors.Cells(owner).IndexOf(rule.SourcePrimaryId),columns=ArrayAnchors.Columns(owner);
            var old=owner.DormantCells?.FirstOrDefault(c=>c.InstanceId==rule.SourcePrimaryId);
            return old==null?index%columns+":"+index/columns:old.Column+":"+old.Row;
        }
        static void ReplacePresentation(Document doc,Transaction tr,AssemblyMark mark,WeldContext.Source source,WeldConnectionRule rule,ViewWeldOverlay template,string slot)
        {
            var presentation=Presentation(source.Owner,rule,template);AnnotationRules.Validate(new[]{presentation},source.Owner.Data.Id);
            var oldReferences=new HashSet<Guid>{source.Weld.Id};
            if(source.Weld.GroupId!=Guid.Empty&&source.Owner.Data.Welds.Count(w=>w.Id==source.Weld.GroupId||w.GroupId==source.Weld.GroupId)==1)oldReferences.Add(source.Weld.GroupId);
            source.Owner.Data.Welds.RemoveAll(w=>w.Id==source.Weld.Id);
            source.Owner.Data.AnnotationRules.Add(presentation);
            // Preserve leader placement and semantic point; only its logical weld changes.
            var views=AssemblyViews.Find(doc.Database,tr,mark);
            views.RemoveAll(v=>v.Data.Id==source.Owner.Data.Id);views.Add(source.Owner);
            foreach(var view in views)
            {
                foreach(var leader in view.Data.Leaders??new List<ViewLeader>())
                {
                    if(leader.Target!=null&&oldReferences.Contains(leader.Target.WeldId))leader.Target=WeldConnections.BindAnchor(mark,rule.Id,slot,leader.Target);
                    if(leader.ExtraTargets!=null)for(int i=0;i<leader.ExtraTargets.Count;i++)
                        if(oldReferences.Contains(leader.ExtraTargets[i].WeldId))leader.ExtraTargets[i]=WeldConnections.BindAnchor(mark,rule.Id,slot,leader.ExtraTargets[i]);
                }
                AssemblyViews.Save(view.Reference,tr,view.Data);
            }
        }
        static void ValidateGraphicClearance(double value)
        {
            if(double.IsNaN(value)||double.IsInfinity(value)||value<0||value>10000)throw new InvalidOperationException("Отступ должен быть от 0 до 10000 мм.");
        }
        static void SetPresentationClearance(AssemblyViews.Entry owner,Guid ruleId,double gap)
        {
            ValidateGraphicClearance(gap);
            foreach(var presentation in owner.Data.AnnotationRules.Where(r=>r.ConnectionRuleId==ruleId&&AnnotationRules.IsModelPresentation(r)))
            {
                presentation.Template.Weld.ObstacleClearanceMm=gap;
                foreach(var member in AnnotationRules.Members(new[]{presentation}))
                {
                    member.Edits?.Fields?.RemoveAll(x=>x==nameof(ViewWeldOverlay.ObstacleClearanceMm));
                    if(member.Content?.Weld!=null)member.Content.Weld.ObstacleClearanceMm=gap;
                    if(member.Baseline?.Weld!=null)member.Baseline.Weld.ObstacleClearanceMm=gap;
                }
            }
        }
        static Dictionary<string,string> ModelVisibilityChoices()=>new Dictionary<string,string>{
            {"Auto","Автоматически (видимый / невидимый)"},{"Visible","Видимый"},{"Hidden","Невидимый"},
            {"Suppressed","Скрыть изображение"},{"VisibleOnly","Только видимые участки"}};

        static void AddVisibilityScope(Fields form,AssemblyMark mark,ViewWeldOverlay weld)
        {
            var root=mark.WeldConnectionRules?.FirstOrDefault(r=>r.Id==weld.ConnectionRuleId);
            var choices=new Dictionary<string,string>{{"single","Только выбранный шов"}};
            string initial="single";
            if(root!=null)
            {
                choices.Add("rule","Всё правило (включая будущие элементы)");initial="rule";
                if(mark.WeldConnectionRules.Count(r=>r.DefinitionId==root.DefinitionId)>1)
                {choices.Add("group","Вся группа на этом виде");initial="group";}
            }
            form.Choice("Применить видимость","visibilityScope",choices,initial);
        }

        static bool EditModelVisibilityFragment(Document doc,AssemblyMark mark,WeldContext.Source source)
        {
            var weld=source.Weld;
            var raw=ParametricViewDrawing.ComputeRawCurves(mark,source.Owner.Data)
                .Where(c=>c.InstanceId==weld.InstanceId&&c.SourceKey==weld.SourceKey).ToList();
            if(raw.Count==0)throw new InvalidOperationException("На этом виде нет продольной проекции шва.");
            string action,scope;ModelWeldVisibility mode;
            using(var form=new Fields("Видимость участка шва"))
            {
                form.Height=300;
                form.Choice("Действие","action",new Dictionary<string,string>{{"fragment","Указать две границы участка"},{"reset","Сбросить все ручные правки участков"}},"fragment");
                form.Choice("Видимость участка","mode",ModelVisibilityChoices(),"Suppressed");
                AddVisibilityScope(form,mark,weld);
                if(AcApp.ShowModalDialog(form)!=DialogResult.OK)return false;
                action=form.Get("action");scope=form.Get("visibilityScope");mode=(ModelWeldVisibility)Enum.Parse(typeof(ModelWeldVisibility),form.Get("mode"));
            }
            var targets=scope=="single"?null:AnnotationRules.ModelVisibilityTargets(mark,source.Owner.Data.AnnotationRules,weld.ConnectionRuleId,scope=="group");
            if(action=="reset")
            {
                if(targets==null){weld.ModelVisibilityFragments=null;WeldContext.Capture(source);}
                else AnnotationRules.SetModelVisibilityRange(targets,0,1,mode,true);
                return true;
            }
            var ed=doc.Editor;var inv=source.Owner.Reference.BlockTransform.Inverse();
            bool Pick(string prompt,out double parameter)
            {
                parameter=0;
                var point=ed.GetPoint(prompt);if(point.Status!=Autodesk.AutoCAD.EditorInput.PromptStatus.OK)return false;
                var p=point.Value.TransformBy(ed.CurrentUserCoordinateSystem).TransformBy(inv);
                double best=double.PositiveInfinity;
                foreach(var c in raw)
                {
                    double distance=ViewLineOverrides.DistanceToCurve(c,p.X,p.Y,out var t,out _,out _);
                    if(distance>=best)continue;
                    best=distance;parameter=c.SourceFrom+(c.SourceTo-c.SourceFrom)*t;
                }
                if(best>Tolerance())throw new InvalidOperationException("Укажите границу на исходной линии выбранного шва, в том числе скрытой.");
                return true;
            }
            if(!Pick("\nПервая граница участка на линии шва: ",out var a)||!Pick("\nВторая граница участка на линии шва: ",out var b))return false;
            if(targets==null){ViewWelds.SetVisibilityFragment(weld,a,b,mode);ViewWelds.Validate(weld);WeldContext.Capture(source);}
            else AnnotationRules.SetModelVisibilityRange(targets,a,b,mode);
            return true;
        }
        static ConnectionAction ManageConnection(Document doc,Transaction tr,AssemblyMark mark,WeldContext.Hit hit)
        {
            var source=hit.Source;var weld=source.Weld;
            var options=new Dictionary<string,string>{{"properties","Изменить свойства шва / изображения"}};
            if(weld.ConnectionRuleId==Guid.Empty){options.Add("repeat","Создать правило повторяемого соединения");if((mark.WeldConnectionRules?.Count??0)>0)options.Add("attach","Связать это изображение с существующим соединением");}
            else {options.Add("scope","Изменить область действия соединения");options.Add("reset","Сбросить правки и удаления изображений этого правила");}
            if(ModelWelds.IsModelSource(weld.SourceKey)&&weld.ConnectionRuleId!=Guid.Empty)
            {
                options.Add("clearance","Графический отступ от препятствий (всё правило на этом виде)");
                options.Add("visibilityFragment","Видимость отдельного участка шва");
            }
            string action;
            using(var form=new Fields("Сварной шов"))
            {
                form.Height=145;form.Choice("Действие","action",options,"properties");
                if(AcApp.ShowModalDialog(form)!=DialogResult.OK)return ConnectionAction.Cancelled;action=form.Get("action");
            }
            if(action=="properties")return ConnectionAction.Properties;
            if(action=="visibilityFragment")
            {
                if(!EditModelVisibilityFragment(doc,mark,source))return ConnectionAction.Cancelled;
                AssemblyViews.Save(source.Owner.Reference,tr,source.Owner.Data);
                return ConnectionAction.Completed;
            }
            if(action=="clearance")
            {
                var presentations=source.Owner.Data.AnnotationRules.Where(r=>r.ConnectionRuleId==weld.ConnectionRuleId&&ModelWelds.IsModelSource(r.Template?.Weld?.SourceKey)).ToList();
                if(presentations.Count==0)throw new InvalidOperationException("Не найден шаблон изображения шва.");
                double gap;
                using(var form=new Fields("Графический отступ шва"))
                {
                    form.Number("Отступ внутрь шва от препятствия, мм","gap",weld.ObstacleClearanceMm??0);
                    form.ReadOnlyText("Область","info","Все элементы этого правила на выбранном виде. Физическая длина и сечения не меняются.");
                    form.ValidateFields=()=>{double v=form.Value("gap");if(double.IsNaN(v)||double.IsInfinity(v)||v<0||v>10000)throw new InvalidOperationException("Отступ должен быть от 0 до 10000 мм.");};
                    if(AcApp.ShowModalDialog(form)!=DialogResult.OK)return ConnectionAction.Cancelled;gap=form.Value("gap");
                }
                SetPresentationClearance(source.Owner,weld.ConnectionRuleId,gap);
                AssemblyViews.Save(source.Owner.Reference,tr,source.Owner.Data);
                return ConnectionAction.Completed;
            }
            if(action=="scope")
            {
                var rule=mark.WeldConnectionRules.Single(r=>r.Id==weld.ConnectionRuleId);
                var input=new AnnotationRule{SourceInstanceId=rule.SourcePrimaryId,Scope=KotNode.Core.Json.Copy(rule.PrimaryScope)};
                if(!AnnotationCommands.ConfigureRuleScope(mark,input))return ConnectionAction.Cancelled;
                rule.PrimaryScope=input.Scope;return ConnectionAction.Completed;
            }
            if(action=="reset")
            {
                foreach(var view in AssemblyViews.Find(doc.Database,tr,mark))
                {
                    foreach(var rule in (view.Data.AnnotationRules??new List<AnnotationRule>()).Where(r=>r.ConnectionRuleId==weld.ConnectionRuleId))
                        foreach(var member in AnnotationRules.Members(new[]{rule})){member.Edits=new AnnotationMemberEdits();member.Suppressed=false;}
                    AssemblyViews.Save(view.Reference,tr,view.Data);
                }
                return ConnectionAction.Completed;
            }
            if(action=="attach")
            {
                WeldConnectionRule rule;WeldConnection pair;
                using(var form=new Fields("Существующее соединение"))
                {
                    var roots=mark.WeldConnectionRules.ToDictionary(r=>r.Id.ToString("D"),r=>PartLabel(mark,r.SourcePrimaryId)+" + "+PartLabel(mark,r.SourceSecondaryId));
                    form.Choice("Правило","rule",roots,roots.First().Key);
                    if(AcApp.ShowModalDialog(form)!=DialogResult.OK)return ConnectionAction.Cancelled;rule=mark.WeldConnectionRules.Single(r=>r.Id.ToString("D")==form.Get("rule"));
                }
                var candidates=WeldConnections.Resolve(mark,rule).Where(c=>c.State==AnnotationReferenceState.Active&&References(weld).All(id=>id==c.PrimaryId||id==c.SecondaryId)).ToList();
                if(candidates.Count==0)throw new InvalidOperationException("Кромки изображения не относятся к участникам выбранного соединения.");
                pair=candidates[0];
                if(candidates.Count>1)using(var form=new Fields("Место исходного изображения"))
                {
                    var choices=candidates.ToDictionary(c=>c.SlotKey,c=>c.SlotKey+": "+PartLabel(mark,c.PrimaryId));form.Choice("Место","slot",choices,choices.First().Key);
                    if(AcApp.ShowModalDialog(form)!=DialogResult.OK)return ConnectionAction.Cancelled;pair=candidates.Single(c=>c.SlotKey==form.Get("slot"));
                }
                ReplacePresentation(doc,tr,mark,source,rule,Canonical(weld,rule,pair),pair.SlotKey);return ConnectionAction.Completed;
            }
            var references=References(weld).Distinct().Where(id=>mark.Instances.Any(i=>i.Id==id)).ToList();
            Guid primary,secondary;bool paired;
            using(var form=new Fields("Участники сварного соединения"))
            {
                var first=references.ToDictionary(id=>id.ToString("D"),id=>PartLabel(mark,id));
                var second=mark.Instances.Where(i=>ArrayExclusions.IsActive(mark,i.Id)).ToDictionary(i=>i.Id.ToString("D"),i=>PartLabel(mark,i.Id));
                var defaultPrimary=references.FirstOrDefault(id=>ArrayAnchors.Owner(mark,id)!=null);if(defaultPrimary==Guid.Empty)defaultPrimary=weld.InstanceId;
                if(mark.Instances.Count<2)throw new InvalidOperationException("Для соединения нужны две детали.");
                var defaultSecond=references.FirstOrDefault(id=>id!=defaultPrimary);if(defaultSecond==Guid.Empty)defaultSecond=mark.Instances.First(i=>i.Id!=defaultPrimary).Id;
                form.Choice("Исходная повторяемая деталь","first",first,defaultPrimary.ToString("D"));
                form.Choice("Вторая деталь исходного соединения","second",second,defaultSecond.ToString("D"));
                form.Choice("Сопряжение","pair",new Dictionary<string,string>{{"fixed","Каждый элемент с одной общей деталью"},{"array","Соответствующие ячейки двух массивов"}},"fixed");
                form.ValidateFields=()=>{
                    var a=Guid.Parse(form.Get("first"));var b=Guid.Parse(form.Get("second"));
                    if(a==b)throw new InvalidOperationException("Укажите две разные детали.");
                    if(form.Get("pair")=="array"&&(ArrayAnchors.Owner(mark,a)==null||ArrayAnchors.Owner(mark,b)==null))throw new InvalidOperationException("Для соответствующих ячеек обе детали должны входить в массивы.");
                };
                if(AcApp.ShowModalDialog(form)!=DialogResult.OK)return ConnectionAction.Cancelled;
                primary=Guid.Parse(form.Get("first"));secondary=Guid.Parse(form.Get("second"));paired=form.Get("pair")=="array";
            }
            if(References(weld).Any(id=>id!=primary&&id!=secondary))throw new InvalidOperationException("Изображение содержит привязки более чем к двум деталям. Создайте отдельное правило для каждой пары.");
            var scope=new AnnotationRule{SourceInstanceId=primary,Scope=new AnnotationScope{InstanceId=primary}};
            if(!AnnotationCommands.ConfigureRuleScope(mark,scope))return ConnectionAction.Cancelled;
            var connectionRule=new WeldConnectionRule{SourcePrimaryId=primary,SourceSecondaryId=secondary,DefinitionId=weld.DefinitionId,
                PrimaryScope=scope.Scope,PartnerKind=paired?WeldPartnerKind.CorrespondingArrayCell:WeldPartnerKind.FixedInstance,
                FixedSecondaryId=secondary,SecondaryArrayId=paired?ArrayAnchors.Owner(mark,secondary).Id:Guid.Empty};
            if(mark.WeldConnectionRules==null)mark.WeldConnectionRules=new List<WeldConnectionRule>();
            mark.Schema=Math.Max(mark.Schema,31);mark.WeldConnectionRules.Add(connectionRule);WeldConnections.Validate(mark);
            ReplacePresentation(doc,tr,mark,source,connectionRule,KotNode.Core.Json.Copy(weld),PrototypeSlot(mark,connectionRule));
            return ConnectionAction.Completed;
        }
    }
}
