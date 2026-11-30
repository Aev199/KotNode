using System;
using System.Collections.Generic;
using System.Linq;

namespace KotNode.Core
{
    public enum PlateCornerKind { Chamfer=0, RectangularRelief=1 }
    public sealed class PlateCorner
    {
        public int VertexIndex { get; set; }
        public PlateCornerKind Kind { get; set; }
        // Equal setbacks along the two original incident edges, mm.
        public double Size { get; set; }
    }
    public sealed class PlateContour
    {
        public double AreaMm2 { get; internal set; }
        public List<Point2> Points { get; }=new List<Point2>();
        public List<string> EdgeKeys { get; }=new List<string>();
        public List<string> VertexKeys { get; }=new List<string>();
    }
    public static class PlateCorners
    {
        public static bool HasCuts(PartDefinition part)=>part.Kind==PartKind.PolygonPlate&&part.PolygonPlate?.Corners!=null&&part.PolygonPlate.Corners.Count>0;
        public static string BindingProperty(int vertex)=>"PolygonPlate.CornerSize."+vertex.ToString(System.Globalization.CultureInfo.InvariantCulture);
        public static PlateContour Build(PolygonPlateShape shape)
        {
            var ring=shape.Outer;double baseArea=PolygonChecks.ValidateRing(ring);
            var corners=new Dictionary<int,PlateCorner>();
            double signed=0;for(int i=0;i<ring.Count;i++)signed+=ring[i].X*ring[(i+1)%ring.Count].Y-ring[(i+1)%ring.Count].X*ring[i].Y;
            foreach(var corner in shape.Corners??new List<PlateCorner>())
            {
                Guard.Require(corner!=null&&corner.VertexIndex>=0&&corner.VertexIndex<ring.Count&&!corners.ContainsKey(corner.VertexIndex),"Неверная или повторная вершина обработки листа.");
                Guard.Require(Enum.IsDefined(typeof(PlateCornerKind),corner.Kind)&&Guard.Positive(corner.Size),"Неверный вид или размер обработки угла.");
                corners.Add(corner.VertexIndex,corner);
            }
            var result=new PlateContour();
            Action<Point2,string,string> push=(p,edge,vertex)=>{result.Points.Add(p);result.EdgeKeys.Add(edge);result.VertexKeys.Add(vertex);};
            if(corners.Count==0)
            {
                for(int i=0;i<ring.Count;i++)push(new Point2(ring[i].X,ring[i].Y),"outer:"+i,"outer-v:"+i);
                result.AreaMm2=baseArea;return result;
            }
            for(int i=0;i<ring.Count;i++)
            {
                var a=ring[(i+ring.Count-1)%ring.Count];var b=ring[i];var c=ring[(i+1)%ring.Count];
                double length=PolygonChecks.Distance(b,c);
                double used=(corners.TryGetValue(i,out var here)?here.Size:0)+(corners.TryGetValue((i+1)%ring.Count,out var next)?next.Size:0);
                Guard.Require(used<length-PolygonChecks.Eps,"Обработки соседних углов перекрываются или удаляют ребро целиком.");
                if(here==null){push(new Point2(b.X,b.Y),"outer:"+i,"outer-v:"+i);continue;}
                double prev=PolygonChecks.Distance(a,b);
                double ux=(a.X-b.X)/prev,uy=(a.Y-b.Y)/prev,vx=(c.X-b.X)/length,vy=(c.Y-b.Y)/length;
                double turn=(-ux*vy+uy*vx)*Math.Sign(signed);
                Guard.Require(turn>1e-9,"Обработка поддерживает только выпуклые, не вырожденные углы исходного контура.");
                if(here.Kind==PlateCornerKind.RectangularRelief)
                    Guard.Require(Math.Abs(ux*vx+uy*vy)<1e-8,"Прямоугольный вырез требует прямого исходного угла.");
                double size=here.Size;var incoming=new Point2(b.X+size*ux,b.Y+size*uy);var outgoing=new Point2(b.X+size*vx,b.Y+size*vy);
                string role="corner:"+i;
                push(incoming,here.Kind==PlateCornerKind.Chamfer?role+":chamfer":role+":relief:0",role+":in");
                if(here.Kind==PlateCornerKind.RectangularRelief)
                    push(new Point2(b.X+size*(ux+vx),b.Y+size*(uy+vy)),role+":relief:1",role+":relief-v");
                push(outgoing,"outer:"+i,role+":out");
            }
            result.AreaMm2=PolygonChecks.ValidateRing(result.Points);
            return result;
        }
    }
}
