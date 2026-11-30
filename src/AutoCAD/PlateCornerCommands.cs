using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using KotNode.Core;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
[assembly: CommandClass(typeof(KotNode.AutoCAD.PlateCornerCommands))]
namespace KotNode.AutoCAD
{
    public sealed class PlateCornerCommands
    {
        [CommandMethod("NAPLATECORNER",CommandFlags.Modal)]
        public void EditCorner()
        {
            var doc=AcApp.DocumentManager.MdiActiveDocument;if(doc==null)return;
            Diagnostics.Begin("NAPLATECORNER");
            try
            {
                using(var tr=doc.Database.TransactionManager.StartTransaction())
                {
                    var mark=AssemblyDrawing.Load(doc.Database,tr);
                    if(mark==null)throw new InvalidOperationException("Создайте или вставьте узел.");
                    var refs=AssemblyDrawing.Synchronize(doc.Database,tr,mark);
                    var pick=doc.Editor.GetEntity("\nВыберите исходный 3D-лист по контуру: ");if(pick.Status!=PromptStatus.OK)return;
                    var selected=refs.FirstOrDefault(p=>p.Value.ObjectId==pick.ObjectId);
                    if(selected.Value==null)throw new InvalidOperationException("Выберите исходную 3D-деталь активного узла.");
                    var inst=mark.Instances.Single(i=>i.Id==selected.Key);
                    var part=KotNode.Core.Json.Copy(mark.Parts.Single(p=>p.Id==inst.PartId));
                    if(part.Kind!=PartKind.PolygonPlate)throw new InvalidOperationException("Обработка доступна для листа по контуру (NAPOLYPLATE).");
                    var point=doc.Editor.GetPoint("\nУкажите точку возле исходной вершины внешнего контура: ");if(point.Status!=PromptStatus.OK)return;
                    var world=point.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem);
                    var shape=part.PolygonPlate;
                    int vertex=Enumerable.Range(0,shape.Outer.Count).OrderBy(i=>{
                        var p=inst.Placement.ToWorld(new Vector3(shape.Outer[i].X,shape.Outer[i].Y,0));
                        return Math.Pow(p.X-world.X,2)+Math.Pow(p.Y-world.Y,2)+Math.Pow(p.Z-world.Z,2);
                    }).First();
                    var existing=(shape.Corners??new List<PlateCorner>()).FirstOrDefault(c=>c.VertexIndex==vertex);
                    string property=PlateCorners.BindingProperty(vertex);
                    var binding=(mark.Bindings??new List<PartBinding>()).LastOrDefault(b=>b.PartId==part.Id&&b.Property==property);
                    using(var f=new Fields("Обработка угла листа"))
                    {
                        f.Number("Номер исходной вершины (1…"+shape.Outer.Count+")","vertex",vertex+1);
                        f.Choice("Обработка","kind",new Dictionary<string,string>{{"Sharp","Без обработки"},{"Chamfer","Фаска: равные отступы"},{"Fillet","Скругление: радиус"},{"RectangularRelief","Прямоугольный угловой вырез"}},existing==null?"Chamfer":existing.Kind.ToString());
                        f.TextField("Отступ / радиус скругления, мм / формула","size",binding?.Formula??(existing?.Size??25).ToString("0.###",CultureInfo.InvariantCulture));
                        var originalCorners=KotNode.Core.Json.Copy(shape.Corners??new List<PlateCorner>());
                        int edited=vertex;
                        f.ValidateFields=()=>{
                            double number=f.Value("vertex");
                            if(number!=Math.Round(number)||number<1||number>shape.Outer.Count)throw new InvalidOperationException("Выберите существующий целый номер вершины.");
                            edited=(int)number-1;
                            shape.Corners=KotNode.Core.Json.Copy(originalCorners);
                            shape.Corners.RemoveAll(c=>c.VertexIndex==edited);
                            if(f.Get("kind")!="Sharp")shape.Corners.Add(new PlateCorner{VertexIndex=edited,Kind=(PlateCornerKind)Enum.Parse(typeof(PlateCornerKind),f.Get("kind")),Size=FormulaEngine.Evaluate(f.Get("size"),ParametricEngine.EvaluateParameters(mark.Parameters))});
                            part.Validate();
                        };
                        if(AcApp.ShowModalDialog(AcApp.MainWindow.Handle,f,false)!=DialogResult.OK)return;
                        if(mark.Bindings==null)mark.Bindings=new List<PartBinding>();
                        property=PlateCorners.BindingProperty(edited);
                        mark.Bindings.RemoveAll(b=>b.PartId==part.Id&&b.Property==property);
                        if(f.Get("kind")!="Sharp")mark.Bindings.Add(new PartBinding{PartId=part.Id,Property=property,Formula=f.Get("size").Trim()});
                        mark.ReplaceDefinition(part.Id,part);
                    }
                    AssemblyViews.UpgradeReferences(doc.Database,tr,mark,refs);
                    var report=ParametricEngine.Solve(mark);
                    ParametricCommands.ApplySolvedMark(doc.Database,tr,mark,refs,report);tr.Commit();
                    doc.Editor.WriteMessage("\nОбработка угла обновлена для всех экземпляров позиции. Для независимого листа используйте NADETACH.");
                }
                doc.TransactionManager.QueueForGraphicsFlush();doc.Editor.Regen();AssemblyCommands.RefreshPalette(doc);
            }
            catch(System.Exception ex){var log=Diagnostics.Write(ex);doc.Editor.WriteMessage("\nОбработка угла: "+ex.Message+"\nЖурнал: "+log);}
        }
    }
}
