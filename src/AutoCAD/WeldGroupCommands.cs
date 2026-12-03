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
    public sealed partial class WeldCommands
    {
        [CommandMethod("NAWELDDELETE",CommandFlags.Modal)]
        public void DeleteSelected()=>Manage(false,false);
        [CommandMethod("NAWELDGROUP",CommandFlags.Modal)]
        public void GroupSelected()=>Manage(true,false);
        [CommandMethod("NAWELDGROUPDELETE",CommandFlags.Modal)]
        public void DeleteGroup()=>Manage(false,true);
        void Manage(bool join,bool wholeGroup)
        {
            var doc=AcApp.DocumentManager.MdiActiveDocument;if(doc==null)return;
            Diagnostics.Begin(join?"NAWELDGROUP":wholeGroup?"NAWELDGROUPDELETE":"NAWELDDELETE");
            try
            {
                using(var tr=doc.Database.TransactionManager.StartTransaction())
                {
                    var mark=Load(doc,tr,out var refs);
                    var views=AssemblyViews.Find(doc.Database,tr,mark);
                    if(!join)
                    {
                        var mode=new PromptKeywordOptions("\nУдаление шва [View/Model] <View>: "){AllowNone=true};
                        mode.Keywords.Add("View");mode.Keywords.Add("Model");mode.Keywords.Default="View";
                        var selected=doc.Editor.GetKeywords(mode);
                        if(selected.Status!=PromptStatus.OK&&selected.Status!=PromptStatus.None)return;
                        if(selected.StringResult=="Model")
                        {
                            var selection=doc.Editor.GetEntity("\nВыберите 3D-шов: ");
                            if(selection.Status!=PromptStatus.OK)return;
                            var pair=mark.WeldConnectionRules.Where(r=>r.ModelPath!=null).SelectMany(r=>WeldConnections.Resolve(mark,r))
                                .FirstOrDefault(c=>ModelWeldDrawing.Contains(doc.Database,tr,c,selection.ObjectId));
                            if(pair==null)throw new InvalidOperationException("Выберите 3D-шов активного узла.");
                            foreach(var view in views)ViewAnnotationDrawing.CaptureOffsets(doc.Database,tr,view);
                            if(!RemoveModelWeld(doc.Editor,mark,views,pair,wholeGroup))return;
                            foreach(var view in views)AssemblyViews.Save(view.Reference,tr,view.Data);
                            AssemblyViews.Update(doc.Database,tr,mark,refs);
                            AssemblyDrawing.Save(doc.Database,tr,mark);tr.Commit();
                            Finish(doc);doc.Editor.WriteMessage("\n3D-шов удалён на всех представлениях.");return;
                        }
                    }
                    var all=views.SelectMany(v=>WeldContext.All(mark,v.Data)).ToList();
                    var picked=new HashSet<Guid>();
                    do
                    {
                        var point=doc.Editor.GetPoint(new PromptPointOptions(join?"\nВыберите шов для группы (Enter — создать группу, Esc — отмена): ":"\nВыберите шов для удаления: "){AllowNone=join});
                        if(point.Status==PromptStatus.None&&join)break;
                        if(point.Status!=PromptStatus.OK)return;
                        var hit=WeldContext.Pick(doc.Database,tr,mark,point.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem),Tolerance());
                        if(hit==null){doc.Editor.WriteMessage("\nШов не найден.");continue;}
                        picked.Add(hit.Source.Weld.Id);doc.Editor.WriteMessage("\nВыбрано швов: "+picked.Count);
                    }while(join||picked.Count==0);
                    if(picked.Count==0)return;
                    foreach(var view in views)ViewAnnotationDrawing.CaptureOffsets(doc.Database,tr,view);
                    if(join)
                    {
                        var first=WeldCatalog.Effective(mark,all.First(w=>picked.Contains(w.Id)));
                        using(var form=new Fields("Группа швов — общий тип и катет"))
                        {
                            form.TextField("Название группы","name","Группа швов");
                            form.Number("Общий катет k, мм","leg",first.LegMm);
                            form.Choice("Общий тип","style",new Dictionary<string,string>{{"Site","Монтажный"},{"Factory","Заводской"}},first.Style.ToString());
                            form.ReadOnlyText("Состав","info","Включаются все изображения уже связанных швов. Видимость и положение каждого изображения сохраняются.");
                            form.ValidateFields=()=>{var d=new WeldDefinition{LegMm=form.Value("leg"),Style=(ViewWeldStyle)Enum.Parse(typeof(ViewWeldStyle),form.Get("style"))};d.Validate();};
                            if(AcApp.ShowModalDialog(AcApp.MainWindow.Handle,form,false)!=DialogResult.OK)return;
                            WeldGroups.Join(mark,all,picked,form.Get("name"),form.Value("leg"),(ViewWeldStyle)Enum.Parse(typeof(ViewWeldStyle),form.Get("style")));
                        }
                    }
                    else
                    {
                        var ids=WeldGroups.RemovalIds(all,picked.First(),wholeGroup);
                        if(wholeGroup)
                        {
                            var confirm=new PromptKeywordOptions("\nУдалить всю группу (изображений: "+ids.Count+") и её выноски? [Yes/No] <No>: "){AllowNone=true};
                            confirm.Keywords.Add("Yes");confirm.Keywords.Add("No");confirm.Keywords.Default="No";
                            var answer=doc.Editor.GetKeywords(confirm);if(answer.Status!=PromptStatus.OK||answer.StringResult!="Yes")return;
                        }
                        var removedRules=new HashSet<Guid>(wholeGroup?all.Where(w=>ids.Contains(w.Id)&&w.ConnectionRuleId!=Guid.Empty).Select(w=>w.ConnectionRuleId):Enumerable.Empty<Guid>());
                        var removedImages=all.Where(w=>ids.Contains(w.Id)&&w.ConnectionRuleId!=Guid.Empty).ToList();
                        var owners=views.SelectMany(v=>AnnotationRules.Members(v.Data.AnnotationRules).Select(m=>new{m.Id,View=v.Data.Id})).ToDictionary(x=>x.Id,x=>x.View);
                        foreach(var view in views)
                        {
                            view.Data.AnnotationRules?.RemoveAll(r=>removedRules.Contains(r.ConnectionRuleId));
                            foreach(var member in AnnotationRules.Members(view.Data.AnnotationRules))if(ids.Contains(member.Id))member.Suppressed=true;
                            view.Data.Welds?.RemoveAll(w=>ids.Contains(w.Id));
                            Func<ViewAnchor,bool> removed=a=>a!=null&&(ids.Contains(a.WeldId)||removedRules.Contains(a.WeldConnectionRuleId)||
                                removedImages.Any(w=>w.ConnectionRuleId==a.WeldConnectionRuleId&&w.ConnectionSlotKey==a.WeldConnectionSlot&&owners.TryGetValue(w.Id,out var owner)&&owner==view.Data.Id));
                            foreach(var leader in view.Data.Leaders??new List<ViewLeader>())
                            {
                                if(leader.TargetConnectionRuleId!=Guid.Empty&&!removedRules.Contains(leader.TargetConnectionRuleId))continue;
                                leader.ExtraTargets?.RemoveAll(a=>removed(a));
                                if(removed(leader.Target)&&(leader.ExtraTargets?.Count??0)>0)
                                {leader.Target=leader.ExtraTargets[0];leader.ExtraTargets.RemoveAt(0);}
                            }
                            view.Data.Leaders?.RemoveAll(l=>l.TargetConnectionRuleId!=Guid.Empty?removedRules.Contains(l.TargetConnectionRuleId):removed(l.Target));
                        }
                    }
                    if(!join&&wholeGroup)
                    {
                        var roots=new HashSet<Guid>(all.Where(w=>picked.Any(id=>all.First(s=>s.Id==id).DefinitionId==w.DefinitionId)).Select(w=>w.ConnectionRuleId));
                        mark.WeldConnectionRules?.RemoveAll(r=>roots.Contains(r.Id));
                    }
                    // Publish every modified view record before rebuilding any view, so
                    // cross-view section patches and leaders see one consistent state.
                    foreach(var view in views)AssemblyViews.Save(view.Reference,tr,view.Data);
                    AssemblyViews.Update(doc.Database,tr,mark,refs);
                    AssemblyDrawing.Save(doc.Database,tr,mark);tr.Commit();
                }
                Finish(doc);doc.Editor.WriteMessage(join?"\nГруппа создана. Общие свойства изменяются через NAWELDEDIT по любому её шву.":"\nВыбранные швы и связанные с ними выноски удалены.");
            }
            catch(System.Exception ex){var log=Diagnostics.Write(ex);doc.Editor.WriteMessage("\nШвы: "+ex.Message+"\nЖурнал: "+log);}
        }
    }
}
