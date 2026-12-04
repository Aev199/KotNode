using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using KotNode.Core;

namespace KotNode.AutoCAD
{
    // Synchronizes native ModelSpace Dimensions and MLeaders attached to parametric views.
    // Preserves manual offsets of dimension lines and leader landings across view MOVE and NAUPDATEVIEW.
    public static class ViewAnnotationDrawing
    {
        internal const string TagKey="KOTNODE_VIEW_ANNO_1";
        internal const string AxisLayer="NA_AXIS",AnnoLayer="NA_ANNOTATION";

        public sealed class AnnoTag
        {
            public Guid ViewId { get; set; }
            public Guid AnnotationId { get; set; }
            public string Kind { get; set; } // "dim" | "leader" | "callout_start" | "callout_end" | "callout_view" | "callout_aux" | "title"
            public string SelfHandle { get; set; }
            public double LastViewX { get; set; }
            public double LastViewY { get; set; }
            public double LastRefX { get; set; }
            public double LastRefY { get; set; }
            public string LastArrowHandle { get; set; }
            public double LastOffsetX { get; set; }
            public double LastOffsetY { get; set; }
            public double? LastTextOffsetX { get; set; }
            public double? LastTextOffsetY { get; set; }
            public int[] LeaderLines { get; set; }
            public double CombTipShiftX { get; set; }
            public double CombTipShiftY { get; set; }
            public double EndRefX { get; set; }
            public double EndRefY { get; set; }
            public double AuxX { get; set; }
            public double AuxY { get; set; }
            public int AuxIndex { get; set; }
        }

