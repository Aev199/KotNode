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
[assembly: CommandClass(typeof(KotNode.AutoCAD.WeldCommands))]
namespace KotNode.AutoCAD
{
    public sealed partial class WeldCommands
    {
        static double Tolerance()=>Math.Max(3,Convert.ToDouble(AcApp.GetSystemVariable("VIEWSIZE"))*.012);
        static AssemblyMark Load(Document doc,Transaction tr,out Dictionary<Guid,BlockReference> refs)
        {
            var mark=AssemblyDrawing.Load(doc.Database,tr);
            if(mark==null)throw new InvalidOperationException("В DWG нет марки.");
            refs=AssemblyDrawing.Synchronize(doc.Database,tr,mark);
            if(WeldContext.RegisterExisting(doc.Database,tr,mark))AssemblyViews.Update(doc.Database,tr,mark,refs);
            return mark;
        }
        static void Finish(Document doc)
        {doc.TransactionManager.QueueForGraphicsFlush();doc.Editor.Regen();AssemblyCommands.RefreshPalette(doc);}
        static string T1Info(GostT1Dimensions d)=>$"s = {d.Thickness:0.###} мм; s1 = {d.BaseThickness:0.###} мм\r\nβ = {d.Beta:0.###}°; b = {d.Gap:0.###} мм (допуск до {d.BMax:0.###})\r\ne ≤ {d.EMax:0.###} мм; g ном. = {d.GNominal:0.###} мм\r\nДля изображения принято e = e max. Только нерасчётный шов, ручная дуговая сварка.";
        [CommandMethod("NAWELDEDIT",CommandFlags.Modal)]
        public void Edit()
        {
            var doc=AcApp.DocumentManager.MdiActiveDocument;if(doc==null)return;
            Diagnostics.Begin("NAWELDEDIT");
            try
            {
                var mode=new PromptKeywordOptions("\nГде редактировать шов [View/Model] <View>: "){AllowNone=true};
                mode.Keywords.Add("View");mode.Keywords.Add("Model");mode.Keywords.Default="View";
                var modeAnswer=doc.Editor.GetKeywords(mode);
                if(modeAnswer.Status!=PromptStatus.OK&&modeAnswer.Status!=PromptStatus.None)return;
                if(modeAnswer.StringResult=="Model"){EditExistingModelWeld(doc);return;}
                using(var tr=doc.Database.TransactionManager.StartTransaction())
                {
                    var mark=Load(doc,tr,out var refs);
                    var pick=doc.Editor.GetPoint("\nУкажите ряд шва на виде или заполненный треугольник на сечении: ");
                    if(pick.Status!=PromptStatus.OK)return;
                    var hit=WeldContext.Pick(doc.Database,tr,mark,pick.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem),Tolerance(),true);
                    if(hit==null)throw new InvalidOperationException("Шов не найден. Укажите его графику, при необходимости обновите виды.");
                    var captured=AssemblyViews.Find(doc.Database,tr,mark);captured.RemoveAll(v=>v.Data.Id==hit.Source.Owner.Data.Id);captured.Add(hit.Source.Owner);
                    foreach(var view in captured){ViewAnnotationDrawing.CaptureOffsets(doc.Database,tr,view);AssemblyViews.Save(view.Reference,tr,view.Data);}
                    var action=ManageConnection(doc,tr,mark,hit);
                    if(action==ConnectionAction.Cancelled)return;
                    if(action==ConnectionAction.Completed)
                    {
                        foreach(var view in AssemblyViews.Find(doc.Database,tr,mark).Where(v=>!v.Data.ManualSnapshot&&!string.IsNullOrEmpty(v.Data.GeneratedChildHandle)))AssemblyViews.Rebuild(doc.Database,tr,mark,refs,view,false);AssemblyDrawing.Save(doc.Database,tr,mark);tr.Commit();Finish(doc);return;
                    }
                    var weld=hit.Source.Weld;var effective=WeldCatalog.Effective(mark,weld);
                    string visibilityScope=null;
                    if(weld.TeeAutomaticT1)
                    {
                        var raw=ParametricViewDrawing.ComputeRawCurves(mark,hit.Source.Owner.Data);
                        if(!WeldSections.TryConstructiveT1(weld,raw,mark,out var d,out _))throw new InvalidOperationException("Т1: геометрия не соответствует области таблицы 10.");
                        using(var form=new Fields("Конструктивный Т1 — ГОСТ 11534-75, таблица 10"))
                        {
                            form.ReadOnlyText("Автоматические размеры","info",T1Info(d));
                            form.Choice("Тип шва","style",new Dictionary<string,string>{{"Site","Монтажный"},{"Factory","Заводской"}},effective.Style.ToString());
                            PresentationFields(form,weld);
                        if(AcApp.ShowModalDialog(AcApp.MainWindow.Handle,form,false)!=DialogResult.OK)return;
                        if(!ReadPresentation(doc,form,mark,weld,ParametricViewDrawing.ComputeRawCurves(mark,hit.Source.Owner.Data),hit.Source.Owner.Reference.BlockTransform.Inverse()))return;
                            weld.Style=(ViewWeldStyle)Enum.Parse(typeof(ViewWeldStyle),form.Get("style"));
                            WeldCatalog.Set(mark,weld.DefinitionId,effective.LegMm,weld.Style);
                        }
                    }
                    else if(weld.EndSectionAnchor!=null)
                    {
                        using(var form=new Fields("Тавровый шов — размеры изображения"))
                        {
                            form.Number("Ширина между границами шва e, мм","e",weld.TeeWidthMm);
                            form.Number("Выступ относительно боковой грани g, мм","g",weld.TeeProjectionMm);
                            form.ValidateFields=()=>{
                                var candidate=KotNode.Core.Json.Copy(weld);
                                candidate.TeeWidthMm=form.Value("e");candidate.TeeProjectionMm=form.Value("g");
                                ViewWelds.Validate(candidate);
                                var raw=ParametricViewDrawing.ComputeRawCurves(mark,hit.Source.Owner.Data);
                                if(WeldSections.BuildLocal(raw,new[]{candidate},out _).Count==0)
                                    throw new InvalidOperationException("Границы шва не попадают на реальные кромки.");
                            };
                            PresentationFields(form,weld);
                        if(AcApp.ShowModalDialog(AcApp.MainWindow.Handle,form,false)!=DialogResult.OK)return;
                        if(!ReadPresentation(doc,form,mark,weld,ParametricViewDrawing.ComputeRawCurves(mark,hit.Source.Owner.Data),hit.Source.Owner.Reference.BlockTransform.Inverse()))return;
                            weld.TeeWidthMm=form.Value("e");weld.TeeProjectionMm=form.Value("g");
                        }
                    }
                    else using(var form=new Fields("Сварной шов — общий катет для вида и сечения"))
                    {
                        var definition=mark.WeldDefinitions.First(d=>d.Id==weld.DefinitionId);
                        if(weld.ConnectionRuleId!=Guid.Empty)form.ReadOnlyText("Правило соединения","connection","Катет и тип общие для всех соединений правила и их изображений. Положение и видимость меняются для выбранного изображения.");
                        if(!string.IsNullOrWhiteSpace(definition.Name))form.ReadOnlyText("Группа","group",definition.Name+"\r\nТип, катет и размер треугольника изменяются для всей группы; видимость — только для выбранного изображения.");
                        form.Number("Общий катет k, мм","leg",effective.LegMm);
                        form.Choice("Общий тип шва","style",new Dictionary<string,string>{{"Site","Монтажный"},{"Factory","Заводской"}},effective.Style.ToString());
                        bool model=ModelWelds.IsModelSource(weld.SourceKey);
                        var sides=new Dictionary<string,string>{{"Left","Слева по ходу кромки"},{"Right","Справа по ходу кромки"},{"Both","Обе стороны"}};
                        if(model)sides.Add("Auto","По пространственной геометрии");
                        form.Choice("Сторона графики этого изображения","side",sides,model&&weld.ModelAutoSide!=false?"Auto":weld.Side.ToString());
                        if(model)
                        {
                            form.Choice("Видимость на этом виде","modelHidden",ModelVisibilityChoices(),ViewWelds.Visibility(weld).ToString());
                            AddVisibilityScope(form,mark,weld);
                        }
                        else form.Check("Невидимый шов — только это изображение","hidden",effective.IsHidden);
                        form.Number("Отступ графики исходного изображения, мм (+/−)","offset",weld.OffsetMm);
                        form.Check("Автоматические срезы продольного шва накладки","section",weld.ShowInSections!=false);
                        form.EnabledField("section",!weld.SectionOnly&&WeldSections.TryEdge(weld.SourceKey,out _));
                        form.EnabledField("side",weld.SecondSectionAnchor==null);
                        form.EnabledField("offset",weld.SecondSectionAnchor==null);
                        form.ValidateFields=()=>{
                            var candidate=KotNode.Core.Json.Copy(weld);candidate.LegMm=form.Value("leg");candidate.OffsetMm=form.Value("offset");ViewWelds.Validate(candidate);
                        };
                        PresentationFields(form,effective);
                        if(AcApp.ShowModalDialog(AcApp.MainWindow.Handle,form,false)!=DialogResult.OK)return;
                        if(!ReadPresentation(doc,form,mark,weld,ParametricViewDrawing.ComputeRawCurves(mark,hit.Source.Owner.Data),hit.Source.Owner.Reference.BlockTransform.Inverse()))return;
                        WeldCatalog.SetSectionDisplay(mark,weld.DefinitionId,weld.MinimumSectionSizePaperMm);
                        var style=(ViewWeldStyle)Enum.Parse(typeof(ViewWeldStyle),form.Get("style"));
                        if(model)visibilityScope=form.Get("visibilityScope");
                        WeldCatalog.Set(mark,weld.DefinitionId,form.Value("leg"),style);
                        Guid group=weld.GroupId==Guid.Empty?weld.Id:weld.GroupId;
                        foreach(var w in hit.Source.Owner.Data.Welds.Concat(new[]{weld}).Where(w=>w.Id==group||w.GroupId==group).Distinct())
                        {
                            w.LegMm=form.Value("leg");w.Style=style;
                            if(model)
                            {
                                w.ModelAutoSide=form.Get("side")=="Auto";
                                w.ModelVisibility=(ModelWeldVisibility)Enum.Parse(typeof(ModelWeldVisibility),form.Get("modelHidden"));
                                w.ModelHiddenOverride=null;
                                w.IsHidden=false;
                            }
                            else w.IsHidden=form.Checked("hidden");
                            if(w.SecondSectionAnchor==null)
                            {
                                w.OffsetMm=form.Value("offset");
                                if(form.Get("side")!="Auto")w.Side=(ViewWeldSide)Enum.Parse(typeof(ViewWeldSide),form.Get("side"));
                            }
                            w.ShowInSections=form.Checked("section");
                        }
                    }
                    WeldContext.Capture(hit.Source);
                    if(visibilityScope!=null&&visibilityScope!="single")
                        AnnotationRules.SetModelVisibility(AnnotationRules.ModelVisibilityTargets(mark,hit.Source.Owner.Data.AnnotationRules,weld.ConnectionRuleId,visibilityScope=="group"),ViewWelds.Visibility(weld));
                    AssemblyViews.Save(hit.Source.Owner.Reference,tr,hit.Source.Owner.Data);
                    AssemblyViews.Rebuild(doc.Database,tr,mark,refs,hit.Source.Owner);
                    AssemblyViews.Update(doc.Database,tr,mark,refs);
                    if(weld.IsHidden)mark.Schema=Math.Max(mark.Schema,19);
                    AssemblyDrawing.Save(doc.Database,tr,mark);tr.Commit();
                }
                Finish(doc);doc.Editor.WriteMessage("\nОбщий катет, связанные изображения и выноски обновлены.");
            }
            catch(System.Exception ex)
            {var log=Diagnostics.Write(ex);doc.Editor.WriteMessage("\nСварной шов: "+ex.Message+"\nЖурнал: "+log);}
        }
        [CommandMethod("NAWELDSECTION",CommandFlags.Modal)]
        public void CreateSectionWeld()
        {
            var doc=AcApp.DocumentManager.MdiActiveDocument;if(doc==null)return;
            Diagnostics.Begin("NAWELDSECTION");
            try
            {
                using(var tr=doc.Database.TransactionManager.StartTransaction())
                {
                    var mark=Load(doc,tr,out var refs);
                    var shape=new PromptKeywordOptions("\nФорма шва [Corner/Extended/T1/Tee/RightAngle] <Corner>: "){AllowNone=true};
                    shape.Keywords.Add("Corner");shape.Keywords.Add("Extended");shape.Keywords.Add("T1");shape.Keywords.Add("Tee");shape.Keywords.Add("RightAngle");shape.Keywords.Default="Corner";
                    var shapeAnswer=doc.Editor.GetKeywords(shape);
                    if(shapeAnswer.Status!=PromptStatus.OK&&shapeAnswer.Status!=PromptStatus.None)return;
                    bool cornerMode=shapeAnswer.StringResult!="RightAngle";
                    bool autoT1=shapeAnswer.StringResult=="T1";
                    bool teeMode=shapeAnswer.StringResult=="Tee"||autoT1;
                    bool allowExtension=shapeAnswer.StringResult=="Extended"||teeMode;
                    var point=doc.Editor.GetPoint(cornerMode?"\nПервая прямая кромка со стороны будущего катета (не вершина): ":"\nУкажите кромку/угол контакта на сечении для углового шва: ");
                    if(point.Status!=PromptStatus.OK)return;
                    var world=point.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem);
                    AssemblyViews.Entry selected=null;AnchorSnap snap=null;List<ParametricProjection.Curve2> raw=null;
                    foreach(var view in AssemblyViews.Find(doc.Database,tr,mark).Where(v=>(cornerMode||v.Data.IsSection)&&v.Data.ParametricPrototype&&!v.Data.ManualSnapshot))
                    {
                        if(AssemblyViews.IsStale(view.Data,AssemblyViews.Signature(mark)))continue;
                        var local=world.TransformBy(view.Reference.BlockTransform.Inverse());
                        var curves=ParametricViewDrawing.ComputeRawCurves(mark,view.Data);
                        var candidate=ViewAnnotations.SnapAnchor(ViewLineOverrides.Chain(curves.Where(c=>cornerMode?!c.Circular&&!c.Hidden:c.Cut)),local.X,local.Y,Tolerance());
                        if(candidate!=null&&candidate.Anchor.Kind==ViewAnchorKind.EdgePoint&&(snap==null||candidate.Distance<snap.Distance))
                        {selected=view;snap=candidate;raw=curves;}
                    }
                    if(selected==null)throw new InvalidOperationException("Кромка не найдена. Укажите актуальный параметрический вид; при необходимости выполните NAUPDATEVIEWS.");
                    var weld=new ViewWeldOverlay{InstanceId=snap.Anchor.InstanceId,SourceKey=snap.Anchor.SourceKey,SectionOnly=true,
                        SectionAnchor=KotNode.Core.Json.Copy(snap.Anchor),AllowCornerExtension=allowExtension,BatchId=Guid.NewGuid()};
                    if(cornerMode)
                    {
                        var next=doc.Editor.GetPoint("\nВторая прямая кромка со стороны будущего катета (не вершина): ");
                        if(next.Status!=PromptStatus.OK)return;
                        var q=next.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem).TransformBy(selected.Reference.BlockTransform.Inverse());
                        var second=ViewAnnotations.SnapAnchor(ViewLineOverrides.Chain(raw.Where(c=>!c.Circular&&!c.Hidden&&
                            (c.InstanceId!=snap.Anchor.InstanceId||c.SourceKey!=snap.Anchor.SourceKey))),q.X,q.Y,Tolerance());
                        if(second==null||second.Anchor.Kind!=ViewAnchorKind.EdgePoint||!WeldSections.TryCorner(snap.Anchor,second.Anchor,raw,out var root,out var u,out var v,allowExtension))
                            throw new InvalidOperationException(allowExtension?"Выберите две непараллельные прямые кромки одного вида.":"Выберите две пересекающиеся прямые кромки одного вида. Если пересекаются только продолжения, используйте Extended.");
                        var p=world.TransformBy(selected.Reference.BlockTransform.Inverse());
                        double du=(p.X-root.X)*u.X+(p.Y-root.Y)*u.Y,dv=(q.X-root.X)*v.X+(q.Y-root.Y)*v.Y;
                        if(Math.Abs(du)<1e-6||Math.Abs(dv)<1e-6)throw new InvalidOperationException("Укажите точки на кромках в направлении катетов, не сам угол.");
                        weld.SectionAlongSign=du>0?1:-1;
                        weld.SecondSectionAnchor=KotNode.Core.Json.Copy(second.Anchor);
                        weld.SecondSectionAlongSign=dv>0?1:-1;
                    }
                    else
                    {
                        if(!WeldSections.TryLocalFrame(snap.Anchor,raw,out var origin,out var tangent))throw new InvalidOperationException("Не определено направление кромки.");
                        var along=doc.Editor.GetPoint("\nУкажите направление первой стороны катета вдоль выбранной кромки: ");
                        if(along.Status!=PromptStatus.OK)return;
                        var a=along.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem).TransformBy(selected.Reference.BlockTransform.Inverse());
                        double dot=(a.X-origin.X)*tangent.X+(a.Y-origin.Y)*tangent.Y;
                        if(Math.Abs(dot)<1e-6)throw new InvalidOperationException("Укажите точку вдоль кромки, отличную от точки контакта.");
                        weld.SectionAlongSign=dot>0?1:-1;
                        var side=doc.Editor.GetPoint("\nУкажите сторону размещения треугольника от кромки: ");
                        if(side.Status!=PromptStatus.OK)return;
                        var b=side.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem).TransformBy(selected.Reference.BlockTransform.Inverse());
                        double cross=tangent.X*weld.SectionAlongSign*(b.Y-origin.Y)-tangent.Y*weld.SectionAlongSign*(b.X-origin.X);
                        if(Math.Abs(cross)<1e-6)throw new InvalidOperationException("Укажите точку сбоку от выбранной кромки.");
                        weld.Side=cross>0?ViewWeldSide.Left:ViewWeldSide.Right;
                    }
                    if(teeMode)
                    {
                        var end=doc.Editor.GetPoint("\nУкажите неподрезанную торцевую кромку наклонного листа: ");
                        if(end.Status!=PromptStatus.OK)return;
                        var q=end.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem).TransformBy(selected.Reference.BlockTransform.Inverse());
                        var endSnap=ViewAnnotations.SnapAnchor(ViewLineOverrides.Chain(raw.Where(x=>!x.Circular&&!x.Hidden&&
                            x.InstanceId==weld.SecondSectionAnchor.InstanceId&&x.SourceKey!=weld.SecondSectionAnchor.SourceKey)),q.X,q.Y,Tolerance());
                        if(endSnap==null||endSnap.Anchor.Kind!=ViewAnchorKind.EdgePoint)
                            throw new InvalidOperationException("Торец второго листа не найден.");
                        weld.EndSectionAnchor=KotNode.Core.Json.Copy(endSnap.Anchor);
                        if(autoT1)
                        {
                            weld.TeeAutomaticT1=true;
                            if(!WeldSections.TryConstructiveT1(weld,raw,mark,out var d,out _))
                                throw new InvalidOperationException("Т1: нужны два листа, неподрезанный торец, тупой угол 91–175°, s 1–30 мм, s1 ≥ 0,7s, допустимый зазор и достаточная длина кромок. Проверьте выбранные стороны.");
                            using(var form=new Fields("Конструктивный Т1 — ГОСТ 11534-75"))
                            {
                                form.ReadOnlyText("Размеры по таблице 10","info",T1Info(d));
                                form.Choice("Тип шва","style",new Dictionary<string,string>{{"Site","Монтажный"},{"Factory","Заводской"}},"Site");
                                if(AcApp.ShowModalDialog(AcApp.MainWindow.Handle,form,false)!=DialogResult.OK)return;
                                weld.Style=(ViewWeldStyle)Enum.Parse(typeof(ViewWeldStyle),form.Get("style"));
                            }
                        }
                        else using(var form=new Fields("Тавровый шов — ручной схематический профиль (не нормативный подбор)"))
                        {
                            form.Number("Ширина между границами шва e, мм","e",10);
                            form.Number("Выступ относительно боковой грани g, мм","g",4);
                            form.Choice("Тип шва","style",new Dictionary<string,string>{{"Site","Монтажный"},{"Factory","Заводской"}},"Site");
                            form.ValidateFields=()=>{
                                weld.TeeWidthMm=form.Value("e");weld.TeeProjectionMm=form.Value("g");
                                ViewWelds.Validate(weld);
                                if(WeldSections.BuildLocal(raw,new[]{weld},out _).Count==0)
                                    throw new InvalidOperationException("Проверьте ширину e, выступ g и контакт торца с основанием. Выберите открытую тупую сторону.");
                            };
                            if(AcApp.ShowModalDialog(AcApp.MainWindow.Handle,form,false)!=DialogResult.OK)return;
                            weld.TeeWidthMm=form.Value("e");weld.TeeProjectionMm=form.Value("g");
                            weld.Style=(ViewWeldStyle)Enum.Parse(typeof(ViewWeldStyle),form.Get("style"));
                        }
                    }
                    else
                    {
                    var mode=new PromptKeywordOptions("\nКатет [New/Existing] <New>: "){AllowNone=true};
                    mode.Keywords.Add("New");mode.Keywords.Add("Existing");mode.Keywords.Default="New";
                    var choice=doc.Editor.GetKeywords(mode);
                    if(choice.Status!=PromptStatus.OK&&choice.Status!=PromptStatus.None)return;
                    if(choice.StringResult=="Existing")
                    {
                        var sourcePoint=doc.Editor.GetPoint("\nУкажите существующий шов на виде или сечении для общего катета: ");
                        if(sourcePoint.Status!=PromptStatus.OK)return;
                        var source=WeldContext.Pick(doc.Database,tr,mark,sourcePoint.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem),Tolerance());
                        if(source==null)throw new InvalidOperationException("Исходный шов не найден.");
                        var effective=WeldCatalog.Effective(mark,source.Source.Weld);
                        weld.DefinitionId=effective.DefinitionId;weld.LegMm=effective.LegMm;weld.Style=effective.Style;
                    }
                    else
                    {
                        using(var form=new Fields("Новый шов на сечении"))
                        {
                            form.Number("Катет k, мм","leg",6);
                            form.Choice("Тип шва","style",new Dictionary<string,string>{{"Site","Монтажный"},{"Factory","Заводской"}},"Site");
                            form.ValidateFields=()=>{weld.LegMm=form.Value("leg");ViewWelds.Validate(weld);};
                            if(AcApp.ShowModalDialog(AcApp.MainWindow.Handle,form,false)!=DialogResult.OK)return;
                            weld.LegMm=form.Value("leg");weld.Style=(ViewWeldStyle)Enum.Parse(typeof(ViewWeldStyle),form.Get("style"));
                        }
                    }
                    }
                    WeldCatalog.Register(mark,weld);
                    var patch=WeldSections.BuildLocal(raw,new[]{WeldCatalog.Effective(mark,weld)},out _,mark).FirstOrDefault();
                    if(patch==null)throw new InvalidOperationException(allowExtension?"Концы катетов должны лежать на реальных кромках, а продолжение каждой кромки должно быть короче катета. Проверьте геометрию и выбранное направление.":"Катет не помещается на выбранных кромках либо контакт потерян.");
                    var landing=doc.Editor.GetPoint(new PromptPointOptions("\nПоложение полки катета (Enter — без выноски): "){AllowNone=true});
                    if(landing.Status!=PromptStatus.OK&&landing.Status!=PromptStatus.None)return;
                    if(selected.Data.Welds==null)selected.Data.Welds=new List<ViewWeldOverlay>();
                    selected.Data.Welds.Add(weld);
                    if(landing.Status==PromptStatus.OK)
                    {
                        var local=landing.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem).TransformBy(selected.Reference.BlockTransform.Inverse());
                        if(selected.Data.Leaders==null)selected.Data.Leaders=new List<ViewLeader>();
                        selected.Data.Leaders.Add(new ViewLeader{Kind=ViewLeaderKind.Weld,FullWeldLabel=teeMode,WeldDesignation=teeMode?"Т1":"Т3-Рш",WeldStandard=teeMode?"ГОСТ 11534-75":"ГОСТ 5264-80*",Target=new ViewAnchor{Kind=ViewAnchorKind.WeldMidpoint,WeldId=weld.Id},
                            LandingOffsetX=local.X-patch.Points.Average(p=>p.X),LandingOffsetY=local.Y-patch.Points.Average(p=>p.Y)});
                    }
                    AssemblyViews.Rebuild(doc.Database,tr,mark,refs,selected);
                    AssemblyViews.Update(doc.Database,tr,mark,refs);
                    if(weld.IsHidden)mark.Schema=Math.Max(mark.Schema,19);
                    AssemblyDrawing.Save(doc.Database,tr,mark);tr.Commit();
                }
                Finish(doc);doc.Editor.WriteMessage("\nШов на сечении создан. Катет изменяется через NAWELDEDIT, выноска — NAWELDLEADER.");
            }
            catch(System.Exception ex)
            {var log=Diagnostics.Write(ex);doc.Editor.WriteMessage("\nШов на сечении: "+ex.Message+"\nЖурнал: "+log);}
        }
    }
}
