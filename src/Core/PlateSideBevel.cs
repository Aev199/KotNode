using System;
using System.Collections.Generic;
using System.Linq;

namespace KotNode.Core
{
    // Local X displacement from the lower face to the upper face of each side.
    // The two connecting faces stay planar because both endpoints move together.
    public sealed class PlateSideBevel
    {
        public double LeftShift { get; set; }
        public double RightShift { get; set; }

        internal void Validate(PolygonPlateShape plate)
        {
            Guard.Require(Guard.Finite(LeftShift)&&Guard.Finite(RightShift)&&(LeftShift!=0||RightShift!=0),
                "Неверные смещения скоса ребра.");
            var ring=plate.Outer;
            Guard.Require(ring!=null&&ring.Count==4&&ring.All(PolygonChecks.ValidPoint),
                "Скос между опорами требует четырёх вершин ребра.");
            Guard.Require(Math.Abs(ring[0].Y-ring[1].Y)<PolygonChecks.Eps&&
                Math.Abs(ring[2].Y-ring[3].Y)<PolygonChecks.Eps&&ring[3].Y-ring[0].Y>PolygonChecks.Eps&&
                ring[1].X-ring[0].X>PolygonChecks.Eps&&ring[2].X-ring[3].X>PolygonChecks.Eps&&
                ring[1].X-ring[0].X+RightShift-LeftShift>PolygonChecks.Eps&&
                ring[2].X-ring[3].X+RightShift-LeftShift>PolygonChecks.Eps,
                "Опоры пересекаются в пределах толщины или высоты ребра.");
            Guard.Require(!(plate.Corners??new List<PlateCorner>()).Any(c=>c!=null&&
                ((c.VertexIndex==0||c.VertexIndex==3)?LeftShift!=0:RightShift!=0)),
                "Обработка угла на скошенной стороне пока недоступна. Снимите её или перенесите на прямую сторону.");
        }

        internal List<Point2> ShiftedRing(PolygonPlateShape plate,double left,double right)
            =>plate.Outer.Select((p,i)=>new Point2(p.X+(i==0||i==3?left:right),p.Y)).ToList();

        public PolygonPlateShape Stock(PolygonPlateShape plate)
            =>At(plate,Math.Min(0,LeftShift),Math.Max(0,RightShift));

        internal PolygonPlateShape Upper(PolygonPlateShape plate)
            =>At(plate,LeftShift,RightShift);

        PolygonPlateShape At(PolygonPlateShape plate,double left,double right)
            =>new PolygonPlateShape
            {
                Thickness=plate.Thickness,Outer=ShiftedRing(plate,left,right),Corners=plate.Corners,
                Holes=plate.Holes,RoundHoles=plate.RoundHoles
            };
    }
}
