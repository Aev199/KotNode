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
[assembly: CommandClass(typeof(KotNode.AutoCAD.SheetCommands))]
namespace KotNode.AutoCAD
{
    public sealed class SheetCommands
    {
        static void Run(string name,Action<Document,Transaction,DrawingNodes> work)
        {
            var doc=AcApp.DocumentManager.MdiActiveDocument;if(doc==null)return;Diagnostics.Begin(name);
            try
            {
                if(!doc.Database.TileMode)throw new InvalidOperationException("Оформление листов выполняется в модели.");
                using(var tr=doc.Database.TransactionManager.StartTransaction())
                {var nodes=AssemblyDrawing.LoadNodes(doc.Database,tr);if(nodes.Nodes.Count==0)throw new InvalidOperationException("В DWG нет узлов.");work(doc,tr,nodes);tr.Commit();}
                doc.Editor.Regen();AssemblyCommands.RefreshPalette(doc);
            }
            catch(System.Exception ex){var log=Diagnostics.Write(ex);doc.Editor.WriteMessage("\nЛисты: "+ex.Message+"\nЖурнал: "+log);}
        }
        static DrawingSheet Pick(DrawingNodes nodes,bool allowNew)
        {
            var options=(nodes.Sheets??new List<DrawingSheet>()).ToDictionary(s=>s.Id.ToString(),s=>s.Name);
            if(allowNew)options.Add("new","Создать новый лист");
            if(options.Count==0)throw new InvalidOperationException("Сначала задайте состав листа командой NASHEET.");
            using(var form=new Fields("Лист в пространстве модели"))
            {
                form.Choice("Лист","sheet",options,options.Keys.First());
                if(AcApp.ShowModalDialog(form)!=DialogResult.OK)return null;
                return form.Get("sheet")=="new"?new DrawingSheet{Name="Лист "+((nodes.Sheets?.Count??0)+1)}:nodes.Sheets.Single(s=>s.Id==Guid.Parse(form.Get("sheet")));
            }
        }
        static void Refresh(Document doc,Transaction tr,DrawingNodes nodes)
        {
            // Synchronize once, then persist a common registry before drawing any
            // view. Every view/table resolves the same numbering snapshot.
            foreach(var node in nodes.Nodes)AssemblyDrawing.Synchronize(doc.Database,tr,node);
            SheetNumbering.Refresh(nodes);AssemblyDrawing.SaveNodes(doc.Database,tr,nodes);
            foreach(var node in nodes.Nodes)
            {
                var refs=AssemblyDrawing.Synchronize(doc.Database,tr,node);
                AssemblyViews.Update(doc.Database,tr,node,refs);AssemblyTableDrawing.UpdateMarkTables(doc.Database,tr,node);
            }
        }
        [CommandMethod("NASHEET",CommandFlags.Modal)]
        public void Configure()=>Run("NASHEET",(doc,tr,nodes)=>{
            var sheet=Pick(nodes,true);if(sheet==null)return;
            using(var form=new Fields("Состав листа и общие позиции"))
            {
                form.TextField("Название листа","name",sheet.Name);
                foreach(var node in nodes.Nodes)
                {
                    var other=SheetNumbering.ForNode(nodes,node.Id);
                    form.Check(node.Code+" — "+node.Name+(other!=null&&other.Id!=sheet.Id?" ("+other.Name+")":""),node.Id.ToString(),sheet.NodeIds.Contains(node.Id));
                    form.EnabledField(node.Id.ToString(),other==null||other.Id==sheet.Id);
                }
                form.ValidateFields=()=>{
                    if(string.IsNullOrWhiteSpace(form.Get("name")))throw new InvalidOperationException("Введите название листа.");
                    if((nodes.Sheets??new List<DrawingSheet>()).Any(s=>s.Id!=sheet.Id&&string.Equals(s.Name.Trim(),form.Get("name").Trim(),StringComparison.OrdinalIgnoreCase)))throw new InvalidOperationException("Такое имя листа уже существует.");
                };
                if(AcApp.ShowModalDialog(form)!=DialogResult.OK)return;
                sheet.Name=form.Get("name").Trim();sheet.NodeIds=nodes.Nodes.Where(n=>form.Checked(n.Id.ToString())).Select(n=>n.Id).ToList();
            }
            if(nodes.Sheets==null)nodes.Sheets=new List<DrawingSheet>();if(!nodes.Sheets.Any(s=>s.Id==sheet.Id))nodes.Sheets.Add(sheet);
            nodes.Schema=2;Refresh(doc,tr,nodes);
            doc.Editor.WriteMessage("\nСостав листа сохранён. Одинаковые детали имеют общие позиции; таблицы и выноски обновлены.");
        });
        [CommandMethod("NASHEETRENUMBER",CommandFlags.Modal)]
        public void Renumber()=>Run("NASHEETRENUMBER",(doc,tr,nodes)=>{
            var sheet=Pick(nodes,false);if(sheet==null)return;
            // Preview uses a draft; Cancel never consumes or changes real numbers.
            var draft=KotNode.Core.Json.Copy(nodes);var target=draft.Sheets.Single(s=>s.Id==sheet.Id);
            var changes=SheetNumbering.Renumber(draft,target);
            using(var form=new Fields("Предварительный просмотр перенумерации — "+sheet.Name))
            {
                form.ReadOnlyText("Было → станет","preview",string.Join(Environment.NewLine,changes.Select(p=>p.Key+" → "+p.Value)));
                if(AcApp.ShowModalDialog(form)!=DialogResult.OK)return;
            }
            Refresh(doc,tr,draft);doc.Editor.WriteMessage("\nПозиции листа перенумерованы; выноски и таблицы обновлены.");
        });
        [CommandMethod("NASHEETSPEC",CommandFlags.Modal)]
        public void Specification()=>PlaceTable("NASHEETSPEC",AssemblyTableDrawing.SheetSpecKind,"общей спецификации листа");
        [CommandMethod("NASHEETVRS",CommandFlags.Modal)]
        public void SteelConsumption()=>PlaceTable("NASHEETVRS",AssemblyTableDrawing.SheetVrsKind,"ведомости расхода стали листа");
        [CommandMethod("NASHEETDETAILS",CommandFlags.Modal)]
        public void Details()=>PlaceTable("NASHEETDETAILS",AssemblyTableDrawing.SheetDetailsKind,"ведомости деталей");
        [CommandMethod("NASPEC",CommandFlags.Modal)]
        public void SpecificationAlias()=>PlaceTable("NASPEC",AssemblyTableDrawing.SheetSpecKind,"общей спецификации листа");
        [CommandMethod("NAVRS",CommandFlags.Modal)]
        public void SteelConsumptionAlias()=>PlaceTable("NAVRS",AssemblyTableDrawing.SheetVrsKind,"ведомости расхода стали листа");

