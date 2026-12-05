using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using KotNode.Core;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
namespace KotNode.AutoCAD
{
    public sealed partial class AnnotationCommands
    {
        [CommandMethod("NAANGDIM",CommandFlags.Modal)]
        public void AddAngularDimension()=>RunSafe("NAANGDIM",doc=>{
            var views=PrepareViews(doc);ViewSnapContext view=null;CreateAngular(doc,views,ref view);
        });
        static void CreateAngular(Autodesk.AutoCAD.ApplicationServices.Document doc,List<ViewSnapContext> views,ref ViewSnapContext view)
        {
            var ed=doc.Editor;
            var options=new PromptKeywordOptions("\nУгловой размер [Lines/Points] <Lines>: "){AllowNone=true};
            options.Keywords.Add("Lines");options.Keywords.Add("Points");options.Keywords.Default="Lines";
            var mode=ed.GetKeywords(options);
            if(mode.Status!=PromptStatus.OK&&mode.Status!=PromptStatus.None)return;
            if(mode.StringResult!="Points"){CreateLineAngle(doc,views,ref view);return;}
            if(!PickAnchor(ed,views,"Вершина угла / центр трубы: ",true,ref view,out var vertex))return;
            if(!PickAnchor(ed,views,"Точка на первом луче: ",false,ref view,out var a))return;
            if(!PickAnchor(ed,views,"Точка на втором луче: ",false,ref view,out var b))return;
            var arc=ed.GetPoint("\nПоложение дуги углового размера (выберите нужный сектор): ");if(arc.Status!=PromptStatus.OK)return;
            var local=arc.Value.TransformBy(ed.CurrentUserCoordinateSystem).TransformBy(view.ToLocal);
            var dim=new ViewDimension{Kind=ViewDimensionKind.Angular,Vertex=vertex.Anchor,AnchorA=a.Anchor,AnchorB=b.Anchor,OffsetX=local.X-vertex.Point.X,OffsetY=local.Y-vertex.Point.Y};
            if(ViewAnnotations.ResolveDimensions(new[]{dim},view.RawCurves,view.Welds,view.AnnotationScale,out _,null,view.Mark).Count==0)
                throw new InvalidOperationException("Угол не определён: выберите разные неколлинеарные лучи от вершины.");
            CommitViewMutation(doc,view.ViewId,data=>{if(data.Dimensions==null)data.Dimensions=new List<ViewDimension>();data.Dimensions.Add(dim);});
        }
        static bool PickAngularEdge(Editor ed,List<ViewSnapContext> views,string prompt,ref ViewSnapContext locked,out AnchorSnap snap)
        {
            snap=null;
            while(true)
            {
                var point=ed.GetPoint("\n"+prompt);if(point.Status!=PromptStatus.OK)return false;
                var world=point.Value.TransformBy(ed.CurrentUserCoordinateSystem);
                var hits=new List<Tuple<ViewSnapContext,AnchorSnap>>();
                foreach(var view in views)
                {
                    if(locked!=null&&locked.ViewId!=view.ViewId)continue;
                    var local=world.TransformBy(view.ToLocal);
                    foreach(var group in view.Chains.SelectMany(ch=>ch.Segments).Where(c=>!c.Circular&&ViewLineOverrides.HasSource(c))
                        .GroupBy(c=>new{c.InstanceId,c.SourceKey}))
                    {
                        AnchorSnap best=null;
                        foreach(var curve in group)
                        {
                            double distance=ViewLineOverrides.DistanceToCurve(curve,local.X,local.Y,out var t,out _,out _);
                            if(distance>PickTol()||best!=null&&distance>=best.Distance)continue;
                            best=new AnchorSnap{Anchor=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=curve.InstanceId,SourceKey=curve.SourceKey,
                                Param=curve.SourceFrom+(curve.SourceTo-curve.SourceFrom)*t},Point=curve.At(t),Distance=distance,Label="Прямолинейная кромка"};
                        }
                        if(best!=null&&ViewAngularLines.Straight(best.Anchor,view.RawCurves,view.Mark,out _,out _,out _))hits.Add(Tuple.Create(view,best));
                    }
                }
                if(hits.Count==0){ed.WriteMessage("\nВыберите прямой участок анкера или прямую кромку пластины. Дуга загиба не задаёт одну прямую.");continue;}
                hits=hits.OrderBy(h=>h.Item2.Distance).ToList();int chosen=0;
                if(hits.Count>1)
                {
                    using(var form=new Fields("Выбор линии углового размера"))
                    {
                        var choices=new Dictionary<string,string>();
                        for(int i=0;i<hits.Count;i++)choices.Add(i.ToString(),SnapObjectLabel(hits[i].Item1,hits[i].Item2.Anchor.InstanceId)+" — "+
                            SnapEdgeLabel(hits[i].Item1,hits[i].Item2.Anchor)+"; вид «"+hits[i].Item1.Name+"»");
                        form.Choice("Кромка","edge",choices,"0");
                        if(AcApp.ShowModalDialog(form)!=DialogResult.OK)return false;
                        chosen=int.Parse(form.Get("edge"));
                    }
                }
                locked=hits[chosen].Item1;snap=hits[chosen].Item2;
                return ChooseArrayRole(locked,snap);
            }
        }
        static void CreateLineAngle(Autodesk.AutoCAD.ApplicationServices.Document doc,List<ViewSnapContext> views,ref ViewSnapContext view)
        {
            var ed=doc.Editor;
            if(!PickAngularEdge(ed,views,"Первая линия угла (прямой участок анкера): ",ref view,out var a))return;
            if(!PickAngularEdge(ed,views,"Вторая линия угла (кромка пластины): ",ref view,out var b))return;
            if(!ViewAngularLines.Resolve(a.Anchor,b.Anchor,view.RawCurves,view.Mark,out var center,out _,out _))
                throw new InvalidOperationException("Угол не определён: линии параллельны, совпадают или выбранный участок не является прямым.");
            var arc=ed.GetPoint("\nПоложение дуги углового размера (выберите нужный сектор): ");if(arc.Status!=PromptStatus.OK)return;
            var local=arc.Value.TransformBy(ed.CurrentUserCoordinateSystem).TransformBy(view.ToLocal);
            var dim=new ViewDimension{Kind=ViewDimensionKind.Angular,AngularByLines=true,AnchorA=a.Anchor,AnchorB=b.Anchor,
                OffsetX=local.X-center.X,OffsetY=local.Y-center.Y};
            CommitViewMutation(doc,view.ViewId,data=>{if(data.Dimensions==null)data.Dimensions=new List<ViewDimension>();data.Dimensions.Add(dim);});
        }
        [CommandMethod("NABREAK",CommandFlags.Modal)]
        public void AddBreak()=>RunSafe("NABREAK",doc=>{
            var views=PrepareViews(doc);ViewSnapContext view=null;
            if(!PickAnchor(doc.Editor,views,"Первая точка линии обрыва на кромке трубы: ",false,ref view,out var a))return;
            if(!PickAnchor(doc.Editor,views,"Вторая точка на противоположной кромке: ",false,ref view,out var b))return;
            var item=new ViewBreak{A=a.Anchor,B=b.Anchor};
            using(var form=new Fields("Условный обрыв трубы"))
            {
                form.Number("Амплитуда S-линии, доля ширины (0–0,5)","amplitude",.08);
                form.Check("Обратить S-линию","reverse",false);
                form.ValidateFields=()=>{item.AmplitudeRatio=form.Value("amplitude");item.Side=form.Checked("reverse")?-1:1;if(ViewBreaks.Build(item,view.RawCurves,view.Mark).Count==0)throw new InvalidOperationException("Точки обрыва должны различаться.");};
                if(AcApp.ShowModalDialog(AcApp.MainWindow.Handle,form,false)!=DialogResult.OK)return;
                item.AmplitudeRatio=form.Value("amplitude");item.Side=form.Checked("reverse")?-1:1;
            }
            CommitViewMutation(doc,view.ViewId,data=>{if(data.Breaks==null)data.Breaks=new List<ViewBreak>();data.Breaks.Add(item);});
            doc.Editor.WriteMessage("\nS-линия обрыва добавлена. Лишний торцевой контур при необходимости скройте через NALINEEDIT. Изменить привязки или удалить обрыв: NAANNOLINKS.");
        });
    }
}
