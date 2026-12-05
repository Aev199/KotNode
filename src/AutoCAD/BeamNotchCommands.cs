using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using KotNode.Core;
using ModelJson=KotNode.Core.Json;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
[assembly: CommandClass(typeof(KotNode.AutoCAD.BeamNotchCommands))]
namespace KotNode.AutoCAD
{
    public sealed class BeamNotchCommands
    {
        [CommandMethod("NABEAMNOTCH",CommandFlags.Modal)]
        public void EditNotch()
        {
            var doc=AcApp.DocumentManager.MdiActiveDocument;if(doc==null)return;Diagnostics.Begin("NABEAMNOTCH");
            try
            {
                using(var tr=doc.Database.TransactionManager.StartTransaction())
                {
                    var mark=AssemblyDrawing.Load(doc.Database,tr);if(mark==null)throw new InvalidOperationException("Создайте или вставьте узел.");
                    var refs=AssemblyDrawing.Synchronize(doc.Database,tr,mark);
                    var pick=doc.Editor.GetEntity("\nВыберите исходный 3D-двутавр активного узла: ");if(pick.Status!=PromptStatus.OK)return;
                    var selected=refs.FirstOrDefault(p=>p.Value.ObjectId==pick.ObjectId);
                    if(selected.Value==null)throw new InvalidOperationException("Выберите исходную деталь активного узла.");
                    var inst=mark.Instances.Single(i=>i.Id==selected.Key);var part=ModelJson.Copy(mark.Parts.Single(p=>p.Id==inst.PartId));
                    if(part.Kind!=PartKind.IBeam)throw new InvalidOperationException("Местный вырез полки доступен только для двутавра.");
                    var original=ModelJson.Copy(part.FlangeNotches??new List<BeamFlangeNotch>());
                    string selection="New";
                    if(original.Count>0)
                    {
                        using(var choose=new Fields("Выбор местного выреза"))
                        {
                            var items=new Dictionary<string,string>{{"New","Добавить вырез"}};
                            for(int i=0;i<original.Count;i++)
                            {
                                var cut=original[i];
                                items.Add(cut.Id.ToString(),"Вырез "+(i+1)+" — "+cut.Wing+", "+(cut.FromStart?"Start":"End")+
                                    (cut.OpenAtEnd?", открыт к торцу":""));
                            }
                            choose.Choice("Вырез","cut",items,"New");if(AcApp.ShowModalDialog(AcApp.MainWindow.Handle,choose,false)!=DialogResult.OK)return;selection=choose.Get("cut");
                        }
                    }
                    var current=selection=="New"?new BeamFlangeNotch{Length=100,Width=Math.Min(20,((part.IBeam.Width-part.IBeam.WebThickness)/2-part.IBeam.RootRadius)/2)}:ModelJson.Copy(original.Single(c=>c.Id==Guid.Parse(selection)));
                    string prefix=BeamFlangeNotches.BindingPrefix(current.Id);
                    Func<string,double,string> expression=(property,value)=>(mark.Bindings??new List<PartBinding>()).LastOrDefault(b=>b.PartId==part.Id&&b.Property==prefix+property)?.Formula??value.ToString("0.###",CultureInfo.InvariantCulture);
                    using(var f=new Fields("Местный вырез свободного края полки"))
                    {
                        f.Choice("Действие","action",new Dictionary<string,string>{{"Apply","Применить"},{"Remove","Удалить выбранный вырез"}},"Apply");
                        f.Choice("Полка и край (локальные X/Y)","wing",new Dictionary<string,string>{{"UpperPositive","Верхняя полка, край +X"},{"UpperNegative","Верхняя полка, край -X"},{"LowerPositive","Нижняя полка, край +X"},{"LowerNegative","Нижняя полка, край -X"}},current.Wing.ToString());
                        f.Choice("Торец для отсчёта вдоль оси Z","end",new Dictionary<string,string>{{"Start","Начало (Start)"},{"End","Конец (End)"}},current.FromStart?"Start":"End");
                        f.Choice("Форма выреза","mode",new Dictionary<string,string>{{"Local","Местный, от заготовки"},{"Open","Открытый к фактическому торцу"}},current.OpenAtEnd?"Open":"Local");
                        f.TextField("Длина вдоль Z, для открытого — за косым торцом, мм / формула","length",expression("Length",current.Length));
                        f.TextField("Ширина от края полки, мм / формула","width",expression("Width",current.Width));
                        f.TextField("Отступ от торца заготовки, мм / формула","offset",expression("Offset",current.Offset));
                        Action updateOffset=()=>f.EnabledField("offset",f.Get("mode")!="Open");
                        f.Changed("mode",updateOffset);updateOffset();
                        f.ValidateFields=()=>{
                            part.FlangeNotches=ModelJson.Copy(original);part.FlangeNotches.RemoveAll(c=>c.Id==current.Id);
                            if(f.Get("action")!="Remove")
                            {
                                var values=ParametricEngine.EvaluateParameters(mark.Parameters);
                                bool open=f.Get("mode")=="Open";
                                part.FlangeNotches.Add(new BeamFlangeNotch{Id=current.Id,Wing=(BeamWing)Enum.Parse(typeof(BeamWing),f.Get("wing")),FromStart=f.Get("end")=="Start",
                                    OpenAtEnd=open,Length=FormulaEngine.Evaluate(f.Get("length"),values),Width=FormulaEngine.Evaluate(f.Get("width"),values),
                                    Offset=open?0:FormulaEngine.Evaluate(f.Get("offset"),values)});
                            }
                            part.Validate();
                        };
                        if(AcApp.ShowModalDialog(AcApp.MainWindow.Handle,f,false)!=DialogResult.OK)return;
                        if(mark.Bindings==null)mark.Bindings=new List<PartBinding>();
                        mark.Bindings.RemoveAll(b=>b.PartId==part.Id&&(b.Property??"").StartsWith(prefix,StringComparison.Ordinal));
                        if(f.Get("action")!="Remove")foreach(var pair in new[]{new[]{"Length","length"},new[]{"Width","width"},new[]{"Offset","offset"}})
                            if(pair[0]!="Offset"||f.Get("mode")!="Open")
                                mark.Bindings.Add(new PartBinding{PartId=part.Id,Property=prefix+pair[0],Formula=f.Get(pair[1]).Trim()});
                        mark.ReplaceDefinition(part.Id,part);
                    }
                    AssemblyViews.UpgradeReferences(doc.Database,tr,mark,refs);
                    ParametricCommands.ApplySolvedMark(doc.Database,tr,mark,refs,ParametricEngine.Solve(mark));tr.Commit();
                    doc.Editor.WriteMessage("\nМестный вырез обновлён для всех экземпляров позиции. Масса — по исходной заготовке. Для независимого двутавра используйте NADETACH.");
                }
                doc.TransactionManager.QueueForGraphicsFlush();doc.Editor.Regen();AssemblyCommands.RefreshPalette(doc);
            }
            catch(System.Exception ex){var log=Diagnostics.Write(ex);doc.Editor.WriteMessage("\nВырез полки: "+ex.Message+"\nЖурнал: "+log);}
        }
    }
}
