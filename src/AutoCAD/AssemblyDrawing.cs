using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using KotNode.Core;
using ModelJson=KotNode.Core.Json;

namespace KotNode.AutoCAD
{
    // Experimental editor: one assembly per DWG, managed block references in model space.
    // The mark and its graphics are committed in the same database transaction (UNDO-safe).
    public static class AssemblyDrawing
    {
        const string MarkKey="KOTNODE_ASSEMBLY_1";
        const string PartKey="KOTNODE_INSTANCE_1";

        public sealed class PartTag
        {
            public Guid MarkId { get; set; }
            public Guid InstanceId { get; set; }
            public string Handle { get; set; }
        }

        internal static T Read<T>(DBDictionary dict,string key,Transaction tr) where T:class
        {
            if(!dict.Contains(key))return null;
            var xr=(Xrecord)tr.GetObject(dict.GetAt(key),OpenMode.ForRead);
            using(var data=xr.Data)
            {
                if(data==null)throw new InvalidOperationException("Повреждены данные конструктора.");
                return ModelJson.Read<T>(Encoding.UTF8.GetString(data.AsArray().Where(v=>v.TypeCode==310).SelectMany(v=>(byte[])v.Value).ToArray()));
            }
        }
        internal static void Write<T>(DBDictionary dict,string key,T value,Transaction tr)
        {
            if(!dict.IsWriteEnabled)dict.UpgradeOpen();
            Xrecord xr;
            if(dict.Contains(key))xr=(Xrecord)tr.GetObject(dict.GetAt(key),OpenMode.ForWrite);
            else {xr=new Xrecord();dict.SetAt(key,xr);tr.AddNewlyCreatedDBObject(xr,true);}
            var bytes=Encoding.UTF8.GetBytes(ModelJson.Write(value));
            var values=new List<TypedValue>();
            for(int i=0;i<bytes.Length;i+=127)values.Add(new TypedValue(310,bytes.Skip(i).Take(127).ToArray()));
            using(var rb=new ResultBuffer(values.ToArray()))xr.Data=rb;
        }
        static DBDictionary Root(Database db,Transaction tr)
            =>(DBDictionary)tr.GetObject(db.NamedObjectsDictionaryId,OpenMode.ForRead);
        const string NodesKey="KOTNODE_DRAWING_NODES_1";
        internal static DrawingNodes LoadNodes(Database db,Transaction tr)
        {
            var root=Root(db,tr);var nodes=Read<DrawingNodes>(root,NodesKey,tr);
            if(nodes!=null){nodes.Validate();return nodes;}
            var legacy=Read<AssemblyMark>(root,MarkKey,tr);
            nodes=new DrawingNodes();
            if(legacy!=null){legacy.Validate();nodes.Put(legacy);}
            return nodes;
        }
        internal static AssemblyMark Load(Database db,Transaction tr)=>LoadNodes(db,tr).Active();
        internal static void SaveNodes(Database db,Transaction tr,DrawingNodes nodes)
        {
            nodes.Schema=2;SheetNumbering.Refresh(nodes);nodes.Validate();var root=Root(db,tr);
            ModelWeldDrawing.Sync(db,tr,nodes);
            Write(root,NodesKey,nodes,tr);
            AssemblyTableDrawing.UpdateSheetTables(db,tr,nodes);
            GeneratedBlockCleanup.Run(db,tr);
            // Old readers must reject this DWG, not treat it as empty or overwrite
            // an arbitrary node. Current readers always consult NodesKey first.
            Write(root,MarkKey,new AssemblyMark{Schema=5,Code="MULTI",Name="Узлы и листы — требуется Knot 0.3.15 или новее"},tr);
        }
        internal static void Save(Database db,Transaction tr,AssemblyMark mark)
        {
            mark.Validate();var nodes=LoadNodes(db,tr);nodes.Put(mark);SaveNodes(db,tr,nodes);
        }
        internal static BlockTableRecord ModelSpace(Database db,Transaction tr,OpenMode mode=OpenMode.ForRead)
        {
            var bt=(BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForRead);
            return (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace],mode);
        }
        internal static PartTag Tag(BlockReference reference,Transaction tr)
        {
            if(reference.ExtensionDictionary.IsNull)return null;
            var tag=Read<PartTag>((DBDictionary)tr.GetObject(reference.ExtensionDictionary,OpenMode.ForRead),PartKey,tr);
            return tag!=null && tag.Handle==reference.Handle.ToString()?tag:null;
        }
        static void Tag(BlockReference reference,Transaction tr,AssemblyMark mark,PartInstance instance)
        {
            if(reference.ExtensionDictionary.IsNull)reference.CreateExtensionDictionary();
            Write((DBDictionary)tr.GetObject(reference.ExtensionDictionary,OpenMode.ForRead),PartKey,
                new PartTag { MarkId=mark.Id,InstanceId=instance.Id,Handle=reference.Handle.ToString() },tr);
        }
        static Vector3 V(Vector3d v)=>new Vector3(v.X,v.Y,v.Z);
        static Vector3 V(Point3d p)=>new Vector3(p.X,p.Y,p.Z);
        static Vector3d D(Vector3 v)=>new Vector3d(v.X,v.Y,v.Z);
        static Point3d P(Vector3 v)=>new Point3d(v.X,v.Y,v.Z);
        internal static RigidPlacement Placement(BlockReference reference)
        {
            var t=reference.BlockTransform;
            var x=Vector3d.XAxis.TransformBy(t);var y=Vector3d.YAxis.TransformBy(t);var z=Vector3d.ZAxis.TransformBy(t);
            var p=new RigidPlacement { Origin=V(Point3d.Origin.TransformBy(t)),AxisX=V(x),AxisY=V(y) };
            p.Validate();
            if((x.CrossProduct(y)-z).Length>1e-8)throw new InvalidOperationException("Масштабирование и зеркальное отражение деталей не поддерживаются.");
            return p;
        }
        static Matrix3d Transform(RigidPlacement p)
        {
            p.Validate();var x=D(p.AxisX);var y=D(p.AxisY);
            return Matrix3d.AlignCoordinateSystem(Point3d.Origin,Vector3d.XAxis,Vector3d.YAxis,Vector3d.ZAxis,P(p.Origin),x,y,x.CrossProduct(y));
        }
        // Native MOVE/ROTATE are read back on the next constructor command.
        // Ordinary COPY is detached. Missing instances are reconciled on the next saved edit.
        internal static Dictionary<Guid,BlockReference> Synchronize(Database db,Transaction tr,AssemblyMark mark,bool restoreMissing=false)
        {
            var result=new Dictionary<Guid,BlockReference>();
            foreach(ObjectId id in ModelSpace(db,tr))
            {
                var reference=tr.GetObject(id,OpenMode.ForRead) as BlockReference;
                if(reference==null)continue;
                var tag=Tag(reference,tr);
                if(tag==null)continue;
                if(tag.MarkId!=mark.Id)continue;
                if(!mark.Instances.Any(i=>i.Id==tag.InstanceId) || result.ContainsKey(tag.InstanceId))
                    throw new InvalidOperationException("Обнаружена несогласованная деталь конструктора.");
                result.Add(tag.InstanceId,reference);
            }
            foreach(var instance in mark.Instances)
                if(result.TryGetValue(instance.Id,out var reference))
                    {instance.Placement=Placement(reference);CadPalette.Part(db,tr,reference,mark.Parts.Single(p=>p.Id==instance.PartId));}
            if(!restoreMissing)
                mark.RemoveMissingInstances(result.Keys);
            mark.Validate();
            if(restoreMissing)
            {
                // Restore only missing managed instances at their last saved positions.
                foreach(var instance in mark.Instances.Where(i=>!result.ContainsKey(i.Id)))
                {
                    var definition=mark.Parts.Single(p=>p.Id==instance.PartId);
                    var shared=mark.Instances.Where(i=>i.PartId==instance.PartId && result.ContainsKey(i.Id)).Select(i=>result[i.Id]).FirstOrDefault();
                    var geometry=shared==null?Geometry(db,tr,definition):shared.BlockTableRecord;
                    result.Add(instance.Id,Insert(db,tr,mark,instance,geometry));
                }
            }
            return result;
        }
        static string AuxPrefix(AssemblyMark mark)=>"NA_AUX_"+mark.Id.ToString("N")+"_";
        internal static List<Tuple<string,ObjectId[]>> AuxiliaryGroups(Database db,Transaction tr,AssemblyMark mark)
        {
            var result=new List<Tuple<string,ObjectId[]>>();
            var dict=(DBDictionary)tr.GetObject(db.GroupDictionaryId,OpenMode.ForRead);
            foreach(DBDictionaryEntry item in dict)
            {
                if(!item.Key.StartsWith(AuxPrefix(mark),StringComparison.OrdinalIgnoreCase))continue;
                var group=(Group)tr.GetObject(item.Value,OpenMode.ForRead);
                result.Add(Tuple.Create(item.Key,group.GetAllEntityIds().Where(id=>!id.IsErased).ToArray()));
            }
            return result;
        }
        internal static void AddAuxiliary(Database db,Transaction tr,AssemblyMark mark,ObjectId[] ids)
        {
            if(ids.Length==0)throw new InvalidOperationException("Не выбрана вспомогательная графика.");
            var existing=new HashSet<ObjectId>(LoadNodes(db,tr).Nodes.SelectMany(n=>AuxiliaryGroups(db,tr,n)).SelectMany(g=>g.Item2));
            var space=ModelSpace(db,tr);
            foreach(var id in ids)
            {
                var entity=tr.GetObject(id,OpenMode.ForRead) as Entity;
                if(entity==null||entity.OwnerId!=space.ObjectId||existing.Contains(id))
                    throw new InvalidOperationException("Объект уже входит во вспомогательный чертёж или находится вне модели.");
                if(!entity.ExtensionDictionary.IsNull)
                {
                    var tags=(DBDictionary)tr.GetObject(entity.ExtensionDictionary,OpenMode.ForRead);
                    if(tags.Contains(ViewAnnotationDrawing.TagKey)||tags.Contains(AssemblyTableDrawing.TableKey))
                        throw new InvalidOperationException("Управляемое оформление или таблицу нельзя включить во вспомогательную графику.");
                }
                if(entity is BlockReference block && !block.ExtensionDictionary.IsNull &&
                   (((DBDictionary)tr.GetObject(block.ExtensionDictionary,OpenMode.ForRead)).Contains(PartKey)||((DBDictionary)tr.GetObject(block.ExtensionDictionary,OpenMode.ForRead)).Contains(AssemblyViews.Key)))
                    throw new InvalidOperationException("Управляемую деталь или представление нельзя включить во вспомогательную графику.");
            }
            var dict=(DBDictionary)tr.GetObject(db.GroupDictionaryId,OpenMode.ForWrite);
            var group=new Group("Вспомогательная графика "+mark.Code,true);
            dict.SetAt(AuxPrefix(mark)+Guid.NewGuid().ToString("N"),group);
            tr.AddNewlyCreatedDBObject(group,true);
            group.Append(new ObjectIdCollection(ids));
        }
        static Region MakeRegion(Curve curve)
        {
            using(curve)
            {
                var curves=new DBObjectCollection();curves.Add(curve);
                var regions=Region.CreateFromCurves(curves);
                if(regions.Count!=1)
                {
                    foreach(DBObject region in regions)region.Dispose();
                    throw new InvalidOperationException("Не удалось построить сечение детали.");
                }
                return (Region)regions[0];
            }
        }
        static Solid3d Extrude(Curve curve,double length)
        {
            using(var region=MakeRegion(curve))
            {
                var solid=new Solid3d();
                try {solid.Extrude(region,length,0);return solid;}
                catch {solid.Dispose();throw;}
            }
        }
        static Solid3d CircleSolid(double radius,double length)
            =>Extrude(new Circle(Point3d.Origin,Vector3d.ZAxis,radius),length);
        static Polyline Ring(System.Collections.Generic.IList<KotNode.Core.Point2> points)
        {
            var p=new Polyline(points.Count);
            double area=0;
            for(int i=0;i<points.Count;i++)
            {
                var a=points[i];var b=points[(i+1)%points.Count];
                area+=a.X*b.Y-a.Y*b.X;
            }
            for(int i=0;i<points.Count;i++)
            {
                var a=points[area>=0?i:points.Count-1-i];
                p.AddVertexAt(i,new Point2d(a.X,a.Y),0,0,0);
            }
            p.Closed=true;return p;
        }
        static Polyline ContourRing(PlateContour contour)
        {
            var ring=new Polyline();int count=contour.ControlPoints.Count;
            for(int i=0;i<count;i++)
            {
                int index=contour.SignedAreaMm2>=0?i:count-1-i;
                var point=contour.ControlPoints[index];
                double bulge=contour.SignedAreaMm2>=0?contour.Bulges[index]:-contour.Bulges[(index+count-1)%count];
                ring.AddVertexAt(i,new Point2d(point.X,point.Y),bulge,0,0);
            }
            ring.Closed=true;return ring;
        }
        static Solid3d Polygon(PolygonPlateShape p)
        {
            var cylinder=p.PipeEdge?.Oblique;
            bool oblique=cylinder!=null||p.PipeEdge?.StretchX>1;
            Solid3d solid;
            if(cylinder!=null)
            {
                solid=Polygon(cylinder.ChordBlank(p));
                try
                {
                    var axis=new Vector3d(cylinder.SlopeX,cylinder.SlopeY,1).GetNormal();
                    var x=axis.GetPerpendicularVector().GetNormal();
                    var origin=new Point3d(cylinder.CenterX,cylinder.CenterY,0);
                    double extension=(cylinder.Radius+1)/axis.Z;
                    using(var cut=CircleSolid(cylinder.Radius,p.Thickness/axis.Z+2*extension))
                    {
                        cut.TransformBy(Matrix3d.AlignCoordinateSystem(Point3d.Origin,Vector3d.XAxis,Vector3d.YAxis,
                            Vector3d.ZAxis,origin-axis*extension,x,axis.CrossProduct(x),axis));
                        solid.BooleanOperation(BooleanOperationType.BoolSubtract,cut);
                    }
                }
                catch{solid.Dispose();throw;}
            }
            else if(oblique)
            {
                solid=new Solid3d();
                try
                {
                    using(var bottom=ContourRing(p.Contour()))
                    using(var top=ContourRing(p.UpperContour()))
                    {
                        top.TransformBy(Matrix3d.Displacement(new Vector3d(0,0,p.Thickness)));
                        solid.CreateLoftedSolid(new Entity[]{bottom,top},new Entity[0],null,new LoftOptions());
                    }
                }
                catch{solid.Dispose();throw;}
            }
            else solid=Extrude(ContourRing(p.StockContour()),p.Thickness);
            try
            {
                foreach(var hole in p.Holes)
                    using(var cut=Extrude(Ring(hole),p.Thickness))
                        solid.BooleanOperation(BooleanOperationType.BoolSubtract,cut);
                foreach(var hole in p.RoundHoles)
                    using(var cut=Extrude(new Circle(new Point3d(hole.Center.X,hole.Center.Y,0),Vector3d.ZAxis,hole.Radius),p.Thickness))
                        solid.BooleanOperation(BooleanOperationType.BoolSubtract,cut);
                if(p.SideBevel!=null&&!oblique)
                {
                    TrimPlateSide(solid,p.Outer[0],p.Outer[3],p.Thickness,p.SideBevel.LeftShift,true);
                    TrimPlateSide(solid,p.Outer[1],p.Outer[2],p.Thickness,p.SideBevel.RightShift,false);
                    foreach(var corner in p.SideBevel.CornerCutters(p))
                    {
                        using(var region=MakeRegion(ContourRing(corner.Contour)))
                        using(var cutter=new Solid3d())
                        {
                            var direction=new Vector3d(corner.Shift,0,p.Thickness);
                            // Extend the cutter along its path through both broad faces.
                            const double extension=.01;
                            var unit=direction.GetNormal();
                            region.TransformBy(Matrix3d.Displacement(-unit*extension));
                            cutter.CreateExtrudedSolid(region,direction+unit*(2*extension),new SweepOptions());
                            solid.BooleanOperation(BooleanOperationType.BoolSubtract,cutter);
                        }
                    }
                }
                return solid;
            }
            catch {solid.Dispose();throw;}
        }

