using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using KotNode.Core;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
[assembly: CommandClass(typeof(KotNode.AutoCAD.AssemblyTableDrawing))]

namespace KotNode.AutoCAD
{
    // Stage 6: Native AutoCAD Specification & VRS tables for universal AssemblyMarks and Schema-2 AssemblyProjects.
    public sealed class AssemblyTableDrawing
    {
        internal const string TableKey="KOTNODE_ASSEMBLY_TABLE_1";
        internal const string SheetSpecKind="sheet_spec";
        internal const string SheetVrsKind="sheet_vrs";
        internal const string SheetDetailsKind="sheet_details";
        public sealed class TableTag
        {
            public Guid MarkId { get; set; }
            public Guid SheetId { get; set; }
            public Guid ProjectId { get; set; }
            public string Kind { get; set; }
            public string Scope { get; set; }
            public double AnnotationScale { get; set; }=20;
            public string SelfHandle { get; set; }
        }
        internal static TableTag ReadTag(Entity e,Transaction tr)
        {
            if(e==null||e.ExtensionDictionary.IsNull)return null;
            var dict=(DBDictionary)tr.GetObject(e.ExtensionDictionary,OpenMode.ForRead);
            var tag=AssemblyDrawing.Read<TableTag>(dict,TableKey,tr);
            return tag!=null&&tag.SelfHandle==e.Handle.ToString()?tag:null;
        }
        internal static void WriteTag(Entity e,Transaction tr,TableTag tag)
        {
            if(!e.IsWriteEnabled)e.UpgradeOpen();
            if(e.ExtensionDictionary.IsNull)e.CreateExtensionDictionary();
            tag.SelfHandle=e.Handle.ToString();
            AssemblyDrawing.Write((DBDictionary)tr.GetObject(e.ExtensionDictionary,OpenMode.ForRead),TableKey,tag,tr);
        }
#pragma warning disable CS0618
        static void ShowHeaders(Table t){t.IsTitleSuppressed=false;t.IsHeaderSuppressed=false;}
#pragma warning restore CS0618
        static void ClearMerges(Table t)
        {
            for(int r=0;r<t.Rows.Count;r++)
                for(int c=0;c<t.Columns.Count;c++)
                {
                    var cell=t.Cells[r,c];
                    if(cell.IsMerged==true)
                    {
                        var range=cell.GetMergeRange();
                        if(range!=null)t.UnmergeCells(range);
                    }
                }
        }
        static ObjectId SketchBlock(Database db,Transaction tr,PartDefinition part)
        {
            // Use a new cache key so refreshing an existing sheet replaces
            // outline-only polygon sketch blocks too.
            string geometry=part.Kind==PartKind.RectangularPlate?KotNode.Core.Json.Write(part.Plate):
                "ordinates-v1:"+KotNode.Core.Json.Write(part.PolygonPlate);
            string name;
            using(var sha=SHA256.Create())
            {
                var hash=sha.ComputeHash(Encoding.UTF8.GetBytes(geometry));
                name=GeneratedDefinitionNames.DetailSketchPrefix+new Guid(hash.Take(16).ToArray()).ToString("N");
            }
            var table=(BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForRead);
            if(table.Has(name)&&!table[name].IsErased)return table[name];
            var curves=PartDetailLayout.Sketch(part);
            if(!table.IsWriteEnabled)table.UpgradeOpen();
            var block=new BlockTableRecord{Name=name,Units=UnitsValue.Millimeters};
            var id=table.Add(block);tr.AddNewlyCreatedDBObject(block,true);
            foreach(var chain in ViewLineOverrides.Chain(curves))
            {
                using(var curve=ParametricViewDrawing.CreateEntity(chain))
                {
                    curve.SetDatabaseDefaults(db);
                    curve.Layer="0";curve.ColorIndex=0;
                    block.AppendEntity(curve);tr.AddNewlyCreatedDBObject(curve,true);
                }
            }
            var ordinates=PartDetailLayout.SketchOrdinates(part);
            if(ordinates.Count>0)AppendOrdinates(db,tr,block,ordinates);
            return id;
        }

