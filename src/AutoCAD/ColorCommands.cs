using System;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Runtime;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
[assembly: CommandClass(typeof(KotNode.AutoCAD.ColorCommands))]
namespace KotNode.AutoCAD
{
    public sealed class ColorCommands
    {
        [CommandMethod("NACOLORS",CommandFlags.Modal)]
        public void Apply()
        {
            var doc=AcApp.DocumentManager.MdiActiveDocument;if(doc==null)return;
            Diagnostics.Begin("NACOLORS");
            try
            {
                using(var tr=doc.Database.TransactionManager.StartTransaction())
                {
                    CadPalette.Ensure(doc.Database,tr,true);
                    var nodes=AssemblyDrawing.LoadNodes(doc.Database,tr);
                    foreach(var mark in nodes.Nodes)
                    {
                        var refs=AssemblyDrawing.Synchronize(doc.Database,tr,mark);
                        AssemblyViews.Update(doc.Database,tr,mark,refs);
                        AssemblyTableDrawing.UpdateMarkTables(doc.Database,tr,mark);
                        AssemblyDrawing.Save(doc.Database,tr,mark);
                    }
                    // Also update managed annotations from the earlier project workflow.
                    foreach(ObjectId id in AssemblyDrawing.ModelSpace(doc.Database,tr))
                    {
                        if(id.IsErased)continue;
                        var entity=tr.GetObject(id,OpenMode.ForRead) as Entity;
                        if(entity==null||Drawing.Read(entity,tr)==null)continue;
                        if(!entity.IsWriteEnabled)entity.UpgradeOpen();entity.ColorIndex=256;
                        if(entity is Dimension dimension){CadPalette.Dimension(dimension);dimension.RecomputeDimensionBlock(true);}
                        else if(entity is MLeader leader)CadPalette.Leader(leader);
                        else if(entity is Table table){CadPalette.Table(table);table.RecomputeTableBlock(true);}
                    }
                    tr.Commit();
                }
                doc.TransactionManager.QueueForGraphicsFlush();doc.Editor.Regen();AssemblyCommands.RefreshPalette(doc);
                doc.Editor.WriteMessage("\nПастельная палитра ACI применена ко всем узлам DWG. Для монохромной печати выберите monochrome.ctb и включите печать со стилями.");
            }
            catch(System.Exception ex){var log=Diagnostics.Write(ex);doc.Editor.WriteMessage("\nЦвета: "+ex.Message+"\nЖурнал: "+log);}
        }
    }
}
