using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using KotNode.Core;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;

namespace KotNode.AutoCAD
{
    public sealed partial class AnnotationCommands
    {
        static Dictionary<string,string> Roles()=>new Dictionary<string,string>{{"Cell","Фиксированный индекс"},{"First","Первый"},{"Last","Последний"},{"Middle","Средний (при чётном — первый из двух)"}};
        static bool ChooseArrayRole(ViewSnapContext view,AnchorSnap snap)
        {
            var rule=ArrayAnchors.Owner(view.Mark,snap.Anchor.InstanceId);if(rule==null)return true;
            int index=ArrayAnchors.Cells(rule).IndexOf(snap.Anchor.InstanceId),columns=ArrayAnchors.Columns(rule);
            using(var form=new Fields("Привязка к элементу массива"))
            {
                form.Choice("Привязать к","mode",new Dictionary<string,string>{{"instance","Конкретному экземпляру"},{"array","Роли / ячейке массива"}},"instance");
                form.Choice("Столбец / элемент","column",Roles(),"Cell");form.Number("Индекс столбца (с 1)","x",index%columns+1);
                bool grid=rule.Kind==PlacementRuleKind.RectangularArray;
                form.Height=grid?270:215;
                if(grid){form.Choice("Ряд","row",Roles(),"Cell");form.Number("Индекс ряда (с 1)","y",index/columns+1);}
                Action enabled=()=>{
                    bool array=form.Get("mode")=="array";form.EnabledField("column",array);form.EnabledField("x",array&&form.Get("column")=="Cell");
                    if(grid){form.EnabledField("row",array);form.EnabledField("y",array&&form.Get("row")=="Cell");}
                };
                form.Changed("mode",enabled);form.Changed("column",enabled);if(grid)form.Changed("row",enabled);enabled();
                form.ValidateFields=()=>{
                    if(form.Get("mode")!="array")return;
                    foreach(var key in grid?new[]{"x","y"}:new[]{"x"})
                    {double value=form.Value(key);if(value<1||value>200||value!=Math.Round(value))throw new InvalidOperationException("Индекс должен быть целым числом от 1 до 200.");}
                };
                if(AcApp.ShowModalDialog(form)!=DialogResult.OK)return false;
                if(form.Get("mode")=="instance")return true;
                var anchor=ArrayAnchors.Bind(snap.Anchor,rule,(ArrayAnchorRole)Enum.Parse(typeof(ArrayAnchorRole),form.Get("column")),
                    grid?(ArrayAnchorRole)Enum.Parse(typeof(ArrayAnchorRole),form.Get("row")):ArrayAnchorRole.First,(int)form.Value("x")-1,grid?(int)form.Value("y")-1:0);
                var point=ViewAnnotations.ResolveAnchor(anchor,view.RawCurves,null,view.AnnotationScale,out _,null,view.Mark);
                if(point==null)throw new InvalidOperationException("Выбранная ячейка отсутствует на этом виде. Укажите существующий ряд/столбец.");
                snap.Anchor=anchor;snap.Point=point;return true;
            }
        }
        sealed class AnnotationLink
        {
            internal Guid OwnerId;internal string Label;internal ViewAnchor Anchor;internal AnnotationRule Rule;
            internal Action<ViewAnchor> Set;internal Action Remove;
        }
        static List<AnnotationLink> Links(AssemblyViews.ViewData data)
        {
            var links=new List<AnnotationLink>();
            Action<Guid,string,ViewAnchor,Action<ViewAnchor>,Action> add=(id,label,anchor,set,remove)=>links.Add(new AnnotationLink{OwnerId=id,Label=label+" ["+id.ToString("N").Substring(0,6)+"]",Anchor=anchor,Set=set,Remove=remove});
            foreach(var d in data.Dimensions??new List<ViewDimension>())
            {
                if(d.Chain!=null)
                {
                    add(d.Id,"Цепочка, шаблон точки массива",d.AnchorA,a=>d.AnchorA=a,()=>data.Dimensions.Remove(d));
                    if(d.Chain.Start!=null)add(d.Id,"Цепочка, первая кромка",d.Chain.Start,a=>d.Chain.Start=a,()=>data.Dimensions.Remove(d));
                    if(d.Chain.End!=null)add(d.Id,"Цепочка, вторая кромка",d.Chain.End,a=>d.Chain.End=a,()=>data.Dimensions.Remove(d));
                    continue;
                }
                if(d.Kind==ViewDimensionKind.Angular&&!d.AngularByLines)add(d.Id,"Угол, вершина",d.Vertex,a=>d.Vertex=a,()=>data.Dimensions.Remove(d));
                add(d.Id,"Размер "+d.Kind+", точка 1",d.AnchorA,a=>d.AnchorA=a,()=>data.Dimensions.Remove(d));
                if(d.Kind!=ViewDimensionKind.Diameter&&d.Kind!=ViewDimensionKind.Radius)add(d.Id,"Размер "+d.Kind+", точка 2",d.AnchorB,a=>d.AnchorB=a,()=>data.Dimensions.Remove(d));
            }
            foreach(var item in data.Breaks??new List<ViewBreak>())
            {
                add(item.Id,"Обрыв, начало",item.A,a=>item.A=a,()=>data.Breaks.Remove(item));
                add(item.Id,"Обрыв, конец",item.B,a=>item.B=a,()=>data.Breaks.Remove(item));
            }
            foreach(var weld in data.Welds??new List<ViewWeldOverlay>())
            {
                if(weld.StartBoundary!=null)add(weld.Id,weld.ReverseBoundaryLabels?"Шов, ограничивающая кромка конца":"Шов, ограничивающая кромка начала",weld.StartBoundary.Edge,a=>weld.StartBoundary.Edge=a,()=>data.Welds.Remove(weld));
                if(weld.EndBoundary!=null)add(weld.Id,(weld.ReverseBoundaryLabels?"Шов, ограничивающая кромка начала":"Шов, ограничивающая кромка конца"),weld.EndBoundary.Edge,a=>weld.EndBoundary.Edge=a,()=>data.Welds.Remove(weld));
            }
            foreach(var l in data.Leaders??new List<ViewLeader>())
            {
                add(l.Id,"Выноска "+l.Kind,l.Target,a=>l.Target=a,()=>data.Leaders.Remove(l));
                foreach(var target in (l.ExtraTargets??new List<ViewAnchor>()).ToList())
                {
                    var old=target;
                    add(l.Id,"Гребёнка, ответвление "+(l.ExtraTargets.IndexOf(old)+2),old,a=>l.ExtraTargets[l.ExtraTargets.IndexOf(old)]=a,()=>l.ExtraTargets.Remove(old));
                }
            }
            foreach(var a in data.Axes??new List<ViewAxisMark>())add(a.Id,"Ось",a.Center,p=>a.Center=p,()=>data.Axes.Remove(a));
            foreach(var c in data.SectionCallouts??new List<ViewSectionCallout>())
            {
                add(c.Id,"Обозначение разреза, начало",c.Start,a=>c.Start=a,()=>data.SectionCallouts.Remove(c));
                add(c.Id,"Обозначение разреза, конец",c.End,a=>c.End=a,()=>data.SectionCallouts.Remove(c));
            }
            foreach(var rule in data.AnnotationRules??new List<AnnotationRule>())
            {
                var t=rule.Template;
                var payload=new AssemblyViews.ViewData{
                    Dimensions=t.Dimension==null?new List<ViewDimension>():new List<ViewDimension>{t.Dimension},
                    Leaders=t.Leader==null?new List<ViewLeader>():new List<ViewLeader>{t.Leader},
                    Axes=t.Axis==null?new List<ViewAxisMark>():new List<ViewAxisMark>{t.Axis},
                    Breaks=t.Break==null?new List<ViewBreak>():new List<ViewBreak>{t.Break},
                    Welds=t.Weld==null?new List<ViewWeldOverlay>():new List<ViewWeldOverlay>{t.Weld},
                    SectionCallouts=t.Callout==null?new List<ViewSectionCallout>():new List<ViewSectionCallout>{t.Callout}};
                foreach(var link in Links(payload))
                {link.Rule=rule;link.OwnerId=rule.Id;link.Label="Правило "+rule.Scope.Kind+": "+link.Label;link.Remove=()=>data.AnnotationRules.Remove(rule);links.Add(link);}
            }
            return links;
        }
        static void RepairAnchorLinks(Document doc,Guid viewId)
        {
            var views=PrepareViews(doc);
            using(var tr=doc.Database.TransactionManager.StartTransaction())
            {
                var mark=AssemblyDrawing.Load(doc.Database,tr);var refs=AssemblyDrawing.Synchronize(doc.Database,tr,mark);
                var entry=AssemblyViews.Find(doc.Database,tr,mark).SingleOrDefault(e=>e.Data.Id==viewId);
                if(entry==null)throw new InvalidOperationException("Выберите блок параметрического вида активного узла.");
                var view=views.Single(v=>v.ViewId==entry.Data.Id);var links=Links(entry.Data);
                if(links.Count==0){doc.Editor.WriteMessage("\nУ этого вида нет оформления с привязками.");return;}
                ViewAnnotationDrawing.CaptureOffsets(doc.Database,tr,entry);
                var welds=WeldContext.Effective(mark,WeldContext.Sources(doc.Database,tr,mark,entry));var patches=WeldContext.Patches(mark,entry.Data,view.RawCurves,welds);
                var options=new Dictionary<string,string>();int missing=0,inactive=0;var lifecycle=new AnnotationLifecycle(mark,welds,AnnotationViewContext.OmittedInstances(mark,entry.Data.IncludedPartIds));
                for(int i=0;i<links.Count;i++)
                {
                    var shown=links[i].Anchor;bool? dormantRule=null;
                    if(links[i].Rule!=null)
                    {
                        var rule=links[i].Rule;
                        var preview=AnnotationRules.Expand(mark,entry.Data.Id,new[]{rule},false);
                        int index=rule.Template.Anchors().ToList().FindIndex(a=>ReferenceEquals(a,shown));
                        if(preview.Contents.Count>0&&index>=0)shown=preview.Contents[0].Anchors().ElementAt(index);
                        else dormantRule=preview.LostRules==0;
                    }
                    var point=dormantRule.HasValue?null:ViewAnnotations.ResolveAnchor(shown,view.RawCurves,welds,view.AnnotationScale,out _,patches,mark);
                    bool dormant=dormantRule??lifecycle.Anchor(shown)==AnnotationReferenceState.Dormant;
                    bool lost=point==null&&!dormant;if(lost)missing++;if(dormant)inactive++;
                    options.Add(i.ToString(),(dormant?"Неактивна — ":lost?"ПОТЕРЯНА — ":"Связана — ")+links[i].Label+(links[i].Anchor?.ArrayRuleId!=Guid.Empty?" (массив)":""));
                }
                int chosen=0;string action;
                using(var form=new Fields("Привязки — потеряно: "+missing+", неактивно: "+inactive))
                {
                    form.Choice("Элемент","link",options,options.FirstOrDefault(p=>p.Value.StartsWith("ПОТЕРЯНА")).Key??"0");
                    form.Choice("Действие","action",new Dictionary<string,string>{{"rebind","Перепривязать выбранную точку"},{"scope","Область действия: экземпляр / массив / роль / ячейки"},{"template","Изменить общие свойства правила"},{"resetRule","Сбросить все индивидуальные правки и удаления правила"},{"delete","Удалить выбранное оформление / правило целиком"}},"rebind");
                    if(AcApp.ShowModalDialog(form)!=DialogResult.OK)return;chosen=int.Parse(form.Get("link"));action=form.Get("action");
                }
                var link=links[chosen];
                if(action=="delete")link.Remove();
                else if(action=="scope"){if(!CreateOrConfigureRule(mark,entry.Data,link))return;}
                else if(action=="template")
                {if(link.Rule==null)throw new InvalidOperationException("Сначала задайте область действия и создайте правило.");if(!EditRuleTemplate(link.Rule))return;}
                else if(action=="resetRule")
                {
                    if(link.Rule==null)throw new InvalidOperationException("Выберите правило оформления.");
                    foreach(var member in (link.Rule.Members??new Dictionary<string,AnnotationRuleMember>()).Values)
                    {member.Edits=new AnnotationMemberEdits();member.Suppressed=false;}
                }
                else
                {
                    bool circle=link.Rule?.Template.Axis!=null||link.Rule?.Template.Dimension?.Kind==ViewDimensionKind.Diameter||link.Rule?.Template.Dimension?.Kind==ViewDimensionKind.Radius||entry.Data.Dimensions.Any(d=>d.Id==link.OwnerId&&(d.Kind==ViewDimensionKind.Diameter||d.Kind==ViewDimensionKind.Radius))||entry.Data.Axes.Any(a=>a.Id==link.OwnerId);
                    AnchorSnap snap;
                    bool lines=link.Rule?.Template.Dimension?.AngularByLines==true||entry.Data.Dimensions.Any(d=>d.Id==link.OwnerId&&d.AngularByLines);
                    if(lines)
                    {
                        if(!PickAngularEdge(doc.Editor,views,"Новая прямая кромка угла: ",ref view,out snap))return;
                    }
                    else if(link.Anchor?.Kind==ViewAnchorKind.WeldMidpoint||link.Anchor?.WeldConnectionRuleId!=Guid.Empty&&link.Anchor!=null)
                    {
                        if(!PickCombWeld(doc,views,ref view,out var anchor,out _))return;
                        snap=new AnchorSnap{Anchor=anchor};
                    }
                    else
                    {
                        if(!PickAnchor(doc.Editor,views,"Укажите новую привязку на этом виде: ",circle,ref view,out snap,circle))return;
                        snap.Anchor.WeldId=link.Anchor?.WeldId??Guid.Empty;
                        if(link.Anchor!=null&&link.Anchor.WeldConnectionRuleId!=Guid.Empty)snap.Anchor=WeldConnections.BindAnchor(mark,link.Anchor.WeldConnectionRuleId,link.Anchor.WeldConnectionSlot,snap.Anchor);
                    }
                    var connectionComb=entry.Data.Leaders.FirstOrDefault(l=>l.Id==link.OwnerId&&l.TargetConnectionRuleId!=Guid.Empty&&ReferenceEquals(l.Target,link.Anchor));
                    if(connectionComb!=null)
                    {
                        if(snap.Anchor.WeldConnectionRuleId==Guid.Empty)throw new InvalidOperationException("Для автоматической гребёнки выберите шов правила соединения.");
                        connectionComb.TargetConnectionRuleId=snap.Anchor.WeldConnectionRuleId;
                    }
                    var chain=entry.Data.Dimensions.FirstOrDefault(d=>d.Id==link.OwnerId&&d.Chain!=null&&ReferenceEquals(d.AnchorA,link.Anchor));
                    var comb=entry.Data.Leaders.FirstOrDefault(l=>l.Id==link.OwnerId&&l.TargetArrayId!=Guid.Empty&&ReferenceEquals(l.Target,link.Anchor));
                    if(chain!=null||comb!=null)
                    {
                        var owner=ArrayAnchors.Owner(mark,snap.Anchor.InstanceId);
                        if(owner==null)throw new InvalidOperationException("Выберите элемент массива.");
                        if(chain!=null)chain.Chain.ArrayRuleId=owner.Id;
                        if(comb!=null)comb.TargetArrayId=owner.Id;
                    }
                    if(entry.Data.Welds.Any(w=>w.Id==link.OwnerId)&&snap.Anchor.Kind!=ViewAnchorKind.EdgePoint)
                        throw new InvalidOperationException("Граница шва требует точки на кромке.");
                    if(link.Rule!=null&&link.Anchor.InstanceId==link.Rule.SourceInstanceId&&snap.Anchor.InstanceId!=link.Rule.SourceInstanceId)
                        throw new InvalidOperationException("Для другого исходного экземпляра создайте отдельное правило. Область текущего правила меняется действием «Область действия».");
                    link.Set(snap.Anchor);
                }
                AssemblyViews.Rebuild(doc.Database,tr,mark,refs,entry,false);AssemblyViews.Update(doc.Database,tr,mark,refs);AssemblyDrawing.Save(doc.Database,tr,mark);tr.Commit();
            }
            doc.Editor.Regen();AssemblyCommands.RefreshPalette(doc);
        }
    }
}
