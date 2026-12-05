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
        public double StretchX { get; set; }
        public PlateObliquePipeCut Oblique { get; set; }
        internal int MinimumSchema=>Oblique!=null?48:StretchX>1?47:39;

        internal void Validate(PolygonPlateShape plate)
        {
            Guard.Require(plate.Outer?.Count==4&&(EdgeIndex==1||EdgeIndex==3)&&
                (Oblique!=null||Guard.Finite(Bulge)&&Bulge<0&&Bulge>-1),
                "Некорректная дуговая кромка под трубу.");
            if(Oblique!=null)
            {
                Oblique.ValidatePlate(plate);return;
            }
            int next=(EdgeIndex+1)%4;
            Guard.Require(!(plate.Corners?.Any(c=>c!=null&&(c.VertexIndex==EdgeIndex||c.VertexIndex==next))??false),
                "Уберите обработку в вершинах дуговой кромки под трубу.");
            Guard.Require(StretchX==0||Guard.Finite(StretchX)&&StretchX>=1,"Неверное растяжение эллиптической кромки.");
            Guard.Require(StretchX>1||plate.SideBevel==null||plate.SideBevel.ShiftAt(EdgeIndex)==0,
                "Дуговая кромка под трубу должна быть одинаковой с обеих сторон листа.");
            Guard.Require(StretchX<=1||(plate.Corners?.Count??0)==0,"Для косой трубы уберите обработки углов листа.");
        }
    }

    internal sealed class PipeFitSurface
    {
        readonly PlateObliquePipeCut cylinder;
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
            Guard.Require(Math.Abs(axis.Z)>1e-6,"Ось трубы почти параллельна грани листа.");
            double z0=relative.Origin.Z;
            double z1=z0+axis.Z*pipe.Pipe.Length;
            Guard.Require(Math.Min(z0,z1)<=PolygonChecks.Eps&&Math.Max(z0,z1)>=thickness-PolygonChecks.Eps,
                "Труба не перекрывает лист по всей толщине.");
            double slopeX=axis.X/axis.Z,slopeY=Math.Abs(axis.Y)<1e-8?0:axis.Y/axis.Z;
            cylinder=new PlateObliquePipeCut
            {
                CenterX=relative.Origin.X-slopeX*z0,CenterY=relative.Origin.Y-slopeY*z0,
                SlopeX=slopeX,SlopeY=slopeY,Radius=pipe.Pipe.OuterDiameter/2+gap
            };
            cylinder.ValidateSpan(bottom,top,thickness);
            var station=cylinder.Range(bottom,top,thickness,left,axis);
            double origin=relative.Origin.Dot(axis);
            Guard.Require(station.Min-origin>=-PolygonChecks.Eps&&station.Max-origin<=pipe.Pipe.Length+PolygonChecks.Eps,
                "Торец косой трубы попадает в зону подгонки листа.");
            double sweep=cylinder.Angle(top,0)-cylinder.Angle(bottom,0);
            Edge=new PlatePipeEdge{EdgeIndex=left?3:1};
            if(slopeY!=0)Edge.Oblique=cylinder;
            else
            {
                Edge.Bulge=-Math.Tan(sweep/4);
                Edge.StretchX=cylinder.XScale>1+1e-10?cylinder.XScale:0;
            }
        }

        internal double X(double y,double depth)=>cylinder.X(y,depth,left);
    }
}
