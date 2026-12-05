using System;
using System.Linq;

namespace KotNode.Core
{
    // Resolved arc on one side of a four-vertex plate. Storing it on the
    // definition also preserves the geometry after NAPLATEFIT Clear.
    public sealed class PlatePipeEdge
    {
        public int EdgeIndex { get; set; }
        public double Bulge { get; set; }

        internal void Validate(PolygonPlateShape plate)
        {
            Guard.Require(plate.Outer?.Count==4&&(EdgeIndex==1||EdgeIndex==3)&&
                Guard.Finite(Bulge)&&Bulge<0&&Bulge>-1,
                "Некорректная дуговая кромка под трубу.");
            int next=(EdgeIndex+1)%4;
            Guard.Require(!(plate.Corners?.Any(c=>c!=null&&(c.VertexIndex==EdgeIndex||c.VertexIndex==next))??false),
                "Уберите обработку в вершинах дуговой кромки под трубу.");
            Guard.Require(plate.SideBevel==null||plate.SideBevel.ShiftAt(EdgeIndex)==0,
                "Дуговая кромка под трубу должна быть одинаковой с обеих сторон листа.");
        }
    }

    internal sealed class PipeFitSurface
    {
        readonly double centerX,centerY,radius;
        readonly bool left;
        internal PlatePipeEdge Edge { get; }

        internal PipeFitSurface(AssemblyMark mark,PartInstance plate,PartInstance support,
            PartDefinition pipe,bool left,double bottom,double top,double thickness,double gap)
        {
            this.left=left;
            Guard.Require(gap>=0,"Зазор до наружной поверхности трубы не может быть отрицательным.");
            Guard.Require(!MemberEndCuts.HasCuts(pipe)&&!(mark.EndPlaneLinks?.Any(l=>l.MemberInstanceId==support.Id)??false),
                "Подгонка по трубе с подрезанными торцами пока недоступна.");
            var relative=support.Placement.RelativeTo(plate.Placement);
            var axis=relative.AxisX.Cross(relative.AxisY);
            Guard.Require(Math.Abs(axis.X)<1e-8&&Math.Abs(axis.Y)<1e-8,
                "Для дугового выреза ось трубы должна быть перпендикулярна плоскости листа.");
            double z0=relative.Origin.Z;
            double z1=z0+axis.Z*pipe.Pipe.Length;
            Guard.Require(Math.Min(z0,z1)<=PolygonChecks.Eps&&Math.Max(z0,z1)>=thickness-PolygonChecks.Eps,
                "Труба не перекрывает лист по всей толщине.");
            centerX=relative.Origin.X;
            centerY=relative.Origin.Y;
            radius=pipe.Pipe.OuterDiameter/2+gap;
            Guard.Require(Guard.Positive(radius)&&Math.Max(Math.Abs(bottom-centerY),Math.Abs(top-centerY))<radius-1e-6,
                "Обе границы по Y должны проходить внутри диаметра подгонки.");
            double sweep=Math.Asin((top-centerY)/radius)-Math.Asin((bottom-centerY)/radius);
            Edge=new PlatePipeEdge{EdgeIndex=left?3:1,Bulge=-Math.Tan(sweep/4)};
        }

        internal double X(double y)
        {
            double dy=y-centerY;
            double dx=Math.Sqrt((radius-dy)*(radius+dy));
            return centerX+(left?dx:-dx);
        }
    }
}
