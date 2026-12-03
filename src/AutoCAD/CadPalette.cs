using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using KotNode.Core;
namespace KotNode.AutoCAD
{
    // ACI, never TrueColor: indexed colors participate in monochrome.ctb.
    // Layer colors are editable; ordinary regeneration keeps existing choices.
    internal static class CadPalette
    {
        internal const string Dimensions="NA_DIMENSION",Leaders="NA_LEADER",Tables="NA_TABLE",SectionMarks="NA_SECTION_MARK";
        internal static Color ByLayer=>Color.FromColorIndex(ColorMethod.ByLayer,256);
        static readonly KeyValuePair<string,short>[] Parts={
            new KeyValuePair<string,short>("NA_PIPE",151),
            new KeyValuePair<string,short>("NA_BEAM",201),
            new KeyValuePair<string,short>("NA_PLATE",31),
            new KeyValuePair<string,short>("NA_REBAR",91)
        };
        internal static string PartLayer(PartKind kind)=>kind==PartKind.Pipe?"NA_PIPE":kind==PartKind.IBeam?"NA_BEAM":kind==PartKind.Rebar?"NA_REBAR":"NA_PLATE";
        internal static string CurveLayer(AssemblyMark mark,Guid instance,bool hidden=false,bool cut=false)
        {
            var inst=mark.Instances.FirstOrDefault(i=>i.Id==instance);
            var part=inst==null?null:mark.Parts.FirstOrDefault(p=>p.Id==inst.PartId);
            if(part==null)return hidden?AssemblyViews.HiddenLayer:cut?AssemblyViews.CutLayer:AssemblyViews.VisibleLayer;
            return PartLayer(part.Kind)+(hidden?"_HIDDEN":cut?"_CUT":"");
        }
        internal static void Ensure(Database db,Transaction tr,bool reset=false)
        {
            var layers=(LayerTable)tr.GetObject(db.LayerTableId,OpenMode.ForRead);
            var types=(LinetypeTable)tr.GetObject(db.LinetypeTableId,OpenMode.ForRead);
            var root=(DBDictionary)tr.GetObject(db.NamedObjectsDictionaryId,OpenMode.ForRead);
            const string stamp="KNOTNODE_ACI_PALETTE_1";
            bool migrate=!root.Contains(stamp);
            void Layer(string name,short aci,LineWeight weight,bool hidden=false,short legacy=7)
            {
                bool exists=layers.Has(name);
                LayerTableRecord layer;
                if(exists)layer=(LayerTableRecord)tr.GetObject(layers[name],OpenMode.ForRead);
                else
                {
                    if(!layers.IsWriteEnabled)layers.UpgradeOpen();
                    layer=new LayerTableRecord{Name=name,Color=Color.FromColorIndex(ColorMethod.ByAci,aci),LineWeight=weight,
                        LinetypeObjectId=hidden&&types.Has("NA_DASHED")?types["NA_DASHED"]:types["Continuous"]};
                    layers.Add(layer);tr.AddNewlyCreatedDBObject(layer,true);
                }
                // Upgrade only previous stock NA/NP colors. A custom layer color
                // remains a custom color until the explicit reset command is used.
                bool stock=migrate&&exists&&layer.Color.ColorMethod==ColorMethod.ByAci&&layer.Color.ColorIndex==legacy&&
                    (new[]{"NA_WELD","NA_AXIS","NA_ANNOTATION","NA_HATCH","NA_VISIBLE","NA_HIDDEN","NA_CUT"}.Contains(name)||name.StartsWith("NP_",StringComparison.Ordinal));
                if(reset||stock)
                {
                    if(!layer.IsWriteEnabled)layer.UpgradeOpen();
                    layer.Color=Color.FromColorIndex(ColorMethod.ByAci,aci);
                }
                if(hidden&&types.Has("NA_DASHED")&&layer.LinetypeObjectId==types["Continuous"])
                {if(!layer.IsWriteEnabled)layer.UpgradeOpen();layer.LinetypeObjectId=types["NA_DASHED"];}
            }
            foreach(var part in Parts)
            {
                Layer(part.Key,part.Value,LineWeight.LineWeight025);
                Layer(part.Key+"_HIDDEN",part.Value,LineWeight.LineWeight013,true);
                Layer(part.Key+"_CUT",part.Value,LineWeight.LineWeight035);
            }
            Layer("NA_WELD",111,LineWeight.LineWeight018);
            Layer(ModelWeldDrawing.Layer,4,LineWeight.LineWeight050);
            // One-time upgrade of the old stock cyan; preserve custom colors
            // and all subsequent user edits to the layer.
            const string weldStamp="KNOTNODE_MODEL_WELD_PALETTE_2";
            if(!root.Contains(weldStamp))
            {
                var weldLayer=(LayerTableRecord)tr.GetObject(layers[ModelWeldDrawing.Layer],OpenMode.ForRead);
                if(weldLayer.Color.ColorMethod==ColorMethod.ByAci&&weldLayer.Color.ColorIndex==141)
                {
                    if(!weldLayer.IsWriteEnabled)weldLayer.UpgradeOpen();
                    weldLayer.Color=Color.FromColorIndex(ColorMethod.ByAci,4);
                }
                if(!root.IsWriteEnabled)root.UpgradeOpen();
                var record=new Xrecord();root.SetAt(weldStamp,record);tr.AddNewlyCreatedDBObject(record,true);
                using(var data=new ResultBuffer(new TypedValue((int)DxfCode.Int32,1)))record.Data=data;
            }
            Layer(Dimensions,51,LineWeight.LineWeight018);
            Layer(Leaders,241,LineWeight.LineWeight018);
            Layer(Tables,254,LineWeight.LineWeight018);
            Layer(SectionMarks,41,LineWeight.LineWeight018);
            Layer("NA_ANNOTATION",254,LineWeight.LineWeight018);
            Layer("NA_AXIS",253,LineWeight.LineWeight013,false,1);
            Layer("NA_HATCH",252,LineWeight.LineWeight013);
            Layer("NA_VISIBLE",254,LineWeight.LineWeight025);
            Layer("NA_HIDDEN",253,LineWeight.LineWeight013,true);
            Layer("NA_CUT",254,LineWeight.LineWeight035);
            // Earlier pipe splice drawings do not carry per-edge part identities.
            Layer("NP_GEOMETRY",151,LineWeight.LineWeight025);
            Layer("NP_DETAILS",31,LineWeight.LineWeight030);
            Layer("NP_WELDS",111,LineWeight.LineWeight030);
            Layer("NP_ANNOTATION",254,LineWeight.LineWeight018);
            Layer("NP_AXIS",253,LineWeight.LineWeight018,false,3);
            Layer("NP_HIDDEN",253,LineWeight.LineWeight015);
            foreach(var axis in new[]{"NA_AXIS","NP_AXIS"})
                if(types.Has("NA_CENTER"))
                {
                    var layer=(LayerTableRecord)tr.GetObject(layers[axis],OpenMode.ForRead);
                    if(layer.LinetypeObjectId==types["Continuous"]){if(!layer.IsWriteEnabled)layer.UpgradeOpen();layer.LinetypeObjectId=types["NA_CENTER"];}
                }
            if(migrate)
            {
                if(!root.IsWriteEnabled)root.UpgradeOpen();
                var record=new Xrecord();root.SetAt(stamp,record);tr.AddNewlyCreatedDBObject(record,true);
                using(var data=new ResultBuffer(new TypedValue((int)DxfCode.Int32,1)))record.Data=data;
            }
        }
        internal static void Part(Database db,Transaction tr,BlockReference reference,PartDefinition part)
        {
            var layers=(LayerTable)tr.GetObject(db.LayerTableId,OpenMode.ForRead);
            var name=PartLayer(part.Kind);if(!layers.Has(name))Ensure(db,tr);
            if(!reference.IsWriteEnabled)reference.UpgradeOpen();reference.Layer=name;reference.ColorIndex=256;
            var definition=(BlockTableRecord)tr.GetObject(reference.BlockTableRecord,OpenMode.ForRead);
            foreach(ObjectId id in definition)
            {
                if(id.IsErased)continue;
                var body=tr.GetObject(id,OpenMode.ForRead) as Solid3d;if(body==null||body.ColorIndex==0)continue;
                if(!body.IsWriteEnabled)body.UpgradeOpen();body.ColorIndex=0;
            }
        }
        internal static void Dimension(Dimension dimension)
        {
            dimension.Layer=Dimensions;dimension.ColorIndex=256;
            dimension.Dimclrd=ByLayer;dimension.Dimclre=ByLayer;dimension.Dimclrt=ByLayer;
        }
        internal static void Leader(MLeader leader)
        {
            leader.Layer=Leaders;leader.ColorIndex=256;leader.TextColor=ByLayer;
            // MLeader may have MTextContent selected while its native MText
            // pointer is still null. Reading MText here throws before the caller
            // assigns the newly generated content. Appearance never reads it.
        }
        internal static void Table(Table table)
        {
            table.Layer=Tables;table.ColorIndex=256;
            for(int r=0;r<table.Rows.Count;r++)for(int c=0;c<table.Columns.Count;c++)
            {
                var cell=table.Cells[r,c];var merged=cell.GetMergeRange();
                if(merged!=null&&(r!=merged.TopRow||c!=merged.LeftColumn))continue;
                cell.ContentColor=ByLayer;
                cell.Borders.Top.Color=ByLayer;cell.Borders.Bottom.Color=ByLayer;
                cell.Borders.Left.Color=ByLayer;cell.Borders.Right.Color=ByLayer;
            }
        }
    }
}
