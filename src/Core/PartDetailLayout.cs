using System;
using System.Collections.Generic;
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
        // Coordinates describe view origins; the supplied point is the layout's
        // upper-left corner. Duplicate instances never produce duplicate sketches.
        public static List<PartDetailCell> Build(AssemblyMark mark,double rowWidth,double gap)
        {
            mark.Validate();
            Guard.Require(Guard.Positive(rowWidth)&&Guard.Positive(gap),"Размеры раскладки должны быть положительными.");
            var active=new HashSet<Guid>(mark.Instances.Where(i=>ArrayExclusions.IsActive(mark,i.Id)).Select(i=>i.PartId));
            var result=new List<PartDetailCell>();double x=0,y=0,rowHeight=0;
            foreach(var part in mark.Parts.Where(p=>p.IncludeInSpec&&active.Contains(p.Id)&&(p.Kind==PartKind.RectangularPlate||p.Kind==PartKind.PolygonPlate)).OrderBy(p=>p.Position,StringComparer.Ordinal))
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
