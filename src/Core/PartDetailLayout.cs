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
