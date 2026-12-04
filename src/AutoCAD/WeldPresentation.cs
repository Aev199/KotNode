using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using KotNode.Core;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
namespace KotNode.AutoCAD
{
    public sealed partial class WeldCommands
    {
        internal static void PresentationFields(Fields form,ViewWeldOverlay weld)
        {
            form.Choice("Треугольник шва в сечении","drawing",new Dictionary<string,string>{{"node","По настройке узла"},{"actual","Фактический размер"},{"paper","Минимальный размер на бумаге"}},!weld.MinimumSectionSizePaperMm.HasValue?"node":weld.MinimumSectionSizePaperMm>0?"paper":"actual");
            form.Number("Минимальная сторона треугольника на бумаге, мм","paper",weld.MinimumSectionSizePaperMm>0?weld.MinimumSectionSizePaperMm.Value:1.2);
            Action paper=()=>form.EnabledField("paper",form.Get("drawing")=="paper"&&weld.EndSectionAnchor==null);
            form.Changed("drawing",paper);paper();form.EnabledField("drawing",weld.EndSectionAnchor==null);
            if(!weld.SectionOnly)
                foreach(var key in new[]{"start","end"})
                {
                    var boundary=WeldBounds.LogicalBoundary(weld,key=="start");
                    form.Choice(key=="start"?"Начало участка":"Конец участка",key,new Dictionary<string,string>{{"keep",boundary==null?"Точка на исходной кромке":"Сохранить привязку к кромке"},{"edge","Выбрать ограничивающую кромку"},{"fixed","Оставить текущую долю на исходной кромке"}},"keep");
                    form.Number("Отступ внутрь шва от "+(key=="start"?"начала":"конца")+", мм",key+"Gap",boundary?.ClearanceMm??0);
                    form.Check("Продолжить прямую кромку до линии шва",key+"Extend",boundary?.ExtendEdge??true);
                    var field=key;Action enabled=()=>{
                        bool bound=form.Get(field)=="edge"||form.Get(field)=="keep"&&boundary!=null;
                        form.EnabledField(field+"Gap",bound);form.EnabledField(field+"Extend",bound);
                    };
                    form.Changed(field,enabled);enabled();
                }
            if(!weld.SectionOnly&&ModelWelds.IsModelSource(weld.SourceKey))
                form.Number("Графический отступ от препятствия, мм","obstacleGap",weld.ObstacleClearanceMm??0);
            var previous=form.ValidateFields;
            form.ValidateFields=()=>{
                previous?.Invoke();
                if(!weld.SectionOnly&&ModelWelds.IsModelSource(weld.SourceKey))
                {double value=form.Value("obstacleGap");if(double.IsNaN(value)||double.IsInfinity(value)||value<0||value>10000)throw new InvalidOperationException("Отступ должен быть от 0 до 10000 мм.");}
                if(form.Get("drawing")=="paper")
                {double value=form.Value("paper");if(double.IsNaN(value)||double.IsInfinity(value)||value<=0||value>20)throw new InvalidOperationException("Минимальное изображение должно быть положительным и не более 20 мм на бумаге.");}
                if(!weld.SectionOnly)foreach(var field in new[]{"startGap","endGap"})
                {double value=form.Value(field);if(double.IsNaN(value)||double.IsInfinity(value)||value<0||value>10000)throw new InvalidOperationException("Отступ должен быть от 0 до 10000 мм.");}
            };
        }
        static bool PickBoundary(Document doc,AssemblyMark mark,IList<ParametricProjection.Curve2> raw,Matrix3d toLocal,string prompt,out ViewAnchor anchor)
        {
            anchor=null;var p=doc.Editor.GetPoint("\n"+prompt);if(p.Status!=PromptStatus.OK)return false;
            var point=p.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem).TransformBy(toLocal);
            var candidates=ViewAnnotations.SnapCandidates(ViewLineOverrides.Chain(raw),point.X,point.Y,Tolerance(),false,false,false);
            if(candidates.Count==0)throw new InvalidOperationException("Ограничивающая кромка не найдена на этом виде.");
            int selected=0;
            if(candidates.Count>1)
            {
                var options=new Dictionary<string,string>();
                for(int i=0;i<candidates.Count;i++)
                {
                    var inst=mark.Instances.Single(x=>x.Id==candidates[i].Anchor.InstanceId);var part=mark.Parts.Single(x=>x.Id==inst.PartId);
                    options.Add(i.ToString(),part.Name+" поз. "+part.Position+" ["+inst.Id.ToString("N").Substring(0,6)+"]");
                }
                using(var form=new Fields("Ограничивающая кромка"))
                {form.Choice("Деталь","edge",options,"0");if(AcApp.ShowModalDialog(form)!=DialogResult.OK)return false;selected=int.Parse(form.Get("edge"));}
            }
            anchor=candidates[selected].Anchor;
            if(anchor.Kind!=ViewAnchorKind.EdgePoint)throw new InvalidOperationException("Укажите точку на кромке, а не центр или пересечение.");
            var rule=ArrayAnchors.Owner(mark,anchor.InstanceId);
            if(rule!=null)
            {
                int cell=ArrayAnchors.Cells(rule).IndexOf(anchor.InstanceId),columns=ArrayAnchors.Columns(rule);
                anchor=ArrayAnchors.Bind(anchor,rule,ArrayAnchorRole.Cell,ArrayAnchorRole.Cell,cell%columns,cell/columns);
            }
            return true;
        }
        internal static bool ReadPresentation(Document doc,Fields form,AssemblyMark mark,ViewWeldOverlay weld,IList<ParametricProjection.Curve2> raw,Matrix3d toLocal)
        {
            weld.MinimumSectionSizePaperMm=form.Get("drawing")=="node"?(double?)null:form.Get("drawing")=="actual"?0:form.Value("paper");
            if(!weld.SectionOnly)
            {
                // Freeze the current resolved positions when removing bindings.
                var resolved=WeldBounds.TryResolve(weld,raw,mark,out var current)?current:null;
                foreach(var key in new[]{"start","end"})
                {
                    var boundary=WeldBounds.LogicalBoundary(weld,key=="start");
                    if(form.Get(key)=="edge")
                    {
                        doc.Editor.WriteMessage("\nОграничивающую кромку выбирайте на исходном виде, где нанесён участок шва.");
                        if(!PickBoundary(doc,mark,raw,toLocal,(key=="start"?"Начало":"Конец")+": укажите ограничивающую кромку возле нужного пересечения: ",out var edge))return false;
                        if(edge.InstanceId==weld.InstanceId&&edge.SourceKey==weld.SourceKey)throw new InvalidOperationException("Ограничивающая кромка должна отличаться от кромки шва.");
                        boundary=new WeldBoundary{Edge=edge};
                    }
                    if(form.Get(key)=="fixed")
                    {
                        if(boundary!=null&&resolved==null)throw new InvalidOperationException("Граница не разрешена. Сначала выберите новую кромку.");
                        if(resolved!=null){if((key=="start")!=weld.ReverseBoundaryLabels)weld.From=resolved.From;else weld.To=resolved.To;}boundary=null;
                    }
                    if(boundary!=null){boundary.ClearanceMm=form.Value(key+"Gap");boundary.ExtendEdge=form.Checked(key+"Extend");}
                    WeldBounds.SetLogicalBoundary(weld,key=="start",boundary);
                }
                if((weld.StartBoundary!=null||weld.EndBoundary!=null)&&!WeldBounds.TryResolve(weld,raw,mark,out _,out var reason))
                {Diagnostics.Step("Проверка привязки шва: "+reason);throw new InvalidOperationException(reason);}
            }
            if(!weld.SectionOnly&&ModelWelds.IsModelSource(weld.SourceKey))weld.ObstacleClearanceMm=form.Value("obstacleGap");
            ViewWelds.Validate(weld);
            if(weld.StartBoundary!=null||weld.EndBoundary!=null||weld.MinimumSectionSizePaperMm.HasValue)mark.Schema=Math.Max(mark.Schema,25);
            if(weld.ReverseBoundaryLabels||weld.StartBoundary?.ExtendEdge==true||weld.EndBoundary?.ExtendEdge==true)mark.Schema=Math.Max(mark.Schema,26);
            return true;
        }
        internal static bool ConfigurePresentation(Document doc,AssemblyMark mark,ViewWeldOverlay weld,IList<ParametricProjection.Curve2> raw,Matrix3d toLocal)
        {
            while(true)
            using(var form=new Fields("Границы и изображение шва"))
            {
                var candidate=KotNode.Core.Json.Copy(weld);
                PresentationFields(form,candidate);if(AcApp.ShowModalDialog(form)!=DialogResult.OK)return false;
                try
                {
                    if(!ReadPresentation(doc,form,mark,candidate,raw,toLocal))return false;
                    weld.MinimumSectionSizePaperMm=candidate.MinimumSectionSizePaperMm;weld.ObstacleClearanceMm=candidate.ObstacleClearanceMm;
                    weld.From=candidate.From;weld.To=candidate.To;
                    weld.StartBoundary=candidate.StartBoundary;weld.EndBoundary=candidate.EndBoundary;return true;
                }
                catch(InvalidOperationException ex)
                {doc.Editor.WriteMessage("\nПривязка не применена: "+ex.Message+"\nПовторите выбор границы или нажмите Отмена.");}
            }
        }
    }
}