        internal static void EnsureStylesAndLayers(Database db,Transaction tr)
        {
            var types=(LinetypeTable)tr.GetObject(db.LinetypeTableId,OpenMode.ForRead);
            const string center="NA_CENTER";
            if(!types.Has(center))
            {
                types.UpgradeOpen();
                var lt=new LinetypeTableRecord{Name=center,AsciiDescription="KotNode axis centerline",PatternLength=18,NumDashes=4};
                lt.SetDashLengthAt(0,12);lt.SetDashLengthAt(1,-2);lt.SetDashLengthAt(2,2);lt.SetDashLengthAt(3,-2);
                types.Add(lt);tr.AddNewlyCreatedDBObject(lt,true);
            }
            var layers=(LayerTable)tr.GetObject(db.LayerTableId,OpenMode.ForRead);
            if(!layers.Has(AxisLayer))
            {
                if(!layers.IsWriteEnabled)layers.UpgradeOpen();
                var l=new LayerTableRecord{Name=AxisLayer,Color=Color.FromColorIndex(ColorMethod.ByAci,1),LinetypeObjectId=types[center],LineWeight=LineWeight.LineWeight013};
                layers.Add(l);tr.AddNewlyCreatedDBObject(l,true);
            }
            if(!layers.Has(AnnoLayer))
            {
                if(!layers.IsWriteEnabled)layers.UpgradeOpen();
                var l=new LayerTableRecord{Name=AnnoLayer,Color=Color.FromColorIndex(ColorMethod.ByAci,7),LinetypeObjectId=types["Continuous"],LineWeight=LineWeight.LineWeight018};
                layers.Add(l);tr.AddNewlyCreatedDBObject(l,true);
            }
            CadPalette.Ensure(db,tr);
            var styles=(TextStyleTable)tr.GetObject(db.TextStyleTableId,OpenMode.ForRead);
            if(!styles.Has("NA_ISOCPEUR"))
            {
                styles.UpgradeOpen();
                var s=new TextStyleTableRecord{Name="NA_ISOCPEUR",FileName="isocpeur.ttf"};
                styles.Add(s);tr.AddNewlyCreatedDBObject(s,true);
            }
        }
        internal static ObjectId TextStyleId(Database db,Transaction tr)
        {
            EnsureStylesAndLayers(db,tr);
            return ((TextStyleTable)tr.GetObject(db.TextStyleTableId,OpenMode.ForRead))["NA_ISOCPEUR"];
        }
        internal static ObjectId DimStyleId(Database db,Transaction tr)
        {
            EnsureStylesAndLayers(db,tr);
            var styles=(DimStyleTable)tr.GetObject(db.DimStyleTableId,OpenMode.ForRead);
            if(styles.Has("NA_DIM_1"))
            {
                var existing=(DimStyleTableRecord)tr.GetObject(styles["NA_DIM_1"],OpenMode.ForWrite);
                existing.Dimtsz=1.25;existing.Dimdle=1.25;
                return existing.ObjectId;
            }
            var blocks=(BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForRead);
            ObjectId tick;
            if(blocks.Has("NA_TICK_1"))tick=blocks["NA_TICK_1"];
            else
            {
                blocks.UpgradeOpen();
                var arrow=new BlockTableRecord{Name="NA_TICK_1"};
                tick=blocks.Add(arrow);tr.AddNewlyCreatedDBObject(arrow,true);
                var line=new Line(new Point3d(-0.5,-0.5,0),new Point3d(0.5,0.5,0)){LineWeight=LineWeight.LineWeight030};
                arrow.AppendEntity(line);tr.AddNewlyCreatedDBObject(line,true);
            }
            styles.UpgradeOpen();
            var st=new DimStyleTableRecord
            {
                Name="NA_DIM_1",Dimtxsty=TextStyleId(db,tr),Dimtxt=2.5,Dimasz=1.875,Dimdec=0,
                Dimtad=1,Dimexe=1.125,Dimexo=0.625,Dimgap=0.625,Dimdle=1.25,Dimtsz=1.25,Dimtix=false,Dimtmove=2,
                Dimblk=tick,Dimblk1=tick,Dimblk2=tick,Dimsah=true,Dimtoh=false,Dimtih=false
            };
            var id=styles.Add(st);tr.AddNewlyCreatedDBObject(st,true);
            return id;
        }
        internal static AnnoTag ReadTag(Entity e,Transaction tr)
        {
            if(e==null||e.ExtensionDictionary.IsNull)return null;
            var dict=(DBDictionary)tr.GetObject(e.ExtensionDictionary,OpenMode.ForRead);
            var tag=AssemblyDrawing.Read<AnnoTag>(dict,TagKey,tr);
            return tag!=null&&tag.SelfHandle==e.Handle.ToString()?tag:null;
        }
        static void WriteTag(Entity e,Transaction tr,AnnoTag tag)
        {
            if(!e.IsWriteEnabled)e.UpgradeOpen();
            if(e.ExtensionDictionary.IsNull)e.CreateExtensionDictionary();
            tag.SelfHandle=e.Handle.ToString();
            AssemblyDrawing.Write((DBDictionary)tr.GetObject(e.ExtensionDictionary,OpenMode.ForRead),TagKey,tag,tr);
        }
        static ObjectId LeaderArrow(Database db,Transaction tr,bool dot,bool weld=false)
        {
            string name=dot?"NA_POSITION_DOT_2":weld?"NA_WELD_FILLED_ARROW_2":"NA_OPEN_ARROW_2";
            var blocks=(BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForRead);
            if(blocks.Has(name))return blocks[name];
            blocks.UpgradeOpen();
            var block=new BlockTableRecord{Name=name};var id=blocks.Add(block);tr.AddNewlyCreatedDBObject(block,true);
            if(dot)
            {
                for(int i=0;i<16;i++)
                {
                    double a=2*Math.PI*i/16,b=2*Math.PI*(i+1)/16;
                    var solid=new Solid(Point3d.Origin,new Point3d(.16*Math.Cos(a),.16*Math.Sin(a),0),
                        new Point3d(.16*Math.Cos(b),.16*Math.Sin(b),0),new Point3d(.16*Math.Cos(b),.16*Math.Sin(b),0));
                    block.AppendEntity(solid);tr.AddNewlyCreatedDBObject(solid,true);
                }
            }
            else if(weld)
            {
                // A filled half-arrow: tip at origin, all geometry on one side of the axis.
                // A new block name ensures existing DWGs do not reuse the open arrow.
                var tail=new Point3d(-0.34,0,0);
                var solid=new Solid(Point3d.Origin,new Point3d(-1.05,0.34,0),tail,tail);
                solid.Layer="0";solid.ColorIndex=0;
                block.AppendEntity(solid);tr.AddNewlyCreatedDBObject(solid,true);
            }
            else foreach(double side in new[]{-1.0,1.0})
            {
                var line=new Line(Point3d.Origin,new Point3d(-1,side*.18,0));
                block.AppendEntity(line);tr.AddNewlyCreatedDBObject(line,true);
            }
            // AutoCAD clips the native leader at the custom arrow's nominal length.
            // The visible head (especially a dot) need not extend that far on its axis.
            // Supply the missing axial segment inside the arrow block, with a tiny
            // overlap at both ends. Keep the insertion point at the true anchor.
            var stem=new Line(new Point3d(dot?-.14:weld?-.30:0,0,0),new Point3d(-1.05,0,0))
            {Layer="0",ColorIndex=0,Linetype="ByBlock",LineWeight=LineWeight.ByBlock};
            block.AppendEntity(stem);tr.AddNewlyCreatedDBObject(stem,true);
            return id;
        }
        internal static Point3d LeaderElbow(MLeader leader)
        {
            var lines=leader.GetLeaderIndexes().Cast<int>().SelectMany(i=>leader.GetLeaderLineIndexes(i).Cast<int>()).ToList();
            return lines.Count>0?leader.GetLastVertex(lines[0]):leader.TextLocation;
        }
        static Point3d ToWorld(Matrix3d xform,Point2 p)=>new Point3d(p.X,p.Y,0).TransformBy(xform);
        internal static int[] SetCombGeometry(MLeader leader,Matrix3d xform,IList<Point2> tips,Point2 landing,double scale)
        {
            // All teeth and rail segments belong to the SAME native entity.
            // Each extra leader line bends onto the rail before reaching the
            // shared elbow, so MOVE, grips and UNDO transform the whole comb.
            foreach(int index in leader.GetLeaderIndexes().Cast<int>().ToArray())leader.RemoveLeader(index);
            leader.LeaderLineType=LeaderType.StraightLeader;
            int group=leader.AddLeader();var lines=new List<int>();
            var elbow=ToWorld(xform,landing);
            for(int i=0;i<tips.Count;i++)
            {
                var tip=ToWorld(xform,tips[i]);int line=leader.AddLeaderLine(group);
                var joint=ToWorld(xform,new Point2(tips[i].X+landing.X-tips[0].X,landing.Y));
                Diagnostics.Step("Гребёнка: ветвь "+(i+1)+"/"+tips.Count+", построение от общей полки к стрелке");
                // In a shared cluster AutoCAD 2021 can reject AddLastVertex
                // with eInvalidContext. Build the identical path backwards by
                // inserting new heads; never append another cluster tail.
                int initial=leader.VerticesCount(line);
                Diagnostics.Step("Гребёнка: исходных вершин в ветви "+initial);
                if(initial==0)leader.AddFirstVertex(line,elbow);
                else
                {
                    while(leader.VerticesCount(line)>1)leader.RemoveFirstVertex(line);
                    leader.SetFirstVertex(line,elbow);
                }
                if(i>0&&joint.DistanceTo(elbow)>1e-6)leader.AddFirstVertex(line,joint);
                leader.AddFirstVertex(line,tip);lines.Add(line);
            }
            leader.SetDogleg(group,landing.X<tips[0].X?-Vector3d.XAxis:Vector3d.XAxis);
            leader.SetDoglegLength(group,scale*5);leader.LandingGap=0;
            // Native content changes can adjust the common endpoint. Restore the
            // complete path after the text/dogleg have been configured.
            leader.SetLastVertex(lines[0],elbow);
            for(int i=0;i<lines.Count;i++)
            {
                leader.SetFirstVertex(lines[i],ToWorld(xform,tips[i]));
                if(leader.VerticesCount(lines[i])>2)
                    leader.SetVertex(lines[i],1,ToWorld(xform,new Point2(tips[i].X+landing.X-tips[0].X,landing.Y)));
            }
            return lines.ToArray();
        }
        // Native text/landing grips move the shared tail but leave intermediate
        // vertices in place. Reconstruct the rail from the current arrow tips
        // and tail, without moving the anchors or changing the MLeader content.
        internal static bool RepairCombRail(MLeader leader,IList<int> lines)
        {
            if(lines==null||lines.Count<2||lines.Any(i=>leader.VerticesCount(i)<2))return false;
            var first=leader.GetFirstVertex(lines[0]);var elbow=leader.GetLastVertex(lines[0]);
            bool changed=false;
            foreach(int line in lines.Skip(1))
            {
                if(leader.VerticesCount(line)!=3)continue;
                var tip=leader.GetFirstVertex(line);
                var joint=new Point3d(tip.X+elbow.X-first.X,elbow.Y,elbow.Z);
                if(leader.GetVertex(line,1).DistanceTo(joint)<=1e-6)continue;
                if(!leader.IsWriteEnabled)leader.UpgradeOpen();
                leader.SetVertex(line,1,joint);changed=true;
            }
            return changed;
        }
        static Dimension CreateDimension(Database db,Transaction tr,Matrix3d xform,ResolvedDimension rd)
        {
            var style=DimStyleId(db,tr);
            var a=ToWorld(xform,rd.A);var b=ToWorld(xform,rd.B);var line=ToWorld(xform,rd.LinePoint);
            var text=rd.Source.TextOverride??"";
            switch(rd.Source.Kind)
            {
                case ViewDimensionKind.Horizontal: return new RotatedDimension(0,a,b,line,text,style);
                case ViewDimensionKind.Vertical: return new RotatedDimension(Math.PI/2,a,b,line,text,style);
                case ViewDimensionKind.Aligned: return new AlignedDimension(a,b,line,text,style);
                case ViewDimensionKind.Diameter: return new DiametricDimension(a,b,Math.Max(10,Math.Sqrt(rd.Source.OffsetX*rd.Source.OffsetX+rd.Source.OffsetY*rd.Source.OffsetY)-rd.Radius),text,style);
                case ViewDimensionKind.Angular:
                    if(rd.Source.AngularByLines)return new LineAngularDimension2{XLine1Start=ToWorld(xform,rd.LineAStart),XLine1End=ToWorld(xform,rd.LineAEnd),
                        XLine2Start=ToWorld(xform,rd.LineBStart),XLine2End=ToWorld(xform,rd.LineBEnd),ArcPoint=line,DimensionText=text,DimensionStyle=style};
                    return new Point3AngularDimension(ToWorld(xform,rd.Center),a,b,line,text,style);
                case ViewDimensionKind.Radius: return new RadialDimension(ToWorld(xform,rd.Center),a,Math.Max(10,Math.Sqrt(rd.Source.OffsetX*rd.Source.OffsetX+rd.Source.OffsetY*rd.Source.OffsetY)-rd.Radius),text,style);
                default: throw new InvalidOperationException("Неизвестный тип размера.");
            }
        }
        static void ApplyDimensionGeometry(Dimension d,Matrix3d xform,ResolvedDimension rd)
        {
            var a=ToWorld(xform,rd.A);var b=ToWorld(xform,rd.B);var line=ToWorld(xform,rd.LinePoint);
            if(d is RotatedDimension rot){rot.Rotation=rd.Source.Kind==ViewDimensionKind.Vertical?Math.PI/2:0;rot.XLine1Point=a;rot.XLine2Point=b;rot.DimLinePoint=line;}
            else if(d is AlignedDimension al){al.XLine1Point=a;al.XLine2Point=b;al.DimLinePoint=line;}
            else if(d is DiametricDimension dia){dia.ChordPoint=a;dia.FarChordPoint=b;dia.LeaderLength=Math.Max(5,Math.Sqrt(rd.Source.OffsetX*rd.Source.OffsetX+rd.Source.OffsetY*rd.Source.OffsetY)-rd.Radius);}
            else if(d is LineAngularDimension2 twoLines){twoLines.XLine1Start=ToWorld(xform,rd.LineAStart);twoLines.XLine1End=ToWorld(xform,rd.LineAEnd);
                twoLines.XLine2Start=ToWorld(xform,rd.LineBStart);twoLines.XLine2End=ToWorld(xform,rd.LineBEnd);twoLines.ArcPoint=line;}
            else if(d is Point3AngularDimension angular){angular.CenterPoint=ToWorld(xform,rd.Center);angular.XLine1Point=a;angular.XLine2Point=b;angular.ArcPoint=line;}
            else if(d is RadialDimension rad){rad.Center=ToWorld(xform,rd.Center);rad.ChordPoint=a;rad.LeaderLength=Math.Max(5,Math.Sqrt(rd.Source.OffsetX*rd.Source.OffsetX+rd.Source.OffsetY*rd.Source.OffsetY)-rd.Radius);}
        }
        internal static void EraseForView(Database db,Transaction tr,Guid viewId)
        {
            foreach(ObjectId id in AssemblyDrawing.ModelSpace(db,tr))
            {
                if(id.IsErased)continue;
                var entity=tr.GetObject(id,OpenMode.ForRead) as Entity;
                if(ReadTag(entity,tr)?.ViewId!=viewId)continue;
                if(!entity.IsWriteEnabled)entity.UpgradeOpen();entity.Erase();
            }
        }
        internal static void CaptureOffsets(Database db,Transaction tr,AssemblyViews.Entry entry)
            =>CaptureOffsets(db,tr,new[]{entry});
        internal static void CaptureOffsets(Database db,Transaction tr,IEnumerable<AssemblyViews.Entry> source)
        {
            var entries=source.ToList();
            var existing=entries.ToDictionary(e=>e.Data.Id,e=>new List<Tuple<Entity,AnnoTag>>());
            foreach(ObjectId id in AssemblyDrawing.ModelSpace(db,tr))
            {
                if(id.IsErased)continue;
                var entity=tr.GetObject(id,OpenMode.ForRead) as Entity;
                var tag=ReadTag(entity,tr);
                if(tag!=null&&existing.TryGetValue(tag.ViewId,out var items))items.Add(Tuple.Create(entity,tag));
            }
            foreach(var entry in entries)CaptureOffsets(entry,existing[entry.Data.Id]);
        }
        static void CaptureOffsets(AssemblyViews.Entry entry,List<Tuple<Entity,AnnoTag>> existing)
        {
            var data=entry.Data;
            var toLocal=entry.Reference.BlockTransform.Inverse();
            var capturedChains=new HashSet<Guid>();
            foreach(var item in existing)
            {
                var e=item.Item1;var tag=item.Item2;
                var viewDelta=new Vector3d(entry.Reference.Position.X-tag.LastViewX,entry.Reference.Position.Y-tag.LastViewY,0).TransformBy(toLocal);
                var lastRef=new Point2(tag.LastRefX,tag.LastRefY);
                var delta=new Point2(viewDelta.X,viewDelta.Y);
                if(tag.Kind=="dim"&&e is Dimension dim)
                {
                    var modelDim=ArrayAnnotations.Find(RuleViewAnnotations.CachedDimensions(data),tag.AnnotationId,out var chainOwner);
                    if(modelDim==null)continue;
                    Point3d actualPt,reference;
                    if(dim is RotatedDimension rd){actualPt=rd.DimLinePoint;reference=rd.XLine1Point+(rd.XLine2Point-rd.XLine1Point)*0.5;}
                    else if(dim is AlignedDimension ad){actualPt=ad.DimLinePoint;reference=ad.XLine1Point+(ad.XLine2Point-ad.XLine1Point)*0.5;}
                    else if(dim is LineAngularDimension2 twoLines)
                    {
                        var u=twoLines.XLine1End-twoLines.XLine1Start;var v=twoLines.XLine2End-twoLines.XLine2Start;
                        var q=twoLines.XLine2Start-twoLines.XLine1Start;double det=u.X*v.Y-u.Y*v.X;
                        if(Math.Abs(det)<1e-9*u.Length*v.Length)continue;
                        reference=twoLines.XLine1Start+u*((q.X*v.Y-q.Y*v.X)/det);actualPt=twoLines.ArcPoint;
                    }
                    else if(dim is Point3AngularDimension angular){reference=angular.CenterPoint;actualPt=angular.ArcPoint;}
                    else if(dim is RadialDimension radial){reference=radial.Center;actualPt=dim.TextPosition;}
                    else if(dim is DiametricDimension diameter){reference=diameter.ChordPoint+(diameter.FarChordPoint-diameter.ChordPoint)*0.5;actualPt=dim.TextPosition;}
                    else continue;
                    var local=actualPt.TransformBy(toLocal);var localRef=reference.TransformBy(toLocal);
                    var lineOffset=AnnotationPlacement.Capture(new Point2(local.X,local.Y),new Point2(localRef.X,localRef.Y),lastRef,delta);
                    if(dim is RotatedDimension||dim is AlignedDimension||dim is Point3AngularDimension||dim is LineAngularDimension2||!dim.UsingDefaultTextPosition)
                    {
                        var offset=lineOffset;
                        if(chainOwner==modelDim||!capturedChains.Contains(chainOwner.Id))
                        {
                            bool moved=chainOwner.Chain==null?!Near(offset.X,tag.LastOffsetX)||!Near(offset.Y,tag.LastOffsetY):
                                chainOwner.Kind==ViewDimensionKind.Horizontal?!Near(offset.Y,tag.LastOffsetY):!Near(offset.X,tag.LastOffsetX);
                            if(moved)
                            {
                                ArrayAnnotations.CaptureChainOffset(chainOwner,modelDim,offset.X,offset.Y);
                                chainOwner.Layout=chainOwner.Layout?.Rebase(new Point2(lastRef.X+offset.X,lastRef.Y+offset.Y));capturedChains.Add(chainOwner.Id);
                            }
                        }
                    }
                    if(!dim.UsingDefaultTextPosition)
                    {
                        var text=dim.TextPosition.TransformBy(toLocal);
                        var offset=AnnotationPlacement.Capture(new Point2(text.X,text.Y),new Point2(localRef.X,localRef.Y),lastRef,delta);
                        if(!tag.LastTextOffsetX.HasValue||!Near(offset.X,tag.LastTextOffsetX.Value)||!Near(offset.Y,tag.LastTextOffsetY.Value))
                        {
                            modelDim.TextOffsetX=offset.X;modelDim.TextOffsetY=offset.Y;
                            double oldScale=chainOwner.Layout?.LastScale??(dim.Dimscale>0?dim.Dimscale:20);
                            modelDim.TextPlacement=new Point2((offset.X-lineOffset.X)/oldScale,(offset.Y-lineOffset.Y)/oldScale);
                        }
                    }
                    else {modelDim.TextOffsetX=null;modelDim.TextOffsetY=null;modelDim.TextPlacement=null;}
                }
                else if(tag.Kind=="leader"&&e is MLeader ml)
                {
                    var leader=RuleViewAnnotations.CachedLeaders(data).FirstOrDefault(x=>x.Id==tag.AnnotationId);
                    if(leader==null)continue;
                    var lines=ml.GetLeaderIndexes().Cast<int>().SelectMany(j=>ml.GetLeaderLineIndexes(j).Cast<int>()).ToList();
                    if(lines.Count==0)continue;
                    var local=ml.GetLastVertex(lines[0]).TransformBy(toLocal);var localRef=ml.GetFirstVertex(lines[0]).TransformBy(toLocal);
                    var offset=AnnotationPlacement.Capture(new Point2(local.X-tag.CombTipShiftX,local.Y),new Point2(localRef.X-tag.CombTipShiftX,localRef.Y-tag.CombTipShiftY),lastRef,delta);
                    if(!Near(offset.X,tag.LastOffsetX)||!Near(offset.Y,tag.LastOffsetY))
                    {
                        leader.LandingOffsetX=offset.X;leader.LandingOffsetY=offset.Y;
                        leader.Layout=leader.Layout?.Rebase(new Point2(lastRef.X+offset.X,lastRef.Y+offset.Y));
                        if(leader.CombLanding!=null)leader.CombLanding=new Point2(lastRef.X+offset.X,lastRef.Y+offset.Y);
                    }
                    var arrow=ml.ArrowSymbolId.IsNull?"":ml.ArrowSymbolId.Handle.ToString();
                    if(tag.LastArrowHandle==null||arrow!=tag.LastArrowHandle){leader.HasArrowOverride=true;leader.ArrowBlockHandle=arrow;}
                }
                else if((tag.Kind=="callout_start"||tag.Kind=="callout_end")&&e is Polyline cpl&&cpl.NumberOfVertices>=2)
                {
                    var callout=RuleViewAnnotations.CachedCallouts(data).FirstOrDefault(x=>x.Id==tag.AnnotationId);
                    if(callout==null)continue;
                    var v0=cpl.GetPoint3dAt(0).TransformBy(toLocal);
                    var v1=cpl.GetPoint3dAt(1).TransformBy(toLocal);
                    var old0=new Point2(tag.LastRefX+tag.LastOffsetX+tag.CombTipShiftX,tag.LastRefY+tag.LastOffsetY+tag.CombTipShiftY);
                    var old1=new Point2(old0.X+tag.AuxX,old0.Y+tag.AuxY);
                    var step=CaptureEndpointPairDelta(new Point2(v0.X,v0.Y),new Point2(v1.X,v1.Y),old0,old1,delta);
                    if(tag.Kind=="callout_start"){callout.StartOffsetX=tag.LastOffsetX+step.X;callout.StartOffsetY=tag.LastOffsetY+step.Y;}
                    else{callout.EndOffsetX=tag.LastOffsetX+step.X;callout.EndOffsetY=tag.LastOffsetY+step.Y;}
                }
                else if(tag.Kind=="callout_view"&&e is Line cline)
                {
                    var callout=RuleViewAnnotations.CachedCallouts(data).FirstOrDefault(x=>x.Id==tag.AnnotationId);
                    if(callout==null)continue;
                    var tipPt=cline.EndPoint.TransformBy(toLocal);
                    var tailPt=cline.StartPoint.TransformBy(toLocal);
                    var oldTip=new Point2(tag.LastRefX+tag.LastOffsetX,tag.LastRefY+tag.LastOffsetY);
                    var oldTail=new Point2(tag.EndRefX+tag.AuxX,tag.EndRefY+tag.AuxY);
                    bool viewMoved=Math.Abs(delta.X)+Math.Abs(delta.Y)>1e-6;
                    bool stayedInWorld=viewMoved&&Near(tipPt.X,oldTip.X-delta.X)&&Near(tipPt.Y,oldTip.Y-delta.Y)&&Near(tailPt.X,oldTail.X-delta.X)&&Near(tailPt.Y,oldTail.Y-delta.Y);
                    if(!stayedInWorld)
                    {
                        callout.StartOffsetX=tag.LastOffsetX+(tipPt.X-oldTip.X);
                        callout.StartOffsetY=tag.LastOffsetY+(tipPt.Y-oldTip.Y);
                        callout.EndOffsetX=tag.AuxX+(tailPt.X-oldTail.X);
                        callout.EndOffsetY=tag.AuxY+(tailPt.Y-oldTail.Y);
                    }
                }
                else if(tag.Kind=="title"&&e is MText titleMt)
                {
                    var loc=titleMt.Location.TransformBy(toLocal);
                    var oldLoc=new Point2(tag.LastRefX+tag.LastOffsetX,tag.LastRefY+tag.LastOffsetY);
                    bool viewMoved=Math.Abs(delta.X)+Math.Abs(delta.Y)>1e-6;
                    if(!(viewMoved&&Near(loc.X,oldLoc.X-delta.X)&&Near(loc.Y,oldLoc.Y-delta.Y)))
                    {
                        double nx=tag.LastOffsetX+(loc.X-oldLoc.X),ny=tag.LastOffsetY+(loc.Y-oldLoc.Y);
                        if(Math.Abs(nx-(data.TitleOffsetX??0))>1e-6)data.TitleOffsetX=nx;
                        if(Math.Abs(ny-(data.TitleOffsetY??tag.AuxY))>1e-6)data.TitleOffsetY=ny;
                    }
                }
            }
            AnnotationRules.CaptureEdits(data.AnnotationRules);
        }
        static bool Near(double a,double b)=>Math.Abs(a-b)<1e-4;
        static Point2 CaptureEndpointPairDelta(Point2 p0,Point2 p1,Point2 old0,Point2 old1,Point2 delta)
        {
            bool viewMoved=Math.Abs(delta.X)+Math.Abs(delta.Y)>1e-6;
            if(viewMoved&&Near(p0.X,old0.X-delta.X)&&Near(p0.Y,old0.Y-delta.Y)&&Near(p1.X,old1.X-delta.X)&&Near(p1.Y,old1.Y-delta.Y))
                return new Point2(0,0);
            double d0x=p0.X-old0.X,d0y=p0.Y-old0.Y;
            if(Math.Abs(d0x)+Math.Abs(d0y)>1e-6)return new Point2(d0x,d0y);
            return new Point2(p1.X-old1.X,p1.Y-old1.Y);
        }
        static void PrimeLegacyLayout(Database db,Transaction tr,AssemblyMark mark,AssemblyViews.Entry entry)
        {
            var data=entry.Data;
            if(!RuleViewAnnotations.CachedDimensions(data).Any(d=>!d.FixedPlacement&&d.Layout==null)&&
               !RuleViewAnnotations.CachedLeaders(data).Any(l=>!l.FixedPlacement&&l.Layout==null))return;
            var original=AssemblyDrawing.LoadNodes(db,tr).Nodes.FirstOrDefault(n=>n.Id==mark.Id);
            // The saved model is the reliable pre-edit geometry on the first update
            // after upgrading. Do not infer old contours from the resized drawing.
            if(original==null||data.SourceHash!=AssemblyViews.Signature(original)||data.SourceHash==AssemblyViews.Signature(mark))return;
            using(var batch=WeldConnections.BeginReadBatch(original))
            using(var projection=ParametricViewDrawing.BeginBatch(original))
            {
                var raw=ParametricViewDrawing.ComputeRawCurves(original,data);
                var rules=AnnotationRules.Expand(original,data.Id,data.AnnotationRules);
                var dims=(data.Dimensions??new List<ViewDimension>()).Concat(rules.Dimensions).ToList();
                var leaders=(data.Leaders??new List<ViewLeader>()).Concat(rules.Leaders).ToList();
                double scale=original.AnnotationScale??data.AnnotationScale;
                var welds=(data.Welds??new List<ViewWeldOverlay>()).Concat(rules.Welds).Select(w=>WeldCatalog.Effective(original,w)).ToList();
                var rd=ViewAnnotations.ResolveDimensions(dims,raw,welds,scale,out _,null,original);
                var rl=ViewAnnotations.ResolveLeaders(leaders,original,raw,welds,scale,out _);
                ContourPlacement.ApplyDimensions(rd,dims,raw,original,welds,scale);
                ContourPlacement.ApplyLeaders(rl,raw,original,welds,scale);
            }
        }
        internal static void Sync(Database db,Transaction tr,AssemblyMark mark,AssemblyViews.Entry entry,IList<ParametricProjection.Curve2> rawCurves,bool captureOffsets=true)
        {
            EnsureStylesAndLayers(db,tr);
            var data=entry.Data;
            double scale=data.AnnotationScale>0?data.AnnotationScale:20;
            var xform=entry.Reference.BlockTransform;
            var toLocal=xform.Inverse();
            var space=AssemblyDrawing.ModelSpace(db,tr,OpenMode.ForWrite);

            var existing=new List<Tuple<Entity,AnnoTag>>();
            foreach(ObjectId id in space)
            {
                if(id.IsErased)continue;
                var e=tr.GetObject(id,OpenMode.ForRead) as Entity;
                var tag=ReadTag(e,tr);
                if(tag!=null&&tag.ViewId==data.Id)existing.Add(Tuple.Create(e,tag));
            }

            if(captureOffsets)CaptureOffsets(entry,existing);
            PrimeLegacyLayout(db,tr,mark,entry);
            if(data.Leaders?.Any(l=>l.TargetConnectionRuleId!=Guid.Empty)==true)mark.Schema=Math.Max(mark.Schema,31);
            if((data.Leaders?.Any(l=>l.HasArrowOverride)??false)||(data.Breaks?.Count??0)>0||
               (data.Dimensions?.Any(d=>d.Kind==ViewDimensionKind.Angular)??false))mark.Schema=Math.Max(mark.Schema,19);

            if((data.Dimensions?.Any(d=>d.Chain!=null)??false)||(data.Leaders?.Any(l=>l.TargetArrayId!=Guid.Empty||(l.ExtraTargets?.Count??0)>0)??false))mark.Schema=Math.Max(mark.Schema,22);
            if(data.Leaders?.Any(l=>l.HideWeldLeg||l.CombLanding!=null||(l.ExtraTargets?.Count??0)>0||l.TargetArrayId!=Guid.Empty)==true)mark.Schema=Math.Max(mark.Schema,24);
            if(ParametricViewDrawing.Anchors(data).Any(a=>a?.Kind==ViewAnchorKind.EdgeIntersection))mark.Schema=Math.Max(mark.Schema,21);
            var welds=WeldContext.Effective(mark,WeldContext.Sources(db,tr,mark,entry));
            var patches=WeldContext.Patches(mark,data,rawCurves,welds);
            var ruleAnnotations=AnnotationRules.Expand(mark,data.Id,data.AnnotationRules);
            var omitted=AnnotationViewContext.OmittedInstances(mark,data.IncludedPartIds);
            var resolvedDims=ViewAnnotations.ResolveDimensions((data.Dimensions??new List<ViewDimension>()).Concat(ruleAnnotations.Dimensions),rawCurves,welds,scale,out var unmatchedDims,patches,mark,omitted);
            var resolvedLeaders=ViewAnnotations.ResolveLeaders((data.Leaders??new List<ViewLeader>()).Concat(ruleAnnotations.Leaders),mark,rawCurves,welds,scale,out var unmatchedLeaders,patches,omitted,AnnotationRules.DisabledModelConnections(data.AnnotationRules));
            ContourPlacement.ApplyDimensions(resolvedDims,(data.Dimensions??new List<ViewDimension>()).Concat(ruleAnnotations.Dimensions),rawCurves,mark,welds,scale);
            ContourPlacement.ApplyLeaders(resolvedLeaders,rawCurves,mark,welds,scale);
            if(resolvedDims.Any(d=>!d.Source.FixedPlacement)||resolvedLeaders.Any(l=>!l.Source.FixedPlacement))mark.Schema=Math.Max(mark.Schema,34);
            var allViews=AssemblyViews.Find(db,tr,mark).ToDictionary(e=>e.Data.Id,e=>e.Data.Name);
            Func<Guid,string> viewLookup=id=>allViews.TryGetValue(id,out var n)?n:null;
            var resolvedCallouts=ViewAnnotations.ResolveSectionCallouts((data.SectionCallouts??new List<ViewSectionCallout>()).Concat(ruleAnnotations.Callouts),rawCurves,viewLookup,scale,out var unmatchedCallouts,mark,omitted);
            data.UnmatchedAnnotations+=unmatchedDims+unmatchedLeaders+unmatchedCallouts;
            var drawing=AssemblyDrawing.LoadNodes(db,tr);drawing.Put(mark);
            var positions=SheetNumbering.Positions(drawing,mark);
            foreach(var leader in resolvedLeaders.Where(l=>l.Source.Kind==ViewLeaderKind.Position&&string.IsNullOrWhiteSpace(l.Source.CustomText)))
            {
                var target=ArrayAnnotations.LeaderTargets(leader.Source,mark).FirstOrDefault(a=>ViewAnnotations.ResolveAnchor(a,rawCurves,welds,scale,out _,patches,mark)!=null);
                target=ArrayAnchors.Current(mark,target);
                var part=target==null?null:mark.Instances.SingleOrDefault(i=>i.Id==target.InstanceId);
                if(part!=null&&positions.TryGetValue(part.PartId,out var position))leader.Text=position;
            }

            var keep=new HashSet<ObjectId>();
            var dimStyle=DimStyleId(db,tr);
            var textStyle=TextStyleId(db,tr);
            var viewPos=entry.Reference.Position;

            foreach(var rd in resolvedDims)
            {
                var found=existing.FirstOrDefault(x=>x.Item2.Kind=="dim"&&x.Item2.AnnotationId==rd.Source.Id);
                Dimension dim=found?.Item1 as Dimension;
                bool fresh=dim==null;
                if(fresh)
                {
                    dim=CreateDimension(db,tr,xform,rd);
                    dim.SetDatabaseDefaults(db);
                    space.AppendEntity(dim);tr.AddNewlyCreatedDBObject(dim,true);
                }
                else dim.UpgradeOpen();
                dim.DimensionStyle=dimStyle;
                CadPalette.Dimension(dim);
                dim.Dimscale=scale;
                dim.Dimtxt=2.5;dim.Dimasz=1.875;dim.Dimtsz=1.25;dim.Dimdle=1.25;dim.Dimsd1=false;dim.Dimsd2=false;dim.Dimlfac=1;dim.Dimdec=rd.Source.Precision;
                dim.DimensionText=rd.Source.TextOverride??"";
                dim.Annotative=AnnotativeStates.False;
                ApplyDimensionGeometry(dim,xform,rd);
                if(rd.Source.TextOffsetX.HasValue&&rd.Source.TextOffsetY.HasValue)
                {
                    var origin=rd.Center??new Point2((rd.A.X+rd.B.X)/2,(rd.A.Y+rd.B.Y)/2);
                    dim.TextPosition=ToWorld(xform,rd.TextPoint??new Point2(origin.X+rd.Source.TextOffsetX.Value,origin.Y+rd.Source.TextOffsetY.Value));
                    dim.UsingDefaultTextPosition=false;
                }
                else if(rd.Center!=null&&rd.Source.Kind!=ViewDimensionKind.Angular)
                {
                    dim.TextPosition=ToWorld(xform,rd.LinePoint);
                    dim.UsingDefaultTextPosition=false;
                }
                else dim.UsingDefaultTextPosition=true;
                if(rd.Center!=null)
                {
                    dim.Dimtsz=0;dim.Dimdle=0;dim.Dimtmove=1;dim.Dimtoh=true;dim.Dimtih=true;
                    dim.Dimblk=LeaderArrow(db,tr,false);dim.Dimsah=false;
                }
                dim.RecomputeDimensionBlock(true);
                double refX=rd.Center!=null?rd.Center.X:(rd.A.X+rd.B.X)/2;
                double refY=rd.Center!=null?rd.Center.Y:(rd.A.Y+rd.B.Y)/2;
                WriteTag(dim,tr,new AnnoTag
                {
                    ViewId=data.Id,AnnotationId=rd.Source.Id,Kind="dim",
                    LastViewX=viewPos.X,LastViewY=viewPos.Y,
                    LastRefX=refX,LastRefY=refY,
                    LastOffsetX=rd.LinePoint.X-refX,LastOffsetY=rd.LinePoint.Y-refY,
                    LastTextOffsetX=dim.TextPosition.TransformBy(toLocal).X-refX,LastTextOffsetY=dim.TextPosition.TransformBy(toLocal).Y-refY
                });
                keep.Add(dim.ObjectId);
            }

            foreach(var rl in resolvedLeaders)
            {
                var found=existing.FirstOrDefault(x=>x.Item2.Kind=="leader"&&x.Item2.AnnotationId==rl.Source.Id);
                var ml=found?.Item1 as MLeader;
                bool fresh=ml==null;
                if(fresh)
                {
                    ml=new MLeader();
                    ml.SetDatabaseDefaults(db);
                    ml.ContentType=ContentType.MTextContent;
                    ml.Layer=AnnoLayer;
                    ml.Annotative=AnnotativeStates.False;
                    ml.TextHeight=scale*2.5;
                    ml.ArrowSize=scale*2.5;
                    ml.DoglegLength=scale*5;
                    space.AppendEntity(ml);tr.AddNewlyCreatedDBObject(ml,true);
                }
                else ml.UpgradeOpen();
                CadPalette.Leader(ml);
                ml.TextHeight=scale*2.5;ml.ArrowSize=scale*2.5;ml.DoglegLength=scale*5;
                ml.ArrowSymbolId=LeaderArrow(db,tr,rl.Source.Kind==ViewLeaderKind.Position,rl.Source.Kind==ViewLeaderKind.Weld);
                if(rl.Source.HasArrowOverride)
                {
                    if(string.IsNullOrEmpty(rl.Source.ArrowBlockHandle))ml.ArrowSymbolId=ObjectId.Null;
                    else try
                    {
                        var arrowId=db.GetObjectId(false,new Handle(long.Parse(rl.Source.ArrowBlockHandle,System.Globalization.NumberStyles.HexNumber)),0);
                        if(!arrowId.IsErased&&tr.GetObject(arrowId,OpenMode.ForRead) is BlockTableRecord)ml.ArrowSymbolId=arrowId;
                    }
                    catch(Autodesk.AutoCAD.Runtime.Exception){ }
                }
                ml.EnableLanding=true;ml.EnableDogleg=true;ml.ExtendLeaderToText=true;ml.LandingGap=0;
                var attachment=TextAttachmentType.AttachmentBottomLine;
                if(rl.Source.Kind==ViewLeaderKind.Weld&&rl.Source.FullWeldLabel)
                    attachment=TextAttachmentType.AttachmentBottomOfTopLine;
                ml.SetTextAttachmentType(attachment,LeaderDirectionType.LeftLeader);
                ml.SetTextAttachmentType(attachment,LeaderDirectionType.RightLeader);
                using(var mtext=fresh?new MText():ml.MText)
                {
                    // Force a font that contains the right-angle weld leg sign; do not change the drawing text style.
                    mtext.Contents=rl.Source.Kind==ViewLeaderKind.Weld?rl.Text.Replace("◺","{\\fSegoe UI Symbol|b0|i0;◺}"):rl.Text;
                    mtext.ColorIndex=0;
                    mtext.TextHeight=scale*2.5;
                    if(fresh)mtext.TextStyleId=textStyle;
                    ml.MText=mtext;
                }
                var tipWorld=ToWorld(xform,rl.Tip);
                var landWorld=ToWorld(xform,rl.Landing);
                int[] lineIndexes;double tipShiftX=0,tipShiftY=0;
                if(rl.Source.CombLanding!=null||rl.Tips.Count>1)
                {
                    // AutoCAD attaches its native dogleg to the primary branch.
                    // Make that branch the outermost one on the chosen side;
                    // otherwise a growing array can place text inside the rail.
                    var right=rl.Landing.X>=rl.Tip.X;
                    var ordered=(right?rl.Tips.OrderByDescending(p=>p.X):rl.Tips.OrderBy(p=>p.X)).ToList();
                    tipShiftX=ordered[0].X-rl.Tip.X;tipShiftY=ordered[0].Y-rl.Tip.Y;
                    lineIndexes=SetCombGeometry(ml,xform,ordered,new Point2(rl.Landing.X+tipShiftX,rl.Landing.Y),scale);
                }
                else
                {
                    var present=ml.GetLeaderIndexes().Cast<int>().SelectMany(j=>ml.GetLeaderLineIndexes(j).Cast<int>()).ToList();
                    int lineIdx,leaderIdx;
                    if(present.Count>0)
                    {
                        lineIdx=present[0];
                        leaderIdx=ml.GetLeaderIndexes().Cast<int>().First(i=>ml.GetLeaderLineIndexes(i).Cast<int>().Contains(lineIdx));
                    }
                    else
                    {
                        leaderIdx=ml.AddLeader();lineIdx=ml.AddLeaderLine(leaderIdx);
                        ml.AddFirstVertex(lineIdx,tipWorld);ml.AddLastVertex(lineIdx,landWorld);
                    }
                    ml.SetFirstVertex(lineIdx,tipWorld);
                    ml.SetDogleg(leaderIdx,landWorld.X<tipWorld.X?-Vector3d.XAxis:Vector3d.XAxis);
                    ml.SetDoglegLength(leaderIdx,scale*5);ml.LandingGap=0;
                    ml.SetLastVertex(lineIdx,landWorld);
                    lineIndexes=new[]{lineIdx};
                }
                WriteTag(ml,tr,new AnnoTag
                {
                    ViewId=data.Id,AnnotationId=rl.Source.Id,Kind="leader",
                    LastViewX=viewPos.X,LastViewY=viewPos.Y,
                    LastRefX=rl.Tip.X,LastRefY=rl.Tip.Y,
                    LastOffsetX=rl.Landing.X-rl.Tip.X,LastOffsetY=rl.Landing.Y-rl.Tip.Y,
                    LastArrowHandle=ml.ArrowSymbolId.IsNull?"":ml.ArrowSymbolId.Handle.ToString(),
                    LeaderLines=lineIndexes,CombTipShiftX=tipShiftX,CombTipShiftY=tipShiftY
                });
                keep.Add(ml.ObjectId);

            }

            foreach(var rc in resolvedCallouts)
            {
                var cg=rc.Graphics;
                if(rc.Source.SingleArrow)
                {
                    var foundView=existing.FirstOrDefault(x=>x.Item2.Kind=="callout_view"&&x.Item2.AnnotationId==rc.Source.Id);
                    var line=foundView?.Item1 as Line;
                    if(line==null)
                    {
                        line=new Line(ToWorld(xform,rc.ArrowTail),ToWorld(xform,rc.ArrowTip));
                        line.SetDatabaseDefaults(db);space.AppendEntity(line);tr.AddNewlyCreatedDBObject(line,true);
                    }
                    else{line.UpgradeOpen();line.StartPoint=ToWorld(xform,rc.ArrowTail);line.EndPoint=ToWorld(xform,rc.ArrowTip);}
                    line.Layer=CadPalette.SectionMarks;line.ColorIndex=256;
                    WriteTag(line,tr,new AnnoTag
                    {
                        ViewId=data.Id,AnnotationId=rc.Source.Id,Kind="callout_view",
                        LastViewX=viewPos.X,LastViewY=viewPos.Y,
                        LastRefX=rc.AnchorStart.X,LastRefY=rc.AnchorStart.Y,
                        LastOffsetX=rc.Source.StartOffsetX,LastOffsetY=rc.Source.StartOffsetY,
                        EndRefX=rc.AnchorEnd.X,EndRefY=rc.AnchorEnd.Y,
                        AuxX=rc.Source.EndOffsetX,AuxY=rc.Source.EndOffsetY
                    });
                    keep.Add(line.ObjectId);
                }
                else
                {
                    foreach(var seg in new[]{
                        Tuple.Create("callout_start",rc.AnchorStart,rc.Start,rc.StrokeA0,rc.StrokeA1,rc.Source.StartOffsetX,rc.Source.StartOffsetY),
                        Tuple.Create("callout_end",rc.AnchorEnd,rc.End,rc.StrokeB0,rc.StrokeB1,rc.Source.EndOffsetX,rc.Source.EndOffsetY)})
                    {
                        var foundSeg=existing.FirstOrDefault(x=>x.Item2.Kind==seg.Item1&&x.Item2.AnnotationId==rc.Source.Id);
                        var pl=foundSeg?.Item1 as Polyline;
                        var p0w=ToWorld(xform,seg.Item4);var p1w=ToWorld(xform,seg.Item5);
                        if(pl==null)
                        {
                            pl=new Polyline(2);pl.AddVertexAt(0,new Point2d(p0w.X,p0w.Y),0,0,0);pl.AddVertexAt(1,new Point2d(p1w.X,p1w.Y),0,0,0);
                            pl.SetDatabaseDefaults(db);space.AppendEntity(pl);tr.AddNewlyCreatedDBObject(pl,true);
                        }
                        else
                        {
                            pl.UpgradeOpen();
                            while(pl.NumberOfVertices>2)pl.RemoveVertexAt(pl.NumberOfVertices-1);
                            while(pl.NumberOfVertices<2)pl.AddVertexAt(pl.NumberOfVertices,new Point2d(p1w.X,p1w.Y),0,0,0);
                            pl.SetPointAt(0,new Point2d(p0w.X,p0w.Y));pl.SetPointAt(1,new Point2d(p1w.X,p1w.Y));
                        }
                        pl.ConstantWidth=0.7*scale;pl.Layer=CadPalette.SectionMarks;pl.ColorIndex=256;
                        WriteTag(pl,tr,new AnnoTag
                        {
                            ViewId=data.Id,AnnotationId=rc.Source.Id,Kind=seg.Item1,
                            LastViewX=viewPos.X,LastViewY=viewPos.Y,
                            LastRefX=seg.Item2.X,LastRefY=seg.Item2.Y,
                            LastOffsetX=seg.Item6,LastOffsetY=seg.Item7,
                            CombTipShiftX=seg.Item4.X-seg.Item3.X,CombTipShiftY=seg.Item4.Y-seg.Item3.Y,
                            AuxX=seg.Item5.X-seg.Item4.X,AuxY=seg.Item5.Y-seg.Item4.Y
                        });
                        keep.Add(pl.ObjectId);
                    }
                }
                int auxIdx=0;
                if(!rc.Source.SingleArrow)
                {
                    foreach(var s in cg.ThinLines)
                    {
                        int idx=auxIdx++;
                        var foundAux=existing.FirstOrDefault(x=>x.Item2.Kind=="callout_aux"&&x.Item2.AnnotationId==rc.Source.Id&&x.Item2.AuxIndex==idx);
                        var ln=foundAux?.Item1 as Line;
                        if(ln==null){ln=new Line(ToWorld(xform,new Point2(s.X0,s.Y0)),ToWorld(xform,new Point2(s.X1,s.Y1)));ln.SetDatabaseDefaults(db);space.AppendEntity(ln);tr.AddNewlyCreatedDBObject(ln,true);}
                        else{ln.UpgradeOpen();ln.StartPoint=ToWorld(xform,new Point2(s.X0,s.Y0));ln.EndPoint=ToWorld(xform,new Point2(s.X1,s.Y1));}
                        ln.Layer=CadPalette.SectionMarks;ln.ColorIndex=256;
                        WriteTag(ln,tr,new AnnoTag{ViewId=data.Id,AnnotationId=rc.Source.Id,Kind="callout_aux",AuxIndex=idx,LastViewX=viewPos.X,LastViewY=viewPos.Y});
                        keep.Add(ln.ObjectId);
                    }
                }
                foreach(var tri in cg.Arrows)
                {
                    int idx=auxIdx++;
                    var foundAux=existing.FirstOrDefault(x=>x.Item2.Kind=="callout_aux"&&x.Item2.AnnotationId==rc.Source.Id&&x.Item2.AuxIndex==idx);
                    var solid=foundAux?.Item1 as Solid;
                    var t0=ToWorld(xform,tri.Item1);var t1=ToWorld(xform,tri.Item2);var t2=ToWorld(xform,tri.Item3);
                    if(solid==null){solid=new Solid(t0,t1,t2,t2);solid.SetDatabaseDefaults(db);space.AppendEntity(solid);tr.AddNewlyCreatedDBObject(solid,true);}
                    else{solid.UpgradeOpen();solid.SetPointAt(0,t0);solid.SetPointAt(1,t1);solid.SetPointAt(2,t2);solid.SetPointAt(3,t2);}
                    solid.Layer=CadPalette.SectionMarks;solid.ColorIndex=256;
                    WriteTag(solid,tr,new AnnoTag{ViewId=data.Id,AnnotationId=rc.Source.Id,Kind="callout_aux",AuxIndex=idx,LastViewX=viewPos.X,LastViewY=viewPos.Y});
                    keep.Add(solid.ObjectId);
                }
                foreach(var lbl in cg.Labels)
                {
                    int idx=auxIdx++;
                    var foundAux=existing.FirstOrDefault(x=>x.Item2.Kind=="callout_aux"&&x.Item2.AnnotationId==rc.Source.Id&&x.Item2.AuxIndex==idx);
                    var txt=foundAux?.Item1 as DBText;
                    if(txt==null){txt=new DBText();txt.SetDatabaseDefaults(db);space.AppendEntity(txt);tr.AddNewlyCreatedDBObject(txt,true);}
                    else txt.UpgradeOpen();
                    txt.TextString=lbl.Item3;txt.Position=ToWorld(xform,lbl.Item1);txt.Height=lbl.Item2;txt.TextStyleId=textStyle;
                    txt.Layer=CadPalette.SectionMarks;txt.ColorIndex=256;
                    WriteTag(txt,tr,new AnnoTag{ViewId=data.Id,AnnotationId=rc.Source.Id,Kind="callout_aux",AuxIndex=idx,LastViewX=viewPos.X,LastViewY=viewPos.Y});
                    keep.Add(txt.ObjectId);
                }
            }

            if(data.ShowTitle)
            {
                string title=string.IsNullOrWhiteSpace(data.TitleOverride)?data.Name:data.TitleOverride;
                if(data.SinglePartDetail&&string.IsNullOrWhiteSpace(data.TitleOverride)&&data.IncludedPartIds?.Count==1&&positions.TryGetValue(data.IncludedPartIds[0],out var detailPosition))title="Деталь поз. "+detailPosition;
                var rulesExp=AnnotationRules.Expand(mark,data.Id,data.AnnotationRules,false);
                var visible=ViewLineOverrides.Apply(rawCurves,rulesExp.Lines.Concat(data.LineOverrides??new List<ViewLineOverride>()),data.Hidden,out _,mark,omitted);
                var chains=ViewLineOverrides.Chain(visible);
                if(!string.IsNullOrWhiteSpace(title)&&chains.Count>0)
                {
                    var pts=chains.SelectMany(ch=>ch.Segments).SelectMany(s=>new[]{s.At(0),s.At(.5),s.At(1)}).ToList();
                    double baseX=(pts.Min(p=>p.X)+pts.Max(p=>p.X))/2,baseY=pts.Max(p=>p.Y);
                    double offX=data.TitleOffsetX??0,offY=data.TitleOffsetY??(8.0*scale);
                    var foundTitle=existing.FirstOrDefault(x=>x.Item2.Kind=="title"&&x.Item2.AnnotationId==data.Id);
                    var mt=foundTitle?.Item1 as MText;
                    if(mt==null){mt=new MText();mt.SetDatabaseDefaults(db);space.AppendEntity(mt);tr.AddNewlyCreatedDBObject(mt,true);}
                    else mt.UpgradeOpen();
                    mt.TextStyleId=textStyle;mt.TextHeight=3.5*scale;mt.Attachment=AttachmentPoint.BottomCenter;
                    mt.Location=ToWorld(xform,new Point2(baseX+offX,baseY+offY));
                    mt.Contents=title;mt.Layer=CadPalette.SectionMarks;mt.ColorIndex=256;
                    WriteTag(mt,tr,new AnnoTag
                    {
                        ViewId=data.Id,AnnotationId=data.Id,Kind="title",
                        LastViewX=viewPos.X,LastViewY=viewPos.Y,
                        LastRefX=baseX,LastRefY=baseY,
                        LastOffsetX=offX,LastOffsetY=offY,
                        AuxY=8.0*scale
                    });
                    keep.Add(mt.ObjectId);
                }
            }

            foreach(var item in existing)
            {
                if(!item.Item1.IsErased&&!keep.Contains(item.Item1.ObjectId))
                {
                    item.Item1.UpgradeOpen();
                    item.Item1.Erase();
                }
            }
        }
    }
}
