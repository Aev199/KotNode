using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Runtime;
using KotNode.Core;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
using Font=System.Drawing.Font;
using FlowDirection=System.Windows.Forms.FlowDirection;
using ModelJson=KotNode.Core.Json;
[assembly: CommandClass(typeof(KotNode.AutoCAD.ParametricCommands))]

namespace KotNode.AutoCAD
{
    // Stage 8: Interactive Parameters & Formulas editor + full parametric rebuild (3D + views + tables).
    public sealed class ParametricCommands
    {
        internal static void ApplySolvedMark(Database db,Transaction tr,AssemblyMark mark,Dictionary<Guid,BlockReference> refs,SolveReport report)
        {
            // Remove erased array instances
            foreach(var remId in report.RemovedInstances)
            {
                if(refs.TryGetValue(remId,out var br)&&!br.IsErased)
                {
                    if(!br.IsWriteEnabled)br.UpgradeOpen();
                    br.Erase();
                    refs.Remove(remId);
                }
            }
            // Rebuild geometry definitions for all parts and update placements
            var geomByPart=new Dictionary<Guid,ObjectId>();
            foreach(var part in mark.Parts)
                geomByPart[part.Id]=AssemblyDrawing.Geometry(db,tr,part);
            foreach(var inst in mark.Instances)
            {
                if(refs.TryGetValue(inst.Id,out var br))
                {
                    AssemblyDrawing.Replace(br,geomByPart[inst.PartId]);
                    AssemblyDrawing.Move(br,inst.Placement);
                    br.Visible=ArrayExclusions.IsActive(mark,inst.Id);
                    br.RecordGraphicsModified(true);
                }
                else
                {
                    refs[inst.Id]=AssemblyDrawing.Insert(db,tr,mark,inst,geomByPart[inst.PartId]);
                }
            }
            AssemblyDrawing.Synchronize(db,tr,mark);
            AssemblyViews.Update(db,tr,mark,refs);
            AssemblyTableDrawing.UpdateMarkTables(db,tr,mark);
            AssemblyDrawing.Save(db,tr,mark);
        }

        static void RepeatArrayWelds(Database db,Transaction tr,AssemblyMark before,AssemblyMark after)
        {
            foreach(var entry in AssemblyViews.Find(db,tr,after).Where(e=>e.Data.ParametricPrototype&&!e.Data.ManualSnapshot))
                if(ArrayWeldAnnotations.Update(before,after,entry.Data.Welds,entry.Data.Leaders))
                    AssemblyViews.Save(entry.Reference,tr,entry.Data);
        }

        internal static SolveReport ApplyParameterDraft(Database db,Transaction tr,AssemblyMark mark,AssemblyMark draft,Dictionary<Guid,BlockReference> refs)
        {
            AssemblyViews.UpgradeReferences(db,tr,mark,refs);
            var before=ModelJson.Copy(mark);
            // The dialog can solve the draft before applying it, including its
            // dormant array-slot history. Transfer the corresponding schema too.
            mark.Schema=Math.Max(mark.Schema,draft.Schema);
            var removed=mark.Instances.Where(i=>!draft.Instances.Any(d=>d.Id==i.Id)).Select(i=>i.Id).ToList();
            mark.Instances.RemoveAll(i=>removed.Contains(i.Id));
            mark.Parameters=draft.Parameters;
            mark.Bindings=draft.Bindings;
            mark.PolygonBindings=draft.PolygonBindings;
            mark.PlateFits=draft.PlateFits;
            mark.RebarBindings=draft.RebarBindings;
            if(RebarPathFormulas.HasBindings(mark))mark.Schema=Math.Max(mark.Schema,13);
            mark.PlacementRules=draft.PlacementRules;
            if(mark.PlacementRules.Any(r=>r.Kind==PlacementRuleKind.RectangularArray))mark.Schema=Math.Max(mark.Schema,14);
            var report=ParametricEngine.Solve(mark);
            report.RemovedInstances.AddRange(removed);
            RepeatArrayWelds(db,tr,before,mark);
            ApplySolvedMark(db,tr,mark,refs,report);
            return report;
        }

