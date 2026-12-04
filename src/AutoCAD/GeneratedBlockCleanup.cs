using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using KotNode.Core;
namespace KotNode.AutoCAD
{
    internal static class GeneratedBlockCleanup
    {
        internal static int Run(Database db,Transaction tr)
        {
            int count=0;
            // Restrict cleanup to generated geometry and native dimension pictures.
            // Shells may hold manual drawing work and are deliberately excluded.
            var table=(BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForRead);
            var ids=new ObjectIdCollection();
            foreach(ObjectId id in table)
            {
                if(id.IsErased)continue;
                var block=(BlockTableRecord)tr.GetObject(id,OpenMode.ForRead);
                if(!block.IsLayout&&!block.IsFromExternalReference&&GeneratedDefinitionNames.IsDisposable(block.Name))ids.Add(id);
            }
            db.Purge(ids);
            foreach(ObjectId id in ids)
            {
                var block=(BlockTableRecord)tr.GetObject(id,OpenMode.ForWrite);
                block.Erase();count++;
            }
            if(count>0)Diagnostics.Step("Удалено неиспользуемых служебных блоков: "+count);
            return count;
        }
    }
}
