using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace KotNode.Core
{
    public sealed class PartDetailCell
    {
        public Guid PartId { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
    }
    public sealed class PartDetailOrdinate
    {
        public bool AlongX { get; internal set; }
        public double Value { get; internal set; }
        public Point2 Feature { get; internal set; }
        public Point2 Bend { get; internal set; }
        public Point2 End { get; internal set; }
        public double TextHeight { get; internal set; }
        public string Label=>Value.ToString("0.##",CultureInfo.InvariantCulture);
    }
    public static class PartDetailLayout
    {
        public static bool IsPlate(PartDefinition part)
            =>part.Kind==PartKind.RectangularPlate||part.Kind==PartKind.PolygonPlate;

        public static List<ParametricProjection.Curve2> Sketch(PartDefinition part)
        {
            Guard.Require(IsPlate(part),"Эскиз ведомости доступен для плоского листа.");
            var local=new AssemblyMark();
            local.AddPart(part,new RigidPlacement());
            return ParametricProjection.BuildStable(local,new RigidPlacement()).Curves;
        }

        static IEnumerable<Point2> FacePoints(PolygonPlateShape plate)
        {
            var pipe=plate.PipeEdge;
            if(pipe?.Oblique is PlateObliquePipeCut cut)
            {
                var rim=cut.RimVertices(plate,plate.Thickness);
                foreach(var point in rim)yield return point;
                int index=pipe.EdgeIndex;
                bool left=index==3;
                double a=cut.Angle(rim[index].Y,plate.Thickness);
                double b=cut.Angle(rim[(index+1)%rim.Count].Y,plate.Thickness);
                double extremum=Math.Atan(cut.Shear*cut.YScale/((left?1:-1)*cut.XScale));
                if(extremum>Math.Min(a,b)&&extremum<Math.Max(a,b))
                {
                    var point=cut.Point(extremum,plate.Thickness,left);
                    yield return new Point2(point.X,point.Y);
                }
                yield break;
            }

            if(pipe?.StretchX>1)
            {
                // The contour uses segments for the ellipse. Locate the cut
                // from its true extrema, independent of tessellation density.
                var ring=plate.SideBevel?.Upper(plate).Outer??plate.Outer;
                foreach(var point in ring)yield return point;
                var a=ring[pipe.EdgeIndex];
                var b=ring[(pipe.EdgeIndex+1)%ring.Count];
                double stretch=pipe.StretchX;
                var arc=ContourEdge.Create(new Point2(a.X/stretch,a.Y),new Point2(b.X/stretch,b.Y),pipe.Bulge);
                foreach(var point in arc.Extrema())yield return new Point2(point.X*stretch,point.Y);
                yield break;
            }
            var contour=plate.UpperContour();
            for(int i=0;i<contour.ControlPoints.Count;i++)
            {
                var a=contour.ControlPoints[i];
                if(contour.Bulges[i]==0){yield return a;continue;}
                var b=contour.ControlPoints[(i+1)%contour.ControlPoints.Count];
                foreach(var point in ContourEdge.Create(a,b,contour.Bulges[i]).Extrema())yield return point;
            }
        }

        public static List<PartDetailOrdinate> SketchOrdinates(PartDefinition part)
        {
            var result=new List<PartDetailOrdinate>();
            if(part.Kind!=PartKind.PolygonPlate)return result;
            var plate=part.PolygonPlate;
            var outline=FacePoints(plate).ToArray();
            double minX=outline.Min(p=>p.X),maxX=outline.Max(p=>p.X);
            double minY=outline.Min(p=>p.Y),maxY=outline.Max(p=>p.Y);
            var points=outline.Concat(plate.Holes.SelectMany(ring=>ring)).Concat(plate.RoundHoles.Select(h=>h.Center)).ToArray();

            // All coordinates refer to the same lower and left datum lines
            // of the upper face. A repeated ordinate needs one witness.
            double Offset(double point,double origin)=>Math.Round(point-origin,2,MidpointRounding.AwayFromZero);
            var alongX=points.GroupBy(p=>Offset(p.X,minX)).OrderBy(g=>g.Key)
                .Select(g=>(Value:g.Key,Point:g.OrderBy(p=>p.Y).ThenBy(p=>p.X).First())).ToList();
            var alongY=points.GroupBy(p=>Offset(p.Y,minY)).OrderBy(g=>g.Key)
                .Select(g=>(Value:g.Key,Point:g.OrderBy(p=>p.X).ThenBy(p=>p.Y).First())).ToList();
            if(alongX.Count<=2&&alongY.Count<=2)return result;

            var stock=plate.SideBevel!=null||plate.PipeEdge?.Oblique!=null?plate.StockContour():null;
            double outsideX=Math.Min(minX,stock?.MinX??minX),outsideY=Math.Min(minY,stock?.MinY??minY);
            double span=Math.Max(maxX-outsideX,maxY-outsideY);
            double textHeight=span/Math.Max(13,1.4*Math.Max(alongX.Count,alongY.Count));
            void Add(List<(double Value,Point2 Point)> values,bool x,double min,double max,double edge)
            {
                double pitch=1.4*textHeight;
                double far=Math.Max(max,min+pitch*(values.Count-1));
                double previous=min-pitch;
                for(int i=0;i<values.Count;i++)
                {
                    var entry=values[i];
                    double station=x?entry.Point.X:entry.Point.Y;
                    double label=Math.Min(Math.Max(station,previous+pitch),far-(values.Count-1-i)*pitch);
                    previous=label;
                    result.Add(new PartDetailOrdinate
                    {
                        AlongX=x,Value=entry.Value,Feature=new Point2(entry.Point.X,entry.Point.Y),TextHeight=textHeight,
                        Bend=x?new Point2(station,edge-.5*textHeight):new Point2(edge-.5*textHeight,station),
                        End=x?new Point2(label,edge-1.6*textHeight):new Point2(edge-1.6*textHeight,label)
                    });
                }
            }
            Add(alongX,true,minX,maxX,outsideY);
            Add(alongY,false,minY,maxY,outsideX);
            return result;
        }

        internal static string Dimensions(PartDefinition part)
        {
            if(part.Kind==PartKind.RectangularPlate)
                return FormatDimensions(part.Plate.Length,part.Plate.Width,part.Plate.Thickness);
            var plate=part.PolygonPlate;
            var c=plate.StockContour();
            var lines=new List<string>{FormatDimensions(c.MaxX-c.MinX,c.MaxY-c.MinY,plate.Thickness)};
            lines.AddRange(plate.RoundHoles.GroupBy(h=>h.Radius).OrderBy(g=>g.Key)
                .Select(g=>Quantity(g.Count(),"Ø"+Number(2*g.Key))));
            lines.AddRange(plate.Holes.Select(RectangularOpening).GroupBy(s=>s).OrderBy(g=>g.Key,StringComparer.Ordinal)
                .Select(g=>Quantity(g.Count(),g.Key==null?"контурное отверстие":"отверстие "+g.Key)));
            lines.AddRange((plate.Corners??new List<PlateCorner>()).GroupBy(corner=>new{corner.Kind,corner.Size})
                .OrderBy(g=>g.Key.Kind).ThenBy(g=>g.Key.Size)
                .Select(g=>Quantity(g.Count(),CornerNote(g.Key.Kind,g.Key.Size))));
            if(plate.PipeEdge?.Oblique is PlateObliquePipeCut oblique)
                lines.Add("Эллиптический вырез, полуоси "+FormatDimensions(oblique.MajorRadius,oblique.Radius));
            else if(plate.PipeEdge!=null)
            {
                var edge=plate.PipeEdge;
                double stretch=edge.StretchX>1?edge.StretchX:1;
                var a=plate.Outer[edge.EdgeIndex];var b=plate.Outer[(edge.EdgeIndex+1)%plate.Outer.Count];
                var arc=ContourEdge.Create(new Point2(a.X/stretch,a.Y),new Point2(b.X/stretch,b.Y),edge.Bulge);
                lines.Add(stretch>1?"Эллиптический вырез, полуоси "+FormatDimensions(arc.Radius*stretch,arc.Radius):
                    "Дуговой вырез R"+Number(arc.Radius));
            }
            return string.Join("\n",lines);
        }

        static string RectangularOpening(List<Point2> ring)
        {
            if(ring.Count!=4)return null;
            for(int i=0;i<4;i++)
            {
                var prev=ring[(i+3)%4];var at=ring[i];var next=ring[(i+1)%4];
                double dot=(prev.X-at.X)*(next.X-at.X)+(prev.Y-at.Y)*(next.Y-at.Y);
                if(Math.Abs(dot)>1e-8*PolygonChecks.Distance(prev,at)*PolygonChecks.Distance(at,next))return null;
            }
            double a=PolygonChecks.Distance(ring[0],ring[1]),b=PolygonChecks.Distance(ring[1],ring[2]);
            return FormatDimensions(Math.Max(a,b),Math.Min(a,b));
        }

        static string CornerNote(PlateCornerKind kind,double size)
        {
            if(kind==PlateCornerKind.Fillet)return "Скругление R"+Number(size);
            if(kind==PlateCornerKind.RectangularRelief)return "Вырез "+FormatDimensions(size,size);
            return "Фаска, отступ "+Number(size);
        }

        static string Quantity(int count,string label)
            =>count==1?label:count.ToString(CultureInfo.InvariantCulture)+" × "+label;
        static string Number(double value)=>value.ToString("0.##",CultureInfo.InvariantCulture);
        static string FormatDimensions(params double[] dimensions)
            =>string.Join(" × ",dimensions.Select(Number));

        public static List<ViewDimension> OverallDimensions(Guid instanceId,double paperGap=8)
        {
            Guard.Require(instanceId!=Guid.Empty&&Guard.Positive(paperGap),"Не задан экземпляр или отступ размеров эскиза.");
            return new[]{0,1}.Select(axis=>new ViewDimension{
                Kind=axis==0?ViewDimensionKind.Horizontal:ViewDimensionKind.Vertical,
                AnchorA=new ViewAnchor{Kind=ViewAnchorKind.PartExtremum,InstanceId=instanceId,Axis=axis,Sign=-1},
                AnchorB=new ViewAnchor{Kind=ViewAnchorKind.PartExtremum,InstanceId=instanceId,Axis=axis,Sign=1},
                Layout=axis==0?new ContourPlacement{XMode=0,XValue=.5,YMode=-1,YValue=-paperGap}:
                    new ContourPlacement{XMode=-1,XValue=-paperGap,YMode=0,YValue=.5}
            }).ToList();
        }

        public static List<ViewDimension> HoleDimensions(PartDefinition part,Guid instanceId)
        {
            part.Validate();
            Guard.Require(instanceId!=Guid.Empty,"Не задан экземпляр эскиза.");
            var dimensions=new List<ViewDimension>();
            if(part.Kind!=PartKind.PolygonPlate)return dimensions;
            for(int i=0;i<part.PolygonPlate.RoundHoles.Count;i++)
            {
                var center=new ViewAnchor{Kind=ViewAnchorKind.CurveCenter,InstanceId=instanceId,
                    SourceKey="spatial:PolygonPlate:top:roundhole:"+i};
                for(int axis=0;axis<2;axis++)
                    dimensions.Add(new ViewDimension{
                        Kind=axis==0?ViewDimensionKind.Horizontal:ViewDimensionKind.Vertical,
                        AnchorA=new ViewAnchor{Kind=ViewAnchorKind.PartExtremum,InstanceId=instanceId,Axis=axis,Sign=-1},
                        AnchorB=Json.Copy(center),
                        Layout=axis==0?new ContourPlacement{XMode=0,XValue=.5,YMode=-1,YValue=-16-i*8}:
                            new ContourPlacement{XMode=-1,XValue=-16-i*8,YMode=0,YValue=.5}
                    });
            }
            return dimensions;
        }
        // Coordinates describe view origins; the supplied point is the layout's
        // upper-left corner. Duplicate instances never produce duplicate sketches.
        public static List<PartDetailCell> Build(AssemblyMark mark,double rowWidth,double gap)
        {
            mark.Validate();
            Guard.Require(Guard.Positive(rowWidth)&&Guard.Positive(gap),"Размеры раскладки должны быть положительными.");
            var active=new HashSet<Guid>(mark.Instances.Where(i=>ArrayExclusions.IsActive(mark,i.Id)).Select(i=>i.PartId));
            var result=new List<PartDetailCell>();double x=0,y=0,rowHeight=0;
            foreach(var part in mark.Parts.Where(p=>p.IncludeInSpec&&active.Contains(p.Id)&&IsPlate(p)).OrderBy(p=>p.Position,StringComparer.Ordinal))
            {
                double minX=0,minY=0,maxX,maxY;
                if(part.Kind==PartKind.RectangularPlate){maxX=part.Plate.Length;maxY=part.Plate.Width;}
                else{var c=part.PolygonPlate.StockContour();minX=c.MinX;minY=c.MinY;maxX=c.MaxX;maxY=c.MaxY;}
                double w=maxX-minX+2*gap,h=maxY-minY+3*gap;
                if(x>0&&x+w>rowWidth){x=0;y-=rowHeight;rowHeight=0;}
                result.Add(new PartDetailCell{PartId=part.Id,X=x+gap-minX,Y=y-gap-maxY});
                x+=w;rowHeight=Math.Max(rowHeight,h);
            }
            return result;
        }
    }
}