        static void TrimPlateSide(Solid3d solid,KotNode.Core.Point2 bottom,KotNode.Core.Point2 top,
            double thickness,double shift,bool left)
        {
            if(shift==0)return;
            var along=new Vector3d(top.X-bottom.X,top.Y-bottom.Y,0);
            var through=new Vector3d(shift,0,thickness);
            var inward=along.CrossProduct(through);
            if(!left)inward=-inward;
            using(var plane=new Plane(new Point3d(bottom.X,bottom.Y,0),inward.GetNormal()))
                solid.Slice(plane,false);
        }
        static Solid3d Curved(CurvedPlateShape p)
        {
            double ri=p.InnerRadius,ro=ri+p.Thickness,a=p.AngleRadians;
            if(Math.Abs(a-2*Math.PI)<1e-10)
            {
                var tube=CircleSolid(ro,p.Length);
                try {using(var cut=CircleSolid(ri,p.Length))tube.BooleanOperation(BooleanOperationType.BoolSubtract,cut);return tube;}
                catch {tube.Dispose();throw;}
            }
            int n=(int)Math.Ceiling(a/(Math.PI/2));
            double step=a/n;
            var contour=new Polyline(2*(n+1));
            for(int i=0;i<=n;i++)
                contour.AddVertexAt(i,new Point2d(ro*Math.Cos(i*step),ro*Math.Sin(i*step)),i<n?Math.Tan(step/4):0,0,0);
            for(int i=0;i<=n;i++)
            {
                double angle=a-i*step;
                contour.AddVertexAt(n+1+i,new Point2d(ri*Math.Cos(angle),ri*Math.Sin(angle)),i<n?-Math.Tan(step/4):0,0,0);
            }
            contour.Closed=true;
            return Extrude(contour,p.Length);
        }
        static Solid3d Beam(IBeamShape p)
        {
            if(p.FlangeSlope!=0)
            {
                var section=BeamSection.Contour(p);var outline=new Polyline();
                for(int k=0;k<section.ControlPoints.Count;k++)outline.AddVertexAt(k,new Point2d(section.ControlPoints[k].X,section.ControlPoints[k].Y),section.Bulges[k],0,0);
                outline.Closed=true;return Extrude(outline,p.Length);
            }
            double b=p.Width/2,h=p.Height/2,w=p.WebThickness/2,t=p.FlangeThickness;
            var points=new[]{new KotNode.Core.Point2(-b,-h),new KotNode.Core.Point2(b,-h),
                new KotNode.Core.Point2(b,-h+t),new KotNode.Core.Point2(w,-h+t),new KotNode.Core.Point2(w,h-t),
                new KotNode.Core.Point2(b,h-t),new KotNode.Core.Point2(b,h),new KotNode.Core.Point2(-b,h),
                new KotNode.Core.Point2(-b,h-t),new KotNode.Core.Point2(-w,h-t),new KotNode.Core.Point2(-w,-h+t),
                new KotNode.Core.Point2(-b,-h+t)};
            if(p.RootRadius==0)return Extrude(Ring(points),p.Length);
            var contour=new Polyline();
            double r=p.RootRadius;
            int index=0;
            for(int i=0;i<points.Length;i++)
            {
                var q=points[i];
                if(i!=3&&i!=4&&i!=9&&i!=10)
                {
                    contour.AddVertexAt(index++,new Point2d(q.X,q.Y),0,0,0);continue;
                }
                var prev=points[(i+points.Length-1)%points.Length];
                var next=points[(i+1)%points.Length];
                var incoming=new Vector2d(q.X-prev.X,q.Y-prev.Y).GetNormal();
                var outgoing=new Vector2d(next.X-q.X,next.Y-q.Y).GetNormal();
                contour.AddVertexAt(index++,new Point2d(q.X-r*incoming.X,q.Y-r*incoming.Y),-Math.Tan(Math.PI/8),0,0);
                contour.AddVertexAt(index++,new Point2d(q.X+r*outgoing.X,q.Y+r*outgoing.Y),0,0,0);
            }
            contour.Closed=true;
            return Extrude(contour,p.Length);
        }
        static Solid3d Solid(PartDefinition part)
        {
            part.Validate();
            if(part.Kind==PartKind.Pipe)
            {
                var pipe=part.Pipe;
                var solid=CircleSolid(pipe.OuterDiameter/2,pipe.Length);
                try {using(var inner=CircleSolid(pipe.OuterDiameter/2-pipe.Thickness,pipe.Length))
                    solid.BooleanOperation(BooleanOperationType.BoolSubtract,inner);return solid;}
                catch {solid.Dispose();throw;}
            }
            if(part.Kind==PartKind.RectangularPlate)
            {
                var p=part.Plate;
                var contour=new Polyline(4);
                contour.AddVertexAt(0,new Point2d(0,0),0,0,0);
                contour.AddVertexAt(1,new Point2d(p.Length,0),0,0,0);
                contour.AddVertexAt(2,new Point2d(p.Length,p.Width),0,0,0);
                contour.AddVertexAt(3,new Point2d(0,p.Width),0,0,0);
                contour.Closed=true;
                return Extrude(contour,p.Thickness);
            }
            if(part.Kind==PartKind.PolygonPlate)return Polygon(part.PolygonPlate);
            if(part.Kind==PartKind.CurvedPlate)return Curved(part.CurvedPlate);
            if(part.Kind==PartKind.IBeam)
            {
                var solid=Beam(part.IBeam);
                try
                {
                    if(part.UpperHalfBeam)
                    {
                        using(var plane=new Plane(Point3d.Origin,Vector3d.YAxis))
                            solid.Slice(plane,false);
                    }
                    foreach(var notch in part.FlangeNotches??new List<BeamFlangeNotch>())
                    {
                        var rectangle=BeamFlangeNotches.Rectangle(part.IBeam,notch);
                        // Extend only into air to avoid coincident exterior ACIS faces.
                        const double margin=.01;
                        foreach(var point in rectangle)
                        {
                            if(BeamFlangeNotches.Positive(notch.Wing)&&point.X==part.IBeam.Width/2)point.X+=margin;
                            if(!BeamFlangeNotches.Positive(notch.Wing)&&point.X== -part.IBeam.Width/2)point.X-=margin;
                            point.Y+=point.Y>(BeamFlangeNotches.Upper(notch.Wing)?part.IBeam.Height/2-part.IBeam.FlangeThickness/2:-part.IBeam.Height/2+part.IBeam.FlangeThickness/2)?margin:-margin;
                        }
                        double a=BeamFlangeNotches.Start(part,notch),b=BeamFlangeNotches.End(part,notch);
                        if(a==0)a-=margin;if(b==part.IBeam.Length)b+=margin;
                        using(var cut=Extrude(Ring(rectangle),b-a))
                        {
                            cut.TransformBy(Matrix3d.Displacement(new Vector3d(0,0,a)));
                            solid.BooleanOperation(BooleanOperationType.BoolSubtract,cut);
                        }
                    }
                    return solid;
                }
                catch{solid.Dispose();throw;}
            }
            throw new NotSupportedException("Этот тип детали пока не строится в AutoCAD.");
        }
        static Matrix3d Frame(Point3d origin,Vector3d x,Vector3d y,Vector3d z)
            =>Matrix3d.AlignCoordinateSystem(Point3d.Origin,Vector3d.XAxis,Vector3d.YAxis,Vector3d.ZAxis,origin,x,y,z);

