using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Runtime;
using KotNode.Core;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
namespace KotNode.AutoCAD
{
    public sealed partial class AnnotationCommands
    {
        static string RuleLabel(AnnotationTemplate t)=>t.Dimension!=null?"Размер":t.Leader!=null?"Выноска":t.Axis!=null?"Оси":t.Break!=null?"Обрыв":t.Callout!=null?"Обозначение разреза":t.Line!=null?"Правка линии":"Изображение шва";
        static string AreaLabel(AnnotationScopeKind kind)=>kind==AnnotationScopeKind.Instance?"Экземпляр":kind==AnnotationScopeKind.Array?"Массив":kind==AnnotationScopeKind.Role?"Роль":"Выбранные ячейки";
        static string StateLabel(AnnotationReferenceState state)=>state==AnnotationReferenceState.Active?"Активно":state==AnnotationReferenceState.Dormant?"Неактивно":"ПОТЕРЯНО";
        [CommandMethod("NAANNOLINKS",CommandFlags.Modal)]
        public void RepairLinks()=>RunSafe("NAANNOLINKS",doc=>{
            Guid viewId;string action;
            using(var tr=doc.Database.TransactionManager.StartTransaction())
            {
                var mark=AssemblyDrawing.Load(doc.Database,tr);
                if(mark==null)throw new InvalidOperationException("Создайте узел.");
                var views=AssemblyViews.Find(doc.Database,tr,mark).Where(e=>!e.Data.ManualSnapshot&&!string.IsNullOrEmpty(e.Data.GeneratedChildHandle)).ToList();
                if(views.Count==0)throw new InvalidOperationException("Нет параметрических видов нового формата. Для прежних видов выполните NAMIGRATEVIEW с резервной копией.");
                using(var f=new Fields("Оформление и привязки"))
                {
                    f.Height=260;
                    f.Choice("Вид (доступен и без видимой геометрии)","view",views.ToDictionary(e=>e.Data.Id.ToString(),e=>e.Data.Name+" ["+e.Data.Id.ToString("N").Substring(0,6)+"]"),views[0].Data.Id.ToString());
                    f.Choice("Раздел","mode",new Dictionary<string,string>{{"rules","Правила: состояния, места, свойства, удаление"},{"links","Точки привязок и создание правила"},{"connections","Логические сварные соединения узла"},{"composition","Состав вида"},{"plane","Восстановить привязку плоскости вида"}},"rules");
                    if(AcApp.ShowModalDialog(f)!=DialogResult.OK)return;viewId=Guid.Parse(f.Get("view"));action=f.Get("mode");
                }
            }
            if(action=="links"){RepairAnchorLinks(doc,viewId);return;}
            var dirty=new List<Guid>();
            using(var tr=doc.Database.TransactionManager.StartTransaction())
            {
                var mark=AssemblyDrawing.Load(doc.Database,tr);var entries=AssemblyViews.Find(doc.Database,tr,mark);
                var entry=entries.Single(e=>e.Data.Id==viewId);var data=entry.Data;
                // Preserve grip edits before changing templates or member inheritance.
                var affected=(action=="connections"?entries.Where(e=>!e.Data.ManualSnapshot&&e.Data.ParametricPrototype):new[]{entry}).ToList();
                CaptureRuleOffsets(doc.Database,tr,affected);
                bool changed=action=="composition"?EditComposition(mark,data):action=="plane"?RepairPlane(mark,data):action=="connections"?EditLogicalConnections(mark,entries):EditRuleList(doc,mark,entry);
                if(!changed)return;
                foreach(var e in action=="connections"?entries:affected)
                {
                    if(e.Data.ManualSnapshot||string.IsNullOrEmpty(e.Data.GeneratedChildHandle)){AssemblyViews.Save(e.Reference,tr,e.Data);continue;}
                    // Persist repairable metadata even while a view has a broken plane.
                    // A failed graphic rebuild must remain visibly stale, never up to date.
                    e.Data.SourceHash="";AssemblyViews.Save(e.Reference,tr,e.Data);dirty.Add(e.Data.Id);
                }
                AssemblyDrawing.Save(doc.Database,tr,mark);tr.Commit();
            }
            foreach(var error in RebuildRuleEdits(doc.Database,dirty))doc.Editor.WriteMessage("\nПравки сохранены. "+error);
            doc.Editor.Regen();AssemblyCommands.RefreshPalette(doc);
        });
        internal static void CaptureRuleOffsets(Database db,Transaction tr,IEnumerable<AssemblyViews.Entry> entries)
        {ViewAnnotationDrawing.CaptureOffsets(db,tr,entries);}
        internal static List<string> RebuildRuleEdits(Database db,IEnumerable<Guid> viewIds)
        {
            var errors=new List<string>();
            foreach(var id in viewIds.Distinct())
            {
                string name=id.ToString("N").Substring(0,6);
                try
                {
                    using(var tr=db.TransactionManager.StartTransaction())
                    {
                        var mark=AssemblyDrawing.Load(db,tr);
                        var entry=AssemblyViews.Find(db,tr,mark).Single(e=>e.Data.Id==id);name=entry.Data.Name;
                        var refs=AssemblyDrawing.Synchronize(db,tr,mark);
                        // All native edits were captured before resetting inherited properties.
                        AssemblyViews.Rebuild(db,tr,mark,refs,entry,false);AssemblyDrawing.Save(db,tr,mark);tr.Commit();
                    }
                }
                catch(System.Exception ex)
                {
                    var log=Diagnostics.Write(ex);
                    errors.Add("Вид «"+name+"» не обновлён: "+ex.Message+". Исправьте его плоскость/состав и выполните NAUPDATEVIEWS. Журнал: "+log);
                }
            }
            return errors;
        }
        static bool EditRuleList(Document doc,AssemblyMark mark,AssemblyViews.Entry entry)
        {
            var data=entry.Data;var rules=data.AnnotationRules??new List<AnnotationRule>();
            if(rules.Count==0){doc.Editor.WriteMessage("\nНет правил. Раздел «Точки привязок» создаёт правило из существующего оформления; NALINEEDIT задаёт область линий.");return false;}
            var omitted=AnnotationViewContext.OmittedInstances(mark,data.IncludedPartIds);
            List<ParametricProjection.Curve2> raw=null;string geometryError=null;
            try{raw=ParametricViewDrawing.ComputeRawCurves(mark,data);}catch(System.Exception ex){geometryError=ex.Message;}
            var expanded=AnnotationRules.Expand(mark,data.Id,rules,false);
            var welds=new List<ViewWeldOverlay>();var patches=new List<WeldCutPatch>();
            try
            {
                welds=WeldContext.Effective(mark,WeldContext.Sources(doc.Database,doc.Database.TransactionManager.TopTransaction,mark,entry));
                if(raw!=null)patches=WeldContext.Patches(mark,data,raw,welds);
            }
            catch(System.Exception ex){geometryError=ex.Message;raw=null;}
            var matches=new List<bool>();var lines=expanded.Lines.Concat(data.LineOverrides??new List<ViewLineOverride>()).ToList();
            if(raw!=null)ViewLineOverrides.Apply(raw,lines,true,out _,mark,omitted,matches);
            var matchedLines=new HashSet<Guid>(lines.Take(expanded.Lines.Count).Where((l,i)=>i<matches.Count&&matches[i]).Select(l=>l.BatchId));
            Func<AnnotationTemplate,bool> valid=t=>{
                if(t.Line!=null)return matchedLines.Contains(t.Line.BatchId);
                if(t.Dimension!=null){ViewAnnotations.ResolveDimensions(new[]{t.Dimension},raw,welds,data.AnnotationScale,out var lost,patches,mark,omitted);return lost==0;}
                if(t.Leader!=null){ViewAnnotations.ResolveLeaders(new[]{t.Leader},mark,raw,welds,data.AnnotationScale,out var lost,patches,omitted);return lost==0;}
                if(t.Weld!=null){if(t.Weld.SectionOnly){WeldSections.BuildLocal(raw,new[]{t.Weld},out var lost,mark,omitted);return lost==0;}ViewWelds.Build(raw,new[]{t.Weld},data.AnnotationScale,out var missing,mark,omitted);return missing==0;}
                if(t.Break!=null)return ViewBreaks.Build(t.Break,raw,mark,omitted).Count>0;
                if(t.Callout!=null){ViewAnnotations.BuildSectionCallouts(new[]{t.Callout},raw,null,data.AnnotationScale,out var lost,mark,omitted);return lost==0;}
                return t.Anchors().All(a=>ViewAnnotations.ResolveAnchor(a,raw,welds,data.AnnotationScale,out _,patches,mark,omitted)!=null);
            };
            var diagnostics=rules.ToDictionary(r=>r.Id,r=>AnnotationRuleDiagnostics.Inspect(mark,r,omitted,raw==null?null:valid,welds));
            string selected,action;
            using(var f=new Fields("Правила оформления вида «"+data.Name+"»"))
            {
                f.Choice("Правило","rule",rules.ToDictionary(r=>r.Id.ToString(),r=>RuleLabel(r.Template)+" / "+AreaLabel(r.Scope.Kind)+" ["+r.Id.ToString("N").Substring(0,6)+"]"),rules[0].Id.ToString());
                f.ReadOnlyText("Состояние и причина","info","");
                Action update=()=>{var rows=diagnostics[Guid.Parse(f.Get("rule"))];f.Set("info",(geometryError==null?"":"Геометрия вида не проверена: "+geometryError+Environment.NewLine)+string.Join(Environment.NewLine,rows.GroupBy(r=>StateLabel(r.State)+": "+r.Reason).Select(g=>g.Key+" — "+g.Count())));};
                f.Changed("rule",update);update();
                f.Choice("Действие","action",new Dictionary<string,string>{{"inspect","Просмотреть места и причины"},{"scope","Изменить область правила"},{"template","Изменить общий шаблон"},{"source","Заменить исходную деталь, сохранив правки"},{"member","Отключить / восстановить одно изображение"},{"reset","Сбросить индивидуальные правки одного места"},{"bindings","Сбросить только привязки одного места"},{"delete","Удалить только это правило на этом виде"},{"batch","Удалить группу правил линий этой команды на этом виде"}},"inspect");
                if(AcApp.ShowModalDialog(f)!=DialogResult.OK)return false;selected=f.Get("rule");action=f.Get("action");
            }
            var rule=rules.Single(r=>r.Id==Guid.Parse(selected));
            if(action=="scope")
            {if(rule.Template.Weld!=null)throw new InvalidOperationException("Область изображений задаётся логическим соединением. Откройте раздел соединений.");return ConfigureRuleScope(mark,rule);}
            if(action=="template")return EditRuleTemplate(rule);
            if(action=="source")
            {
                if(rule.Template.Weld!=null)throw new InvalidOperationException("Смена участников соединения требует выбора его кромок в NAWELDEDIT.");
                using(var f=new Fields("Исходная деталь правила"))
                {
                    var active=mark.Instances.Where(i=>ArrayExclusions.IsActive(mark,i.Id)).ToList();
                    f.Choice("Новая деталь","source",active.ToDictionary(i=>i.Id.ToString(),i=>mark.Parts.Single(p=>p.Id==i.PartId).Name+" ["+i.Id.ToString("N").Substring(0,6)+"]"),rule.SourceInstanceId.ToString());
                    if(AcApp.ShowModalDialog(f)!=DialogResult.OK)return false;AnnotationRuleDiagnostics.ReplaceSource(mark,rule,Guid.Parse(f.Get("source")));return true;
                }
            }
            if(action=="delete"){data.AnnotationRules.Remove(rule);return true;}
            if(action=="batch")
            {if(rule.Template.Line==null)throw new InvalidOperationException("Группы сварных швов удаляются через NAWELDDELETEGROUP.");var batch=rule.Template.Line.BatchId;data.AnnotationRules.RemoveAll(r=>r.Template.Line!=null&&(r.Id==rule.Id||batch!=Guid.Empty&&r.Template.Line.BatchId==batch));return true;}
            var rowsForRule=diagnostics[rule.Id];
            using(var f=new Fields("Места правила — "+action))
            {
                f.Choice("Место (индексы с нуля)","slot",rowsForRule.ToDictionary(r=>r.Slot,r=>r.Slot+" — "+StateLabel(r.State)+": "+r.Reason),rowsForRule[0].Slot);
                f.ReadOnlyText("Индивидуальные правки","edits","");
                Action update=()=>{AnnotationRuleMember m=null;rule.Members?.TryGetValue(f.Get("slot"),out m);f.Set("edits",m==null?"Нет индивидуальных правок":string.Join(", ",m.Edits?.Fields??new List<string>()));};f.Changed("slot",update);update();
                if(action=="member")f.Choice("Изображение","state",new Dictionary<string,string>{{"off","Отключить только это место"},{"on","Восстановить только это место"}},"off");
                if(AcApp.ShowModalDialog(f)!=DialogResult.OK)return false;
                if(action=="inspect")return false;
                var slot=f.Get("slot");if(action=="member")AnnotationRuleDiagnostics.Suppress(rule,slot,f.Get("state")=="off");else AnnotationRuleDiagnostics.Reset(rule,slot,action=="bindings");
                return true;
            }
        }
        static bool EditComposition(AssemblyMark mark,AssemblyViews.ViewData data)
        {
            using(var f=new Fields("Состав вида «"+data.Name+"»"))
            {
                foreach(var p in mark.Parts)f.Check(p.Name,p.Id.ToString(),data.IncludedPartIds==null||data.IncludedPartIds.Contains(p.Id));
                f.ValidateFields=()=>{if(!mark.Parts.Any(p=>f.Checked(p.Id.ToString())))throw new InvalidOperationException("Выберите хотя бы одну деталь.");};
                if(AcApp.ShowModalDialog(f)!=DialogResult.OK)return false;
                var included=mark.Parts.Where(p=>f.Checked(p.Id.ToString())).Select(p=>p.Id).ToList();data.IncludedPartIds=included.Count==mark.Parts.Count?null:included;return true;
            }
        }
        static bool RepairPlane(AssemblyMark mark,AssemblyViews.ViewData data)
        {
            RigidPlacement frame;try{frame=AssemblyViews.ResolveFrame(mark,data);}catch{frame=data.Frame;}
            if(frame==null)throw new InvalidOperationException("Не сохранена плоскость вида. Задайте её через NAEDITVIEW.");
            using(var f=new Fields("Привязка плоскости — положение сохраняется"))
            {
                var choices=new Dictionary<string,string>{{"none","Снять привязку: сохранить текущую плоскость"}};
                foreach(var i in mark.Instances.Where(i=>ArrayExclusions.IsActive(mark,i.Id)))choices.Add(i.Id.ToString(),mark.Parts.Single(p=>p.Id==i.PartId).Name+" ["+i.Id.ToString("N").Substring(0,6)+"]");
                f.Choice("Привязать к","anchor",choices,"none");if(AcApp.ShowModalDialog(f)!=DialogResult.OK)return false;
                data.Frame=frame;
                if(f.Get("anchor")=="none"){data.FrameAnchorId=null;data.RelativeFrame=null;}
                else {var id=Guid.Parse(f.Get("anchor"));data.FrameAnchorId=id;data.RelativeFrame=frame.RelativeTo(mark.Instances.Single(i=>i.Id==id).Placement);}
                return true;
            }
        }
        static bool EditLogicalConnections(AssemblyMark mark,List<AssemblyViews.Entry> entries)
        {
            var roots=mark.WeldConnectionRules??new List<WeldConnectionRule>();if(roots.Count==0)throw new InvalidOperationException("Нет правил сварных соединений.");
            using(var f=new Fields("Соединения узла — независимо от наличия изображений"))
            {
                f.Choice("Соединение","root",roots.ToDictionary(r=>r.Id.ToString(),r=>r.Id.ToString("N").Substring(0,6)+" / "+AreaLabel(r.PrimaryScope.Kind)+" / пар: "+WeldConnections.Resolve(mark,r).Count()),roots[0].Id.ToString());
                f.Choice("Действие","action",new Dictionary<string,string>{{"scope","Изменить область соединения и всех его изображений"},{"restore","Восстановить все отключённые пары соединения"},{"slot","Отключить / восстановить одну логическую пару"},{"participants","Заменить участников, сохранив изображения и правки"},{"delete","Удалить соединение, его изображения и выноски на всех видах"}},"scope");
                if(AcApp.ShowModalDialog(f)!=DialogResult.OK)return false;var root=roots.Single(r=>r.Id==Guid.Parse(f.Get("root")));
                if(f.Get("action")=="restore"){root.SuppressedSlots=new List<string>();return true;}
                if(f.Get("action")=="slot")
                {
                    var pairs=WeldConnections.Resolve(mark,root);if(pairs.Count==0)throw new InvalidOperationException("У соединения нет доступных мест. Восстановите область действия.");
                    using(var cell=new Fields("Логическая пара — все её изображения и обозначения"))
                    {
                        cell.Choice("Место (индексы с нуля)","slot",pairs.ToDictionary(p=>p.SlotKey,p=>p.SlotKey+" — "+StateLabel(p.State)),pairs[0].SlotKey);
                        cell.Choice("Действие","state",new Dictionary<string,string>{{"off","Отключить пару на всех видах"},{"on","Восстановить пару на всех видах"}},"off");
                        if(AcApp.ShowModalDialog(cell)!=DialogResult.OK)return false;
                        string key=cell.Get("slot");if(root.SuppressedSlots==null)root.SuppressedSlots=new List<string>();root.SuppressedSlots.Remove(key);if(cell.Get("state")=="off")root.SuppressedSlots.Add(key);return true;
                    }
                }
                if(f.Get("action")=="participants")
                {
                    using(var parts=new Fields("Участники соединения — ID соединения и ручные правки сохраняются"))
                    {
                        var choices=mark.Instances.Where(i=>ArrayExclusions.IsActive(mark,i.Id)).ToDictionary(i=>i.Id.ToString(),i=>mark.Parts.Single(p=>p.Id==i.PartId).Name+" ["+i.Id.ToString("N").Substring(0,6)+"]");
                        parts.Choice("Первый участник","first",choices,root.SourcePrimaryId.ToString());parts.Choice("Второй участник","second",choices,root.SourceSecondaryId.ToString());
                        if(AcApp.ShowModalDialog(parts)!=DialogResult.OK)return false;
                        AnnotationRuleDiagnostics.ReplaceParticipants(mark,root,Guid.Parse(parts.Get("first")),Guid.Parse(parts.Get("second")),
                            entries.SelectMany(e=>e.Data.AnnotationRules??new List<AnnotationRule>()),entries.SelectMany(e=>ParametricViewDrawing.Anchors(e.Data)));return true;
                    }
                }
                if(f.Get("action")=="delete")
                {
                    foreach(var e in entries)
                    {
                        e.Data.AnnotationRules?.RemoveAll(r=>r.ConnectionRuleId==root.Id);
                        e.Data.Welds?.RemoveAll(w=>w.ConnectionRuleId==root.Id);
                        foreach(var l in e.Data.Leaders??new List<ViewLeader>())
                        {
                            l.ExtraTargets?.RemoveAll(a=>a.WeldConnectionRuleId==root.Id);
                            if(l.Target?.WeldConnectionRuleId==root.Id&&l.TargetConnectionRuleId==Guid.Empty&&(l.ExtraTargets?.Count??0)>0)
                            {l.Target=l.ExtraTargets[0];l.ExtraTargets.RemoveAt(0);}
                        }
                        e.Data.Leaders?.RemoveAll(l=>l.TargetConnectionRuleId==root.Id||l.Target?.WeldConnectionRuleId==root.Id);
                        // Rules referring to the deleted connection also belong to this explicit removal.
                        e.Data.AnnotationRules?.RemoveAll(r=>r.Template.Anchors().Any(a=>a?.WeldConnectionRuleId==root.Id));
                    }
                    roots.Remove(root);return true;
                }
                var proxy=new AnnotationRule{SourceInstanceId=root.SourcePrimaryId,Scope=KotNode.Core.Json.Copy(root.PrimaryScope)};
                if(!ConfigureRuleScope(mark,proxy))return false;root.PrimaryScope=proxy.Scope;
                foreach(var rule in entries.SelectMany(e=>e.Data.AnnotationRules??new List<AnnotationRule>()).Where(r=>r.ConnectionRuleId==root.Id))rule.Scope=KotNode.Core.Json.Copy(root.PrimaryScope);
                return true;
            }
        }
    }
}
