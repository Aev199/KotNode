using System;
using System.Collections.Generic;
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