        [CommandMethod("NASOLVE",CommandFlags.Modal)]
        public void SolveNow()
        {
            Diagnostics.Begin("NASOLVE");
            var doc=AcApp.DocumentManager.MdiActiveDocument;
            if(doc==null)return;
            try
            {
                SolveReport report;
                using(var tr=doc.Database.TransactionManager.StartTransaction())
                {
                    var m=AssemblyDrawing.Load(doc.Database,tr);
                    if(m==null)throw new InvalidOperationException("В текущем DWG нет марки.");
                    var refs=AssemblyDrawing.Synchronize(doc.Database,tr,m);
                    AssemblyViews.UpgradeReferences(doc.Database,tr,m,refs);
                    var before=ModelJson.Copy(m);
                    report=ParametricEngine.Solve(m);
                    RepeatArrayWelds(doc.Database,tr,before,m);
                    ApplySolvedMark(doc.Database,tr,m,refs,report);
                    tr.Commit();
                }
                doc.TransactionManager.QueueForGraphicsFlush();
                doc.Editor.Regen();
                AssemblyCommands.RefreshPalette(doc);
                doc.Editor.WriteMessage("\nПараметры пересчитаны: деталей обновлено "+report.UpdatedParts+", положений "+report.UpdatedInstances+", добавлено "+report.AddedInstances.Count+", удалено "+report.RemovedInstances.Count+".");
            }
            catch(System.Exception ex)
            {
                var log=Diagnostics.Write(ex);
                doc.Editor.WriteMessage("\nПараметры: "+ex.Message+"\nЖурнал: "+log);
            }
        }

        [CommandMethod("NAPARAMS",CommandFlags.Modal)]
        public void EditParameters()
        {
            Diagnostics.Begin("NAPARAMS");
            var doc=AcApp.DocumentManager.MdiActiveDocument;
            if(doc==null)return;
            var trace=Diagnostics.EnableLiveTrace("NAPARAMS");
            if(trace!=null)doc.Editor.WriteMessage("\nОткрытие параметров. Журнал: "+trace);
            try
            {
                Diagnostics.Step("Чтение сохранённой марки без обхода DWG");
                AssemblyMark draft;
                using(var tr=doc.Database.TransactionManager.StartTransaction())
                {
                    var m=AssemblyDrawing.Load(doc.Database,tr);
                    if(m==null)throw new InvalidOperationException("Создайте марку командой NANEW.");
                    Diagnostics.Step("Копирование модели параметров");
                    draft=ModelJson.Copy(m);
                    tr.Commit();
                }
                Diagnostics.Step("Создание окна параметров");
                using(var dlg=new ParametersDialog(draft))
                {
                    Diagnostics.Step("Показ окна с владельцем AutoCAD без восстановления позиции");
                    if(AcApp.ShowModalDialog(AcApp.MainWindow.Handle,dlg,false)!=DialogResult.OK)
                    {Diagnostics.Step("Редактирование отменено");return;}
                }
                Diagnostics.Step("Применение параметров и синхронизация DWG");
                SolveReport report;
                using(var tr=doc.Database.TransactionManager.StartTransaction())
                {
                    var m=AssemblyDrawing.Load(doc.Database,tr);
                    if(m==null)throw new InvalidOperationException("Марка не найдена.");
                    var refs=AssemblyDrawing.Synchronize(doc.Database,tr,m);
                    report=ApplyParameterDraft(doc.Database,tr,m,draft,refs);
                    tr.Commit();
                }
                doc.TransactionManager.QueueForGraphicsFlush();
                doc.Editor.Regen();
                AssemblyCommands.RefreshPalette(doc);
                doc.Editor.WriteMessage("\nПараметры и модель обновлены (деталей: "+report.UpdatedParts+", массивов/привязок: "+report.UpdatedInstances+").");
            }
            catch(System.Exception ex)
            {
                var log=Diagnostics.Write(ex);
                doc.Editor.WriteMessage("\nПараметры: "+ex.Message+"\nЖурнал: "+log);
            }
            finally{Diagnostics.EndLiveTrace();}
        }
    }

}