        static void AppendOrdinates(Database db,Transaction tr,BlockTableRecord block,List<PartDetailOrdinate> ordinates)
        {
            var style=ViewAnnotationDrawing.TextStyleId(db,tr);
            Point3d At(Point2 p)=>new Point3d(p.X,p.Y,0);
            void LeaderSegment(Point2 a,Point2 b)
            {
                using(var line=new Line(At(a),At(b)))
                {
                    line.SetDatabaseDefaults(db);
                    line.Layer="0";line.ColorIndex=0;line.LineWeight=LineWeight.LineWeight013;
                    block.AppendEntity(line);tr.AddNewlyCreatedDBObject(line,true);
                }
            }
            foreach(var ordinate in ordinates)
            {
                LeaderSegment(ordinate.Feature,ordinate.Bend);
                LeaderSegment(ordinate.Bend,ordinate.End);
                using(var label=new MText())
                {
                    label.SetDatabaseDefaults(db);
                    label.Layer="0";label.ColorIndex=0;label.TextStyleId=style;
                    label.Attachment=AttachmentPoint.MiddleRight;
                    label.TextHeight=ordinate.TextHeight;label.Contents=ordinate.Label;
                    label.Rotation=ordinate.AlongX?Math.PI/2:0;
                    double gap=.2*ordinate.TextHeight;
                    label.Location=new Point3d(ordinate.End.X-(ordinate.AlongX?0:gap),
                        ordinate.End.Y-(ordinate.AlongX?gap:0),0);
                    block.AppendEntity(label);tr.AddNewlyCreatedDBObject(label,true);
                }
            }
        }

