using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using KotNode.Core;

namespace KotNode.AutoCAD
{
    internal static class ModelWeldDrawing
    {
        const string Prefix="NA_MODEL_WELD_";
        internal const string Layer="NA_MODEL_WELD";
        internal static Point3d Point(Vector3 p)=>new Point3d(p.X,p.Y,p.Z);
        internal static string Key(WeldConnection pair)=>Prefix+pair.Id.ToString("N");

        internal static void Sync(Database db,Transaction tr,DrawingNodes nodes)
        {
            var groups=(DBDictionary)tr.GetObject(db.GroupDictionaryId,OpenMode.ForRead);
            var old=new HashSet<string>(StringComparer.Ordinal);
            // AutoCAD exposes different generic and non-generic dictionary enumerators.
            // The native typed foreach is also used for auxiliary groups in AssemblyDrawing.
            foreach(DBDictionaryEntry entry in groups)
                if(entry.Key.StartsWith(Prefix,StringComparison.Ordinal))old.Add(entry.Key);
            bool layerReady=false;
            foreach(var mark in nodes.Nodes)
            foreach(var rule in mark.WeldConnectionRules??Enumerable.Empty<WeldConnectionRule>())
            {
                if(rule.ModelPath==null)continue;
                foreach(var pair in WeldConnections.Resolve(mark,rule).Where(c=>c.State==AnnotationReferenceState.Active))
                {
                    var path=pair.Path;
                    if(path.Count==0)continue;
                    var definition=mark.WeldDefinitions.Single(x=>x.Id==rule.DefinitionId);
                    var stripes=path.SelectMany(s=>ModelWelds.DisplayStripes(s,definition.LegMm)).ToList();
                    var key=Key(pair);
                    old.Remove(key);
                    Group group;
                    if(groups.Contains(key))group=(Group)tr.GetObject(groups.GetAt(key),OpenMode.ForRead);
                    else
                    {
                        if(!groups.IsWriteEnabled)groups.UpgradeOpen();
                        group=new Group("Шов 3D",false);
                        groups.SetAt(key,group);tr.AddNewlyCreatedDBObject(group,true);
                    }
                    var ids=group.GetAllEntityIds().Where(id=>!id.IsErased).ToList();
                    for(int i=0;i<stripes.Count;i++)
                    {
                        var a=Point(stripes[i].Item1);var b=Point(stripes[i].Item2);
                        if(i<ids.Count)
                        {
                            var line=(Line)tr.GetObject(ids[i],OpenMode.ForRead);
                            if(line.StartPoint.DistanceTo(a)<1e-7&&line.EndPoint.DistanceTo(b)<1e-7&&line.Layer==Layer)continue;
                            if(!layerReady){CadPalette.Ensure(db,tr);layerReady=true;}
                            line.UpgradeOpen();line.StartPoint=a;line.EndPoint=b;line.Layer=Layer;line.ColorIndex=256;
                        }
                        else
                        {
                            if(!layerReady){CadPalette.Ensure(db,tr);layerReady=true;}
                            var line=new Line(a,b);
                            line.SetDatabaseDefaults(db);line.Layer=Layer;line.ColorIndex=256;
                            AssemblyDrawing.ModelSpace(db,tr,OpenMode.ForWrite).AppendEntity(line);
                            tr.AddNewlyCreatedDBObject(line,true);
                            if(!group.IsWriteEnabled)group.UpgradeOpen();
                            group.Append(line.ObjectId);
                        }
                    }
                    foreach(var id in ids.Skip(stripes.Count))tr.GetObject(id,OpenMode.ForWrite).Erase();
                }
            }
            foreach(string key in old)
            {
                var group=(Group)tr.GetObject(groups.GetAt(key),OpenMode.ForWrite);
                foreach(var id in group.GetAllEntityIds().Where(id=>!id.IsErased))tr.GetObject(id,OpenMode.ForWrite).Erase();
                if(!groups.IsWriteEnabled)groups.UpgradeOpen();
                groups.Remove(key);group.Erase();
            }
        }

        internal static bool Contains(Database db,Transaction tr,WeldConnection pair,ObjectId picked)
        {
            var groups=(DBDictionary)tr.GetObject(db.GroupDictionaryId,OpenMode.ForRead);
            string key=Key(pair);
            return groups.Contains(key)&&((Group)tr.GetObject(groups.GetAt(key),OpenMode.ForRead)).GetAllEntityIds().Contains(picked);
        }
    }
}