        // Separate tangent ACIS bodies inside one managed definition. Avoid fragile
        // Boolean unions at tangential faces; quantities still count one bar.
        static List<Solid3d> BarBodies(RebarShape bar)
        {
            bar.Validate();
            var points=bar.Points.Select(P).ToArray();
            int n=points.Length;
            var dirs=new Vector3d[n-1];
            var trim=new double[n];var angles=new double[n];
            for(int i=0;i<n-1;i++)dirs[i]=(points[i+1]-points[i]).GetNormal();
            for(int i=1;i<n-1;i++)
            {
                angles[i]=Math.Acos(Math.Max(-1,Math.Min(1,dirs[i-1].DotProduct(dirs[i]))));
                if(angles[i]>1e-8)trim[i]=bar.BendRadii[i-1]*Math.Tan(angles[i]/2);
            }
            var bodies=new List<Solid3d>();
            try
            {
                for(int i=0;i<n-1;i++)
                {
                    var a=points[i]+dirs[i]*trim[i];
                    double length=(points[i+1]-points[i]).Length-trim[i]-trim[i+1];
                    if(length>1e-7)
                    {
                        var z=dirs[i];var x=z.GetPerpendicularVector().GetNormal();var y=z.CrossProduct(x);
                        var body=CircleSolid(bar.Diameter/2,length);bodies.Add(body);
                        body.TransformBy(Frame(a,x,y,z));
                    }
                    int j=i+1;
                    if(j>=n-1 || angles[j]<=1e-8)continue;
                    double r=bar.BendRadii[j-1],angle=angles[j];
                    var tangent=dirs[i];var normal=tangent.CrossProduct(dirs[j]).GetNormal();
                    var radial=tangent.CrossProduct(normal).GetNormal();
                    var start=points[j]-tangent*trim[j];
                    var center=start-radial*r;
                    // Construct circular sweep in a simple local XY frame.
                    using(var path=new Arc(Point3d.Origin,r,0,angle))
                    using(var profile=new Circle(new Point3d(r,0,0),Vector3d.YAxis,bar.Diameter/2))
                    {
                        var body=new Solid3d();bodies.Add(body);
                        body.CreateSweptSolid(profile,path,new SweepOptions());
                        body.TransformBy(Frame(center,radial,tangent,normal));
                    }
                }
                if(bodies.Count==0)throw new InvalidOperationException("Не удалось построить тело стержня.");
                return bodies;
            }
            catch {foreach(var body in bodies)body.Dispose();throw;}
        }
        internal static ObjectId Geometry(Database db,Transaction tr,PartDefinition part)
        {
            var solids=part.Kind==PartKind.Rebar?BarBodies(part.Rebar):new List<Solid3d>{Solid(part)};
            try
            {
                foreach(var solid in solids)MemberCutDrawing.Apply(solid,part);
                var bt=(BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForWrite);
                var block=new BlockTableRecord { Name="NA_"+Guid.NewGuid().ToString("N"),Units=UnitsValue.Millimeters };
                var id=bt.Add(block);tr.AddNewlyCreatedDBObject(block,true);
                foreach(var solid in solids)
                {
                    var body=(Solid3d)solid.Clone();
                    body.SetDatabaseDefaults(db);body.Layer="0";body.ColorIndex=0;
                    block.AppendEntity(body);tr.AddNewlyCreatedDBObject(body,true);
                }
                return id;
            }
            finally {foreach(var solid in solids)solid.Dispose();}
        }
        internal static BlockReference Insert(Database db,Transaction tr,AssemblyMark mark,PartInstance instance,ObjectId geometry)
        {
            var space=ModelSpace(db,tr,OpenMode.ForWrite);
            var reference=new BlockReference(Point3d.Origin,geometry);
            reference.SetDatabaseDefaults(db);
            reference.Visible=ArrayExclusions.IsActive(mark,instance.Id);
            reference.TransformBy(Transform(instance.Placement));
            space.AppendEntity(reference);tr.AddNewlyCreatedDBObject(reference,true);
            Tag(reference,tr,mark,instance);
            CadPalette.Part(db,tr,reference,mark.Parts.Single(p=>p.Id==instance.PartId));
            return reference;
        }
        internal static void Move(BlockReference reference,RigidPlacement placement)
        {
            if(!reference.IsWriteEnabled)reference.UpgradeOpen();
            reference.TransformBy(Transform(placement)*reference.BlockTransform.Inverse());
        }
        internal static void Replace(BlockReference reference,ObjectId geometry)
        {
            if(!reference.IsWriteEnabled)reference.UpgradeOpen();
            reference.BlockTableRecord=geometry;
        }
    }
}