        internal static Table RenderTable(Database db,Transaction tr,BlockTableRecord space,Table old,Point3d at,double scale,TablePlan plan)
        {
            ViewAnnotationDrawing.EnsureStylesAndLayers(db,tr);
            bool fresh=old==null;
            var t=old??new Table();
            int cols=plan.ColumnWidths.Length;
            if(fresh)
            {
                t.SetDatabaseDefaults(db);
                t.TableStyle=db.Tablestyle;
                ShowHeaders(t);
                t.Position=at;
                t.Layer=ViewAnnotationDrawing.AnnoLayer;
                t.SetSize(plan.Rows.Count,cols);
            }
            else
            {
                if(!t.IsWriteEnabled)t.UpgradeOpen();
                ClearMerges(t);
                if(t.Rows.Count!=plan.Rows.Count||t.Columns.Count!=cols)t.SetSize(plan.Rows.Count,cols);
            }
            double h=2.5*(scale>0?scale:20);
            var textStyle=ViewAnnotationDrawing.TextStyleId(db,tr);
            if(fresh)
            {
                t.SetRowHeight(h*2.6);
                for(int c=0;c<cols;c++)t.Columns[c].Width=plan.ColumnWidths[c]*h;
            }
            ClearMerges(t);
            var mergedSet=new HashSet<int>(plan.MergedRows??new int[0]);
            foreach(int row in mergedSet)
                if(row>=0&&row<plan.Rows.Count)t.MergeCells(CellRange.Create(t,row,0,row,cols-1));
            for(int r=0;r<plan.Rows.Count;r++)
                for(int c=0;c<cols;c++)
                {
                    if(mergedSet.Contains(r)&&c>0)continue;
                    if(c==1&&plan.DetailSketches?.TryGetValue(r,out var part)==true)
                    {
                        int lines=1+plan.Rows[r][3].Count(ch=>ch=='\n');
                        t.Rows[r].Height=Math.Max(t.Rows[r].Height,Math.Max(12,2+1.5*lines)*h);
#pragma warning disable CS0618
                        t.SetBlockTableRecordId(r,c,SketchBlock(db,tr,part),true);
#pragma warning restore CS0618
                        continue;
                    }
                    string value=c<plan.Rows[r].Length?(plan.Rows[r][c]??""):"";
                    t.Cells[r,c].TextString=c==3&&plan.DetailSketches!=null?value.Replace("\n","\\P"):value;
                    if(fresh||plan.DetailSketches!=null){t.Cells[r,c].TextHeight=r==0?h*1.2:h;t.Cells[r,c].TextStyleId=textStyle;}
                }
            if(fresh)
            {
                t.Rows[0].Height=h*3.2;
                t.Cells[0,0].TextHeight=h*1.2;
                space.AppendEntity(t);tr.AddNewlyCreatedDBObject(t,true);
            }
            CadPalette.Table(t);
            t.GenerateLayout();
            return t;
        }
        internal static Point3d PositionBelow(Table above,double scale)
        {
            // Only initial automatic placement uses this; updates preserve manual positions.
            if(!above.IsWriteEnabled)above.UpgradeOpen();
            above.GenerateLayout();
            above.RecomputeTableBlock(true);
            double bottom;
            try{bottom=above.GeometricExtents.MinPoint.Y;}
            catch(Autodesk.AutoCAD.Runtime.Exception)
            {
                double height=Enumerable.Range(0,above.Rows.Count).Sum(r=>above.Rows[r].Height);
                if(double.IsNaN(height)||double.IsInfinity(height)||height<=0)
                    throw new InvalidOperationException("Не удалось определить высоту таблицы для размещения ведомости.");
                bottom=above.Position.Y-height;
            }
            return new Point3d(above.Position.X,bottom-7*(scale>0?scale:20),above.Position.Z);
        }
        internal static TablePlan MarkSpecification(Database db,Transaction tr,AssemblyMark mark)
        {
            var nodes=AssemblyDrawing.LoadNodes(db,tr);nodes.Put(mark);SheetNumbering.Refresh(nodes);
            var sheet=SheetNumbering.ForNode(nodes,mark.Id);
            return sheet==null?AssemblyReporting.BuildMarkSpec(mark):SheetNumbering.Specification(nodes,sheet,mark.Id);
        }
        internal static int UpdateSheetTables(Database db,Transaction tr,DrawingNodes nodes)
        {
            var sheets=nodes.Sheets??new List<DrawingSheet>();
            if(sheets.Count==0)return 0;
            int updated=0;
            var space=AssemblyDrawing.ModelSpace(db,tr,OpenMode.ForWrite);
            foreach(ObjectId id in space)
            {
                if(id.IsErased)continue;var table=tr.GetObject(id,OpenMode.ForRead) as Table;var tag=ReadTag(table,tr);
                if(tag==null||(tag.Kind!=SheetSpecKind&&tag.Kind!=SheetVrsKind&&tag.Kind!=SheetDetailsKind))continue;
                var sheet=sheets.SingleOrDefault(s=>s.Id==tag.SheetId);
                if(sheet==null)continue;
                var plan=SheetPlan(nodes,sheet,tag.Kind);
                RenderTable(db,tr,space,table,table.Position,tag.AnnotationScale,plan);
                updated++;
            }
            return updated;
        }
        internal static TablePlan SheetPlan(DrawingNodes nodes,DrawingSheet sheet,string kind)
        {
            if(kind==SheetSpecKind)return SheetNumbering.Specification(nodes,sheet);
            if(kind==SheetDetailsKind)return SheetNumbering.Details(nodes,sheet);
            return SheetNumbering.SteelConsumption(nodes,sheet);
        }
        internal static int UpdateMarkTables(Database db,Transaction tr,AssemblyMark mark)
        {
            int updated=0;
            var space=AssemblyDrawing.ModelSpace(db,tr,OpenMode.ForWrite);
            foreach(ObjectId id in space)
            {
                if(id.IsErased)continue;
                var t=tr.GetObject(id,OpenMode.ForRead) as Table;
                var tag=ReadTag(t,tr);
                if(tag==null||tag.MarkId!=mark.Id)continue;
                if(mark.AnnotationScale.HasValue){tag.AnnotationScale=mark.AnnotationScale.Value;WriteTag(t,tr,tag);}
                if(tag.Kind=="spec")
                {
                    RenderTable(db,tr,space,t,t.Position,tag.AnnotationScale,MarkSpecification(db,tr,mark));
                    updated++;
                }
                else if(tag.Kind=="vrs")
                {
                    RenderTable(db,tr,space,t,t.Position,tag.AnnotationScale,AssemblyReporting.BuildMarkVrs(mark));
                    updated++;
                }
            }
            return updated;
        }
        internal static void PlaceProjectVrs(Database db,Transaction tr,AssemblyProject project,string scope,Point3d at,double scale)
        {
            var space=AssemblyDrawing.ModelSpace(db,tr,OpenMode.ForWrite);
            var plan=AssemblyReporting.BuildProjectVrs(project,scope);
            var t=RenderTable(db,tr,space,null,at,scale,plan);
            WriteTag(t,tr,new TableTag{ProjectId=project.Id,Kind="project_vrs",Scope=scope,AnnotationScale=scale});
        }
        internal static int UpdateProjectTables(Database db,Transaction tr,AssemblyProject project)
        {
            int updated=0;
            var space=AssemblyDrawing.ModelSpace(db,tr,OpenMode.ForWrite);
            foreach(ObjectId id in space)
            {
                if(id.IsErased)continue;
                var t=tr.GetObject(id,OpenMode.ForRead) as Table;
                var tag=ReadTag(t,tr);
                if(tag==null||tag.ProjectId!=project.Id||tag.Kind!="project_vrs")continue;
                RenderTable(db,tr,space,t,t.Position,tag.AnnotationScale,AssemblyReporting.BuildProjectVrs(project,tag.Scope));
                updated++;
            }
            return updated;
        }
        [CommandMethod("NAUPDATETABLES",CommandFlags.Modal)]
        public void UpdateTables()
        {
            Diagnostics.Begin("NAUPDATETABLES");
            var doc=AcApp.DocumentManager.MdiActiveDocument;
            if(doc==null)return;
            try
            {
                int count;
                using(var tr=doc.Database.TransactionManager.StartTransaction())
                {
                    var nodes=AssemblyDrawing.LoadNodes(doc.Database,tr);
                    var active=nodes.Active();
                    if(active==null)throw new InvalidOperationException("В текущем DWG нет узлов.");
                    foreach(var node in nodes.Nodes)AssemblyDrawing.Synchronize(doc.Database,tr,node);
                    count=UpdateSheetTables(doc.Database,tr,nodes)+UpdateMarkTables(doc.Database,tr,active);
                    GeneratedBlockCleanup.Run(doc.Database,tr);
                    tr.Commit();
                }
                doc.TransactionManager.QueueForGraphicsFlush();
                doc.Editor.Regen();
                doc.Editor.WriteMessage("\nОбновлено таблиц: "+count);
            }
            catch(System.Exception ex)
            {
                var log=Diagnostics.Write(ex);
                doc.Editor.WriteMessage("\nТаблицы: "+ex.Message+"\nЖурнал: "+log);
            }
        }
        [CommandMethod("NAEXPORTCSV",CommandFlags.Modal)]
        public void ExportCsv()
        {
            Diagnostics.Begin("NAEXPORTCSV");
            var doc=AcApp.DocumentManager.MdiActiveDocument;
            if(doc==null)return;
            try
            {
                AssemblyMark m;TablePlan spec;
                using(var tr=doc.Database.TransactionManager.StartTransaction())
                {
                    m=AssemblyDrawing.Load(doc.Database,tr);
                    if(m==null)throw new InvalidOperationException("В текущем DWG нет марки.");
                    AssemblyDrawing.Synchronize(doc.Database,tr,m);
                    spec=MarkSpecification(doc.Database,tr,m);
                    tr.Commit();
                }
                using(var dlg=new System.Windows.Forms.SaveFileDialog{Filter="CSV (*.csv)|*.csv",FileName=m.Code+"-spec-vrs.csv",OverwritePrompt=true})
                {
                    if(dlg.ShowDialog()!=System.Windows.Forms.DialogResult.OK)return;
                    var content=AssemblyReporting.ToCsv(spec)+"\r\n"+AssemblyReporting.ToCsv(AssemblyReporting.BuildMarkVrs(m));
                    File.WriteAllText(dlg.FileName,content,new UTF8Encoding(true));
                    doc.Editor.WriteMessage("\nСпецификация и ВРС выгружены: "+dlg.FileName);
                }
            }
            catch(System.Exception ex)
            {
                var log=Diagnostics.Write(ex);
                doc.Editor.WriteMessage("\nCSV: "+ex.Message+"\nЖурнал: "+log);
            }
        }
    }
}
