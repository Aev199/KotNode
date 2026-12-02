using System;
using System.Collections.Generic;
using System.Linq;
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
        [CommandMethod("NADIMCHAIN",CommandFlags.Modal)]
        public void AddArrayDimensionChain()=>RunSafe("NADIMCHAIN",doc=>{
            var views=PrepareViews(doc);var ed=doc.Editor;ViewSnapContext view=null;
            if(!PickAnchor(ed,views,"Укажите точку размера на элементе массива: ",false,ref view,out var sample,false,false))return;
            var rule=ArrayAnchors.Owner(view.Mark,sample.Anchor.InstanceId);
            if(rule==null||rule.Kind==PlacementRuleKind.CircularArray)throw new InvalidOperationException("Выберите элемент линейного или прямоугольного массива.");
            bool columns=true,boundaries=false;ViewDimensionKind kind;
            using(var form=new Fields("Размерная цепочка массива"))
            {
                form.Choice("Направление размера на виде","axis",new Dictionary<string,string>{{"x","Горизонтальное"},{"y","Вертикальное"}},"x");
                if(rule.Kind==PlacementRuleKind.RectangularArray)
                    form.Choice("Размеры между","groups",new Dictionary<string,string>{{"columns","Столбцами"},{"rows","Рядами"}},"columns");
                form.Check("Добавить отступы от двух кромок листа","bounds",true);
                if(AcApp.ShowModalDialog(form)!=System.Windows.Forms.DialogResult.OK)return;
                kind=form.Get("axis")=="y"?ViewDimensionKind.Vertical:ViewDimensionKind.Horizontal;
                columns=rule.Kind!=PlacementRuleKind.RectangularArray||form.Get("groups")=="columns";boundaries=form.Checked("bounds");
            }
            ViewAnchor start=null,end=null;
            if(boundaries)
            {
                if(!PickAnchor(ed,views,"Первая кромка для отступа: ",false,ref view,out var a))return;
                if(!PickAnchor(ed,views,"Противоположная кромка для отступа: ",false,ref view,out var b))return;
                start=a.Anchor;end=b.Anchor;
            }
            var p=ed.GetPoint("\nПоложение общей размерной линии: ");if(p.Status!=PromptStatus.OK)return;
            var local=p.Value.TransformBy(ed.CurrentUserCoordinateSystem).TransformBy(view.ToLocal);
            var dimension=new ViewDimension{Kind=kind,AnchorA=sample.Anchor,
                Chain=new ViewDimensionChain{ArrayRuleId=rule.Id,AcrossColumns=columns,Start=start,End=end}};
            // Resolve once to obtain the first surviving station, irrespective of
            // which instance the user clicked to identify the array.
            var children=ArrayAnnotations.Expand(dimension,view.Mark,view.RawCurves,view.Welds,view.AnnotationScale,null,out var lost);
            if(lost>0||children.Count==0)throw new InvalidOperationException("Цепочка не разрешена на этом виде. Проверьте направление и привязки.");
            var resolved=ViewAnnotations.ResolveDimensions(children,view.RawCurves,view.Welds,view.AnnotationScale,out _,null,view.Mark).First();
            dimension.OffsetX=local.X-resolved.LinePoint.X;dimension.OffsetY=local.Y-resolved.LinePoint.Y;
            CommitViewMutation(doc,view.ViewId,d=>d.Dimensions.Add(dimension));
            ed.WriteMessage("\nЦепочка связана с массивом. NAANNOEDIT/NAANNODELETE — изменить или удалить всю цепочку.");
        });
        static bool PickCombWeld(Document doc,List<ViewSnapContext> views,ref ViewSnapContext view,out ViewAnchor anchor,out ViewWeldOverlay weld)
        {
            anchor=null;weld=null;var point=doc.Editor.GetPoint("\nУкажите шов на виде или сечении: ");if(point.Status!=PromptStatus.OK)return false;
            using(var tr=doc.Database.TransactionManager.StartTransaction())
            {
                var mark=AssemblyDrawing.Load(doc.Database,tr);
                var hit=WeldContext.Pick(doc.Database,tr,mark,point.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem),PickTol());
                if(hit==null)throw new InvalidOperationException("Шов не найден.");
                if(view!=null&&view.ViewId!=hit.Displayed.Data.Id)throw new InvalidOperationException("Выбирайте швы одного вида.");
                view=views.Single(v=>v.ViewId==hit.Displayed.Data.Id);
                weld=WeldCatalog.Effective(mark,hit.Source.Weld);
                anchor=WeldConnections.Anchor(weld);
                if(weld.ConnectionRuleId!=Guid.Empty&&!weld.SectionOnly)
                {
                    var local=point.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem).TransformBy(hit.Displayed.Reference.BlockTransform.Inverse());
                    var raw=ParametricViewDrawing.ComputeRawCurves(mark,hit.Displayed.Data);
                    var capturedWeld=weld;
                    var chains=ViewLineOverrides.Chain(raw.Where(c=>c.InstanceId==capturedWeld.InstanceId&&c.SourceKey==capturedWeld.SourceKey));
                    var snap=ViewAnnotations.SnapAnchor(chains,local.X,local.Y,PickTol());
                    if(snap!=null)anchor=WeldConnections.BindAnchor(mark,weld.ConnectionRuleId,weld.ConnectionSlotKey,snap.Anchor);
                }
                tr.Commit();
            }
            return true;
        }
        [CommandMethod("NACOMBLEADER",CommandFlags.Modal)]
        public void AddCombLeader()=>RunSafe("NACOMBLEADER",doc=>{
            var views=PrepareViews(doc);var ed=doc.Editor;
            string mode,scope,custom="",designation="",standard="";bool hideLeg=false;
            using(var form=new Fields("Гребенчатая выноска"))
            {
                form.Choice("Содержание","kind",new Dictionary<string,string>{{"position","Позиция детали"},{"description","Описание детали"},{"text","Общий текст"},{"weld","Обозначение одинаковых швов"}},"position");
                form.Choice("Ответвления","scope",new Dictionary<string,string>{{"picked","Указать места вручную"},{"array","Все элементы массива / соединения"}},"picked");
                form.TextField("Текст (для общего текста)","text","");
                form.Check("Показывать катет","showLeg",true);
                form.TextField("Тип / способ шва","symbol","Т3-Рш");form.TextField("Стандарт шва","standard","ГОСТ 5264-80*");
                Action enabled=()=>{bool weld=form.Get("kind")=="weld";form.EnabledField("scope",true);form.EnabledField("text",form.Get("kind")=="text");form.EnabledField("symbol",weld);form.EnabledField("standard",weld);form.EnabledField("showLeg",weld);};
                form.Changed("kind",enabled);enabled();
                form.ValidateFields=()=>{if(form.Get("kind")=="text"&&string.IsNullOrWhiteSpace(form.Get("text")))throw new InvalidOperationException("Введите общий текст.");};
                if(AcApp.ShowModalDialog(form)!=System.Windows.Forms.DialogResult.OK)return;
                mode=form.Get("kind");scope=form.Get("scope");custom=form.Get("text");designation=form.Get("symbol");standard=form.Get("standard");hideLeg=mode=="weld"&&!form.Checked("showLeg");
            }
            ViewSnapContext view=null;ViewAnchor first;ViewWeldOverlay source=null;
            if(mode=="weld")
            {if(!PickCombWeld(doc,views,ref view,out first,out source))return;}
            else
            {if(!PickAnchor(ed,views,"Первая точка выноски на детали: ",false,ref view,out var snap,false,false))return;first=snap.Anchor;}
            if(mode=="weld"&&source.EndSectionAnchor!=null)
            {
                if(designation=="Т3-Рш")designation="Т1";
                if(standard=="ГОСТ 5264-80*")standard="ГОСТ 11534-75";
            }
            var leader=new ViewLeader{Target=first,Kind=mode=="position"?ViewLeaderKind.Position:mode=="weld"?ViewLeaderKind.Weld:ViewLeaderKind.Note,
                CustomText=mode=="text"?custom:"",FullWeldLabel=mode=="weld",HideWeldLeg=hideLeg,WeldDesignation=designation,WeldStandard=standard};
            if(scope=="array")
            {
                if(mode=="weld")
                {
                    if(source.ConnectionRuleId==Guid.Empty)throw new InvalidOperationException("Для автоматической гребёнки сначала создайте правило соединения через NAWELDEDIT.");
                    leader.TargetConnectionRuleId=source.ConnectionRuleId;
                }
                else
                {
                    var array=ArrayAnchors.Owner(view.Mark,first.InstanceId);
                    if(array==null)throw new InvalidOperationException("Выберите деталь массива.");
                    leader.TargetArrayId=array.Id;
                }
            }
            else while(true)
            {
                var opt=new PromptKeywordOptions("\nДобавить ответвление [Add/Done] <Add>: "){AllowNone=true};opt.Keywords.Add("Add");opt.Keywords.Add("Done");opt.Keywords.Default="Add";
                var choice=ed.GetKeywords(opt);if(choice.Status!=PromptStatus.OK&&choice.Status!=PromptStatus.None)return;if(choice.StringResult=="Done")break;
                ViewAnchor next;
                if(mode=="weld")
                {
                    if(!PickCombWeld(doc,views,ref view,out next,out var w))return;
                    if(w.Style!=source.Style||w.LegMm!=source.LegMm||(w.EndSectionAnchor!=null)!=(source.EndSectionAnchor!=null)||w.TeeAutomaticT1!=source.TeeAutomaticT1||w.TeeWidthMm!=source.TeeWidthMm||w.TeeProjectionMm!=source.TeeProjectionMm)
                        throw new InvalidOperationException("Общая выноска требует одинаковых типов и размеров швов.");
                }
                else
                {
                    if(!PickAnchor(ed,views,"Следующая точка на этом виде: ",false,ref view,out var snap,false,false))return;next=snap.Anchor;
                    if(mode!="text"&&view.Mark.Instances.Single(i=>i.Id==first.InstanceId).PartId!=view.Mark.Instances.Single(i=>i.Id==next.InstanceId).PartId)
                        throw new InvalidOperationException("Для общей позиции / описания выбирайте экземпляры одной детали.");
                }
                if(KotNode.Core.Json.Write(next)==KotNode.Core.Json.Write(first)||leader.ExtraTargets.Any(a=>KotNode.Core.Json.Write(a)==KotNode.Core.Json.Write(next)))
                    ed.WriteMessage("\nЭта привязка уже выбрана.");else leader.ExtraTargets.Add(next);
            }
            var p=ed.GetPoint("\nНачало общей горизонтальной полки (перегиб первого ответвления): ");if(p.Status!=PromptStatus.OK)return;
            var local=p.Value.TransformBy(ed.CurrentUserCoordinateSystem).TransformBy(view.ToLocal);
            // Use the same resolver as regeneration, including cross-view welds.
            using(var tr=doc.Database.TransactionManager.StartTransaction())
            {
                var mark=AssemblyDrawing.Load(doc.Database,tr);var entry=AssemblyViews.Find(doc.Database,tr,mark).Single(e=>e.Data.Id==view.ViewId);
                var welds=WeldContext.Effective(mark,WeldContext.Sources(doc.Database,tr,mark,entry));var patches=WeldContext.Patches(mark,entry.Data,view.RawCurves,welds);
                var resolved=ViewAnnotations.ResolveLeaders(new[]{leader},mark,view.RawCurves,welds,view.AnnotationScale,out _,patches).SingleOrDefault();
                if(resolved==null)throw new InvalidOperationException("Привязки выноски не разрешены.");
                leader.LandingOffsetX=local.X-resolved.Tip.X;leader.LandingOffsetY=local.Y-resolved.Tip.Y;leader.CombLanding=new Point2(local.X,local.Y);tr.Commit();
            }
            CommitViewMutation(doc,view.ViewId,d=>d.Leaders.Add(leader));
            ed.WriteMessage("\nГребенчатая выноска добавлена. Полка и наконечник сохраняются при перестроении.");
        });
    }
}
