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
        [CommandMethod("NALINEFIX",CommandFlags.Modal)]
        public void RepairLineScope()=>RunSafe("NALINEFIX",doc=>{
            var picked=doc.Editor.GetEntity("\nВыберите вид для уточнения области ручных правок: ");if(picked.Status!=PromptStatus.OK)return;
            using(var tr=doc.Database.TransactionManager.StartTransaction())
            {
                var mark=AssemblyDrawing.Load(doc.Database,tr);if(mark==null)throw new InvalidOperationException("Нет активного узла.");
                var refs=AssemblyDrawing.Synchronize(doc.Database,tr,mark);
                var entry=AssemblyViews.Find(doc.Database,tr,mark).SingleOrDefault(e=>e.Reference.ObjectId==picked.ObjectId);
                if(entry==null||entry.Data.ManualSnapshot)throw new InvalidOperationException("Выберите параметрический вид активного узла.");
                var rules=entry.Data.LineOverrides??new List<ViewLineOverride>();
                if(rules.Count==0){doc.Editor.WriteMessage("\nНа виде нет ручных правок линий.");return;}
                var choices=new Dictionary<string,string>();
                for(int i=0;i<rules.Count;i++)
                {
                    var rule=rules[i];var instance=mark.Instances.FirstOrDefault(x=>x.Id==rule.InstanceId);
                    var part=instance==null?null:mark.Parts.FirstOrDefault(p=>p.Id==instance.PartId);
                    choices.Add(i.ToString(),$"{i+1}. {part?.Name} {rule.Mode} / {rule.Scope} [{rule.From:0.###}–{rule.To:0.###}] {rule.SourceKey}");
                }
                choices.Add("all","Все правила Suppressed этого вида");
                using(var form=new Fields("Область ручной правки — восстановление старых записей"))
                {
                    form.Choice("Правило / набор","target",choices,"0");
                    form.Choice("Область","scope",new Dictionary<string,string>{{"Keep","Оставить без изменений"},{"Segment","Segment — текущий связный отрезок"},{"Fragment","Fragment — точный сохранённый диапазон"},{"Edge","Edge — вся исходная кромка"}},"Keep");
                    form.Choice("Исходное изображение (для Segment)","state",new Dictionary<string,string>{{"Visible","Видимая линия"},{"Hidden","Невидимая линия"},{"Cut","Кромка разреза"}},"Visible");
                    form.ReadOnlyText("Пояснение","info","В старых записях режим Segment/Fragment не записывался. Выберите исходный смысл явно. Segment следует за границами текущего отрезка, Fragment сохраняет точные доли кромки, Edge скрывает всю кромку. Не переводите намеренные фрагменты в Segment или Edge.");
                    if(AcApp.ShowModalDialog(AcApp.MainWindow.Handle,form,false)!=DialogResult.OK||form.Get("scope")=="Keep")return;
                    var scope=(ViewLineScope)Enum.Parse(typeof(ViewLineScope),form.Get("scope"));
                    var selected=form.Get("target")=="all"?rules.Where(r=>r.Mode==ViewLineMode.Suppressed):new[]{rules[int.Parse(form.Get("target"))]};
                    foreach(var rule in selected)
                    {
                        rule.Scope=scope;rule.SelectedHidden=form.Get("state")=="Hidden";rule.SelectedCut=form.Get("state")=="Cut";
                        if(scope==ViewLineScope.Edge){rule.From=0;rule.To=1;}
                    }
                }
                mark.Schema=Math.Max(mark.Schema,20);
                AssemblyViews.Rebuild(doc.Database,tr,mark,refs,entry);AssemblyDrawing.Save(doc.Database,tr,mark);tr.Commit();
            }
            doc.TransactionManager.QueueForGraphicsFlush();doc.Editor.Regen();AssemblyCommands.RefreshPalette(doc);
        });
    }
}
