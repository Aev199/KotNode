using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using KotNode.Core;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
[assembly: CommandClass(typeof(KotNode.AutoCAD.PartDetailCommands))]

namespace KotNode.AutoCAD
{
    public sealed class PartDetailCommands
    {
        [CommandMethod("NADETAILS",CommandFlags.Modal)]
        public void CreateDetails()
        {
            var doc=AcApp.DocumentManager.MdiActiveDocument;if(doc==null)return;
            Diagnostics.Begin("NADETAILS");
            try
            {
                if(!doc.Database.TileMode||doc.Database.Insunits!=UnitsValue.Millimeters)
                    throw new InvalidOperationException("Откройте пространство модели в миллиметрах.");
                using(var tr=doc.Database.TransactionManager.StartTransaction())
                {
                    var mark=AssemblyDrawing.Load(doc.Database,tr);
                    if(mark==null)throw new InvalidOperationException("Создайте или вставьте узел.");
                    var refs=AssemblyDrawing.Synchronize(doc.Database,tr,mark);
                    double scale=mark.AnnotationScale??20,width=180,gap=15;bool dimensions=true,holeDimensions=true;
                    using(var f=new Fields("Раскладка эскизов листовых деталей"))
                    {
                        f.Number("Ширина строки, мм бумаги","width",width);f.Number("Поля между эскизами, мм бумаги","gap",gap);
                        f.Check("Добавить габаритные размеры","dims",true);
                        f.Check("Размеры до центров круглых отверстий","holes",true);
                        f.ValidateFields=()=>{if(f.Value("width")<=0||f.Value("gap")<=0)throw new InvalidOperationException("Размеры должны быть положительными.");};
                        if(AcApp.ShowModalDialog(AcApp.MainWindow.Handle,f,false)!=DialogResult.OK)return;
                        width=f.Value("width");gap=f.Value("gap");dimensions=f.Checked("dims");holeDimensions=f.Checked("holes");
                    }
                    var existing=new HashSet<Guid>(AssemblyViews.Find(doc.Database,tr,mark).Where(e=>e.Data.SinglePartDetail).SelectMany(e=>e.Data.IncludedPartIds??new List<Guid>()));
                    var cells=PartDetailLayout.Build(mark,width*scale,gap*scale).Where(c=>!existing.Contains(c.PartId)).ToList();
                    if(cells.Count==0){doc.Editor.WriteMessage("\nНет новых учитываемых листовых позиций для эскизов.");return;}
                    var point=doc.Editor.GetPoint("\nВерхний левый угол раскладки эскизов: ");if(point.Status!=PromptStatus.OK)return;
                    var at=point.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem);
                    foreach(var cell in cells)
                    {
                        var part=mark.Parts.Single(p=>p.Id==cell.PartId);
                        var data=new AssemblyViews.ViewData{Name="Деталь поз. "+part.Position,SinglePartDetail=true,IncludedPartIds=new List<Guid>{part.Id},
                            ParametricPrototype=true,Hidden=false,AnnotationScale=scale,ShowTitle=true,Frame=new RigidPlacement()};
                        var instance=ViewComposition.Scene(mark,data.IncludedPartIds,true).Instances[0].Id;
                        if(dimensions)data.Dimensions=PartDetailLayout.OverallDimensions(instance);
                        if(holeDimensions)data.Dimensions.AddRange(PartDetailLayout.HoleDimensions(part,instance));
                        AssemblyViews.Create(doc.Database,tr,mark,refs,data,new Point3d(at.X+cell.X,at.Y+cell.Y,0));
                    }
                    AssemblyDrawing.Save(doc.Database,tr,mark);tr.Commit();
                    doc.Editor.WriteMessage("\nСоздано эскизов: "+cells.Count+". Каждый показывает один экземпляр позиции и обновляется с узлом. Дополнительные размеры добавляйте NADIM.");
                }
                doc.Editor.Regen();AssemblyCommands.RefreshPalette(doc);
            }
            catch(System.Exception ex){var log=Diagnostics.Write(ex);doc.Editor.WriteMessage("\nЭскизы деталей: "+ex.Message+"\nЖурнал: "+log);}
        }
    }
}
