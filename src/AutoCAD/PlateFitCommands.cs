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
[assembly: CommandClass(typeof(KotNode.AutoCAD.PlateFitCommands))]

namespace KotNode.AutoCAD
{
    public sealed class PlateFitCommands
    {
        static Guid? Pick(Document doc,Dictionary<Guid,BlockReference> refs,string prompt)
        {
            var pick=doc.Editor.GetEntity("\n"+prompt);if(pick.Status!=PromptStatus.OK)return null;
            var pair=refs.FirstOrDefault(p=>p.Value.ObjectId==pick.ObjectId);
            if(pair.Value==null)throw new InvalidOperationException("Выберите исходную 3D-деталь активного узла.");
            return pair.Key;
        }
        [CommandMethod("NAPLATEFIT",CommandFlags.Modal)]
        public void Fit()
        {
            var doc=AcApp.DocumentManager.MdiActiveDocument;if(doc==null)return;
            Diagnostics.Begin("NAPLATEFIT");
            try
            {
                if(!doc.Database.TileMode||doc.Database.Insunits!=UnitsValue.Millimeters)throw new InvalidOperationException("Откройте пространство модели в миллиметрах.");
                using(var tr=doc.Database.TransactionManager.StartTransaction())
                {
                    var mark=AssemblyDrawing.Load(doc.Database,tr);
                    if(mark==null)throw new InvalidOperationException("Создайте или вставьте узел.");
                    var refs=AssemblyDrawing.Synchronize(doc.Database,tr,mark);
                    var id=Pick(doc,refs,"Выберите контурное ребро с четырьмя исходными вершинами: ");if(!id.HasValue)return;
                    var target=mark.Instances.Single(i=>i.Id==id.Value);var part=mark.Parts.Single(p=>p.Id==target.PartId);
                    if(part.Kind!=PartKind.PolygonPlate||part.PolygonPlate.Outer.Count!=4)
                        throw new InvalidOperationException("Создайте ребро через NAPOLYPLATE: четыре вершины в порядке слева снизу, справа снизу, справа сверху, слева сверху. Обработки углов допускаются.");
                    var old=mark.PlateFits?.SingleOrDefault(r=>r.TargetInstanceId==id.Value);
                    var mode=new PromptKeywordOptions("\nПодгонка [Set/Clear] <Set>: ");mode.Keywords.Add("Set");mode.Keywords.Add("Clear");mode.Keywords.Default="Set";mode.AllowNone=true;
                    var answer=doc.Editor.GetKeywords(mode);if(answer.Status!=PromptStatus.OK&&answer.Status!=PromptStatus.None)return;
                    AssemblyViews.UpgradeReferences(doc.Database,tr,mark,refs);
                    if(answer.StringResult=="Clear")mark.PlateFits?.RemoveAll(r=>r.TargetInstanceId==id.Value);
                    else
                    {
                        var left=Pick(doc,refs,"Левая опора по локальному X ребра (лист, двутавр или труба): ");if(!left.HasValue)return;
                        var right=Pick(doc,refs,"Правая опора по локальному X ребра (лист, двутавр или труба): ");if(!right.HasValue)return;
                        var lp=mark.Parts.Single(p=>p.Id==mark.Instances.Single(i=>i.Id==left.Value).PartId);
                        var rp=mark.Parts.Single(p=>p.Id==mark.Instances.Single(i=>i.Id==right.Value).PartId);
                        var lf=PlateFits.SupportedFaces(lp).ToDictionary(face=>face.ToString(),SupportFaceOptions.Label);
                        var rf=PlateFits.SupportedFaces(rp).ToDictionary(face=>face.ToString(),SupportFaceOptions.Label);
                        using(var f=new Fields("Подгонка ребра между опорами"))
                        {
                            f.Choice("Левая поверхность","left",lf,old!=null&&lf.ContainsKey(old.LeftFace.ToString())?old.LeftFace.ToString():lf.Keys.First());
                            f.Choice("Правая поверхность","right",rf,old!=null&&rf.ContainsKey(old.RightFace.ToString())?old.RightFace.ToString():rf.Keys.First());
                            f.TextField("Низ по локальному Y, мм / формула","bottom",old?.Bottom??part.PolygonPlate.Outer.Min(p=>p.Y).ToString("R",System.Globalization.CultureInfo.InvariantCulture));
                            f.TextField("Верх по локальному Y, мм / формула","top",old?.Top??part.PolygonPlate.Outer.Max(p=>p.Y).ToString("R",System.Globalization.CultureInfo.InvariantCulture));
                            f.TextField("Смещение слева / зазор до трубы, мм","lo",old?.LeftOffset??"0");
                            f.TextField("Смещение справа / зазор до трубы, мм","ro",old?.RightOffset??"0");
                            f.ValidateFields=()=>{var values=ParametricEngine.EvaluateParameters(mark.Parameters);foreach(var key in new[]{"bottom","top","lo","ro"})FormulaEngine.Evaluate(f.Get(key),values);};
                            if(AcApp.ShowModalDialog(AcApp.MainWindow.Handle,f,false)!=DialogResult.OK)return;
                            mark.Schema=Math.Max(mark.Schema,35);if(mark.PlateFits==null)mark.PlateFits=new List<PlateFitRule>();
                            mark.PlateFits.RemoveAll(r=>r.TargetInstanceId==id.Value);
                            mark.PlateFits.Add(new PlateFitRule{Id=old?.Id??Guid.NewGuid(),TargetInstanceId=id.Value,LeftInstanceId=left.Value,RightInstanceId=right.Value,
                                LeftFace=(PlateFace)Enum.Parse(typeof(PlateFace),f.Get("left")),RightFace=(PlateFace)Enum.Parse(typeof(PlateFace),f.Get("right")),
                                Bottom=f.Get("bottom"),Top=f.Get("top"),LeftOffset=f.Get("lo"),RightOffset=f.Get("ro")});
                        }
                    }
                    var report=ParametricEngine.Solve(mark);ParametricCommands.ApplySolvedMark(doc.Database,tr,mark,refs,report);tr.Commit();
                    doc.Editor.WriteMessage("\nПодгонка обновлена. Контур следует за опорами при пересчёте параметров; после MOVE/ROTATE выполните NASOLVE. Clear сохраняет последний контур.");
                }
                doc.Editor.Regen();AssemblyCommands.RefreshPalette(doc);
            }
            catch(System.Exception ex){var log=Diagnostics.Write(ex);doc.Editor.WriteMessage("\nПодгонка ребра: "+ex.Message+"\nЖурнал: "+log);}
        }
    }
}
