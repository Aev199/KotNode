using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using KotNode.Core;

namespace KotNode.AutoCAD
{
    // DWG owns native serialization; JSON does not approximate curves, text or styles.
    internal static class FamilyManualGraphics
    {
        internal static string Export(Database source,Transaction tr,AssemblyViews.Entry entry)
        {
            var shell=(BlockTableRecord)tr.GetObject(entry.Reference.BlockTableRecord,OpenMode.ForRead);
            // The AutoCAD 2021 array constructor can throw before we can check
            // Count (notably on a view with no manually added entities).
            // Build the native collection incrementally; do the same on import.
            var ids=new ObjectIdCollection();
            foreach(ObjectId id in shell)
                if(!id.IsErased&&id.Handle.ToString()!=entry.Data.GeneratedChildHandle)ids.Add(id);
            Diagnostics.Step("Семейство: ручная графика «"+entry.Data.Name+"», объектов: "+ids.Count);
            if(ids.Count==0)return null;
            return ExportDrawing(payload=>
            {
                ObjectId destination;
                using(var pt=payload.TransactionManager.StartTransaction())
                { destination=AssemblyDrawing.ModelSpace(payload,pt).ObjectId;pt.Commit(); }
                source.WblockCloneObjects(ids,destination,new IdMapping(),DuplicateRecordCloning.MangleName,false);
            });
        }
        internal static void Import(Database target,Transaction tr,BlockReference view,string content)
        {
            if(string.IsNullOrEmpty(content))return;
            ImportDrawing(content,payload=>
            {
                var ids=new ObjectIdCollection();
                using(var pt=payload.TransactionManager.StartTransaction())
                {
                    foreach(ObjectId id in AssemblyDrawing.ModelSpace(payload,pt))
                        if(!id.IsErased)ids.Add(id);
                    pt.Commit();
                }
                if(ids.Count>0)payload.WblockCloneObjects(ids,view.BlockTableRecord,new IdMapping(),DuplicateRecordCloning.MangleName,false);
            });
        }
        internal static FamilyArrowSymbols ExportArrows(Database source,Transaction tr,NodeFamilyTemplate family)
        {
            var sourceIds=new Dictionary<ObjectId,string>();
            foreach(var handle in family.AuthoredLeaders().Where(l=>l.HasArrowOverride&&!string.IsNullOrEmpty(l.ArrowBlockHandle))
                .Select(l=>l.ArrowBlockHandle).Distinct())
            {
                var id=FindBlock(source,tr,handle);
                if(!id.IsNull)sourceIds.Add(id,handle);
            }
            if(sourceIds.Count==0)return null;
            var symbols=new FamilyArrowSymbols();
            symbols.Drawing=ExportDrawing(payload=>
            {
                var ids=new ObjectIdCollection();
                foreach(var id in sourceIds.Keys)ids.Add(id);
                var map=new IdMapping();
                source.WblockCloneObjects(ids,payload.BlockTableId,map,DuplicateRecordCloning.MangleName,false);
                foreach(IdPair pair in map)
                    if(!pair.Value.IsNull&&sourceIds.TryGetValue(pair.Key,out var handle))
                        symbols.Handles.Add(handle,pair.Value.Handle.ToString());
                if(symbols.Handles.Count!=sourceIds.Count)
                    throw new InvalidOperationException("Не удалось скопировать блоки стрелок в семейство.");
            });
            return symbols;
        }
        internal static void ImportArrows(Database target,NodeFamilyTemplate family)
        {
            var symbols=family.ArrowSymbols;
            if(symbols==null)return;
            var leaders=family.AuthoredLeaders().Where(l=>l.HasArrowOverride&&!string.IsNullOrEmpty(l.ArrowBlockHandle)).ToList();
            if(leaders.Count==0)return;
            ImportDrawing(symbols.Drawing,payload=>
            {
                var ids=new ObjectIdCollection();
                var payloadIds=new Dictionary<string,ObjectId>();
                using(var pt=payload.TransactionManager.StartTransaction())
                {
                    foreach(var handle in leaders.Select(l=>l.ArrowBlockHandle).Distinct())
                    {
                        var id=FindBlock(payload,pt,symbols.Handles[handle]);
                        if(id.IsNull)throw new InvalidDataException("В семействе отсутствует блок стрелки «"+handle+"».");
                        payloadIds.Add(handle,id);
                        if(!ids.Contains(id))ids.Add(id);
                    }
                    pt.Commit();
                }
                var map=new IdMapping();
                payload.WblockCloneObjects(ids,target.BlockTableId,map,DuplicateRecordCloning.MangleName,false);
                var targetHandles=new Dictionary<ObjectId,string>();
                foreach(IdPair pair in map)
                    if(!pair.Value.IsNull)targetHandles[pair.Key]=pair.Value.Handle.ToString();
                foreach(var leader in leaders)leader.ArrowBlockHandle=targetHandles[payloadIds[leader.ArrowBlockHandle]];
            });
        }
        static ObjectId FindBlock(Database db,Transaction tr,string handle)
        {
            if(!long.TryParse(handle,NumberStyles.HexNumber,CultureInfo.InvariantCulture,out var value))return ObjectId.Null;
            try
            {
                var id=db.GetObjectId(false,new Handle(value),0);
                if(!id.IsNull&&!id.IsErased&&tr.GetObject(id,OpenMode.ForRead) is BlockTableRecord block&&!block.IsLayout)
                    return id;
            }
            catch(Autodesk.AutoCAD.Runtime.Exception){ }
            return ObjectId.Null;
        }
        static string ExportDrawing(Action<Database> fill)
        {
            string path=Path.Combine(Path.GetTempPath(),"kotnode-family-"+Guid.NewGuid().ToString("N")+".dwg");
            try
            {
                using(var payload=new Database(true,true))
                {
                    payload.Insunits=UnitsValue.Millimeters;
                    fill(payload);
                    payload.SaveAs(path,DwgVersion.AC1032);
                }
                return Convert.ToBase64String(File.ReadAllBytes(path));
            }
            finally{if(File.Exists(path))File.Delete(path);}
        }
        static void ImportDrawing(string content,Action<Database> import)
        {
            string path=Path.Combine(Path.GetTempPath(),"kotnode-family-"+Guid.NewGuid().ToString("N")+".dwg");
            try
            {
                File.WriteAllBytes(path,Convert.FromBase64String(content));
                using(var payload=new Database(false,true))
                {
                    payload.ReadDwgFile(path,FileShare.Read,true,null);
                    payload.CloseInput(true);
                    import(payload);
                }
            }
            finally{if(File.Exists(path))File.Delete(path);}
        }
    }
}
