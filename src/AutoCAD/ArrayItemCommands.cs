using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using KotNode.Core;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
[assembly: CommandClass(typeof(KotNode.AutoCAD.ArrayItemCommands))]
namespace KotNode.AutoCAD
{
    public sealed class ArrayItemCommands
    {
        [CommandMethod("NAARRAYEXCLUDE",CommandFlags.Modal)]
        public void Exclude()=>Run(true);
        [CommandMethod("NAARRAYITEMS",CommandFlags.Modal)]
        public void EditItems()=>Run(false);
        void Run(bool pick)
        {
            var doc=AcApp.DocumentManager.MdiActiveDocument;if(doc==null)return;
            Diagnostics.Begin(pick?"NAARRAYEXCLUDE":"NAARRAYITEMS");
            try
            {
                using(var tr=doc.Database.TransactionManager.StartTransaction())
                {
                    var mark=AssemblyDrawing.Load(doc.Database,tr);if(mark==null)throw new InvalidOperationException("Нет активного узла.");
                    var refs=AssemblyDrawing.Synchronize(doc.Database,tr,mark);
                    var draft=KotNode.Core.Json.Copy(mark);bool changed=false;
                    if(pick)
                    {
                        while(true)
                        {
                            var selection=doc.Editor.GetEntity(new PromptEntityOptions("\nВыберите элемент массива в 3D или его кромку на виде (Enter — применить): "){AllowNone=true});
                            if(selection.Status==PromptStatus.None)break;if(selection.Status!=PromptStatus.OK)return;
                            var entity=tr.GetObject(selection.ObjectId,OpenMode.ForRead) as BlockReference;
                            var tag=entity==null?null:AssemblyDrawing.Tag(entity,tr);
                            Guid instance=tag?.MarkId==mark.Id?tag.InstanceId:Guid.Empty;
                            if(instance==Guid.Empty)
                            {
                                var view=AssemblyViews.Find(doc.Database,tr,mark).SingleOrDefault(v=>v.Reference.ObjectId==selection.ObjectId);
                                if(view!=null)
                                {
                                    if(AssemblyViews.IsStale(view.Data,AssemblyViews.Signature(mark)))throw new InvalidOperationException("Сначала обновите вид через NAUPDATEVIEWS.");
                                    var local=selection.PickedPoint.TransformBy(view.Reference.BlockTransform.Inverse());
                                    var chains=ParametricViewDrawing.ComputeChains(mark,view.Data).Where(c=>ArrayAnchors.Owner(mark,c.InstanceId)!=null).ToList();
                                    var hit=ViewLineOverrides.Pick(chains,local.X,local.Y,Math.Max(3,Convert.ToDouble(AcApp.GetSystemVariable("VIEWSIZE"))*.012));
                                    if(hit!=null)instance=hit.Chain.InstanceId;
                                }
                            }
                            if(instance==Guid.Empty||ArrayAnchors.Owner(draft,instance)==null){doc.Editor.WriteMessage("\nЭлемент массива не найден. Выберите кромку нужной косынки.");continue;}
                            ArrayExclusions.Set(draft,instance,true);changed=true;
                            doc.Editor.WriteMessage("\nМесто отмечено для исключения. Угловой/линейный шаг остальных мест сохранится.");
                        }
                    }
                    else
                    {
                        var arrays=draft.PlacementRules.Where(r=>PlacementArrays.IsArray(r.Kind)).ToList();
                        if(arrays.Count==0)throw new InvalidOperationException("В активном узле нет массивов.");
                        var names=new Dictionary<string,string>();
                        for(int i=0;i<arrays.Count;i++)
                        {
                            var source=draft.Instances.Single(x=>x.Id==arrays[i].TargetInstanceId);
                            names.Add(i.ToString(),draft.Parts.Single(p=>p.Id==source.PartId).Name+" / "+arrays[i].Kind+" ["+arrays[i].Id.ToString("N").Substring(0,6)+"]");
                        }
                        using(var form=new Fields("Исключённые места массива — восстановление"))
                        {
                            form.Choice("Массив","array",names,"0");
                            form.TextField("Исключения с 1: 1;5 или сетка 1:1;3:2","cells",ArrayExclusions.Format(arrays[0]));
                            form.Changed("array",()=>form.Set("cells",ArrayExclusions.Format(arrays[int.Parse(form.Get("array"))])));
                            form.ReadOnlyText("Правило","info","Количество означает число исходных мест, включая исключённые. Оставшиеся детали сохраняют исходный шаг. Удалите номер из списка для восстановления; пустой список восстанавливает все места. Исключения вне уменьшенного массива сохраняются до его увеличения.");
                            form.ValidateFields=()=>ArrayExclusions.Parse(form.Get("cells"),arrays[int.Parse(form.Get("array"))].Kind==PlacementRuleKind.RectangularArray);
                            if(AcApp.ShowModalDialog(AcApp.MainWindow.Handle,form,false)!=DialogResult.OK)return;
                            var rule=arrays[int.Parse(form.Get("array"))];rule.ExcludedCells=ArrayExclusions.Parse(form.Get("cells"),rule.Kind==PlacementRuleKind.RectangularArray);
                            draft.Schema=Math.Max(draft.Schema,21);changed=true;
                        }
                    }
                    if(!changed)return;
                    ParametricCommands.ApplyParameterDraft(doc.Database,tr,mark,draft,refs);tr.Commit();
                }
                doc.TransactionManager.QueueForGraphicsFlush();doc.Editor.Regen();AssemblyCommands.RefreshPalette(doc);
            }
            catch(System.Exception ex){var log=Diagnostics.Write(ex);doc.Editor.WriteMessage("\nМассив: "+ex.Message+"\nЖурнал: "+log);}
        }
    }
}
