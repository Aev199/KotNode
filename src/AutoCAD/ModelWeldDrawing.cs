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
                    var panels=path.SelectMany(s=>ModelWelds.DisplayPanels(s,definition.LegMm)).ToList();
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
                    var entities=ids.Select(id=>tr.GetObject(id,OpenMode.ForRead)).OfType<Entity>().ToList();
                    var rails=entities.OfType<Line>().ToList();
                    var faces=entities.OfType<Face>().ToList();
                    // Avoid rewriting unchanged annotation geometry on every
                    // save. Old line-only groups are upgraded in place; the
                    // logical group key and selection/editing stay the same.
                    bool unchanged=entities.Count==stripes.Count+panels.Count&&
                        rails.Count==stripes.Count&&faces.Count==panels.Count&&
                        rails.Select((line,i)=>line.Layer==Layer&&line.StartPoint.DistanceTo(Point(stripes[i].Item1))<1e-7&&
                            line.EndPoint.DistanceTo(Point(stripes[i].Item2))<1e-7).All(x=>x)&&faces.All(face=>face.Layer==Layer);
                    if(unchanged)continue;
                    if(!layerReady){CadPalette.Ensure(db,tr);layerReady=true;}
                    if(!group.IsWriteEnabled)group.UpgradeOpen();
                    foreach(var id in ids)tr.GetObject(id,OpenMode.ForWrite).Erase();
                    var space=AssemblyDrawing.ModelSpace(db,tr,OpenMode.ForWrite);
                    void Add(Entity entity)
                    {
                        entity.SetDatabaseDefaults(db);entity.Layer=Layer;entity.ColorIndex=256;
                        space.AppendEntity(entity);tr.AddNewlyCreatedDBObject(entity,true);group.Append(entity.ObjectId);
                    }
                    foreach(var panel in panels)
                    {
                        // Native 3DFACE, not Solid3d: no effect on model HLR,
                        // part selection/quantities or physical weld section.
                        Add(new Face(Point(panel[0]),Point(panel[1]),Point(panel[2]),Point(panel[3]),false,false,false,false));
                    }
                    foreach(var rail in stripes)Add(new Line(Point(rail.Item1),Point(rail.Item2)));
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