        static void PlaceTable(string command,string kind,string label)=>Run(command,(doc,tr,nodes)=>{
            if(doc.Database.Insunits!=UnitsValue.Millimeters)
                throw new InvalidOperationException("Единицы DWG должны быть миллиметрами (INSUNITS=4).");
            var sheet=Pick(nodes,false);if(sheet==null)return;
            var point=doc.Editor.GetPoint("\nТочка размещения "+label+": ");
            if(point.Status!=PromptStatus.OK)return;
            var scale=doc.Editor.GetDouble(new PromptDoubleOptions("\nМасштаб оформления 1 <20>: "){AllowNone=true,AllowNegative=false,AllowZero=false,DefaultValue=20,UseDefaultValue=true});
            if(scale.Status!=PromptStatus.OK&&scale.Status!=PromptStatus.None)return;
            Refresh(doc,tr,nodes);var at=point.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem);
            double factor=scale.Status==PromptStatus.None?20:scale.Value;
            if(double.IsNaN(factor)||double.IsInfinity(factor)||factor<=0||factor>1000)throw new InvalidOperationException("Масштаб должен быть больше 0 и не более 1000.");
            var plan=AssemblyTableDrawing.SheetPlan(nodes,sheet,kind);
            var table=AssemblyTableDrawing.RenderTable(doc.Database,tr,AssemblyDrawing.ModelSpace(doc.Database,tr,OpenMode.ForWrite),null,new Point3d(at.X,at.Y,0),factor,plan);
            AssemblyTableDrawing.WriteTag(table,tr,new AssemblyTableDrawing.TableTag{SheetId=sheet.Id,
                Kind=kind,AnnotationScale=factor});
        });
    }
}
