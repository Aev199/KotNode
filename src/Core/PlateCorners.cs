using System;
using System.Collections.Generic;
using System.Linq;

namespace KotNode.Core
{
    public enum PlateCornerKind { Chamfer=0, RectangularRelief=1, Fillet=2 }
    public sealed class PlateCorner
    {
        public int VertexIndex { get; set; }
        public PlateCornerKind Kind { get; set; }
        // Chamfer/relief: equal edge setbacks; fillet: radius, mm.
        public double Size { get; set; }
    }
    public sealed class PlateContour
    {
        public const double SagittaMm=0.05;
        public bool HasArcs { get; private set; }
        public double AreaMm2 { get; internal set; }
        public double SignedAreaMm2 { get; private set; }
        public double MinX { get; private set; }
        public double MaxX { get; private set; }
        public double MinY { get; private set; }
        public double MaxY { get; private set; }
        public List<Point2> Points { get; }=new List<Point2>();
        public List<Point2> ControlPoints { get; }=new List<Point2>();
        public List<double> Bulges { get; }=new List<double>();
        public List<string> EdgeKeys { get; }=new List<string>();
        public List<string> VertexKeys { get; }=new List<string>();
        public List<double> EdgeFrom { get; }=new List<double>();
        public List<double> EdgeTo { get; }=new List<double>();
        public List<int> SharpVertices { get; }=new List<int>();
        readonly List<string> roles=new List<string>(),vertexRoles=new List<string>();
        readonly List<bool> sharp=new List<bool>();
        readonly List<ContourEdge> edges=new List<ContourEdge>();
        internal void Add(Point2 point,string role,string vertex,double bulge=0,bool crease=true)
        {ControlPoints.Add(point);Bulges.Add(bulge);roles.Add(role);vertexRoles.Add(vertex);sharp.Add(crease);}
        internal void Finish(bool validateSamples=true)
        {
            bool curved=Bulges.Any(b=>b!=0);HasArcs=curved;double area=0;
            var origin=ControlPoints[0];
            for(int i=0;i<ControlPoints.Count;i++)
            {
                var edge=ContourEdge.Create(ControlPoints[i],ControlPoints[(i+1)%ControlPoints.Count],Bulges[i]);edges.Add(edge);
                var a=new Point2(edge.A.X-origin.X,edge.A.Y-origin.Y);var b=new Point2(edge.B.X-origin.X,edge.B.Y-origin.Y);
                area+=ContourEdge.Cross(a,b)/2;
                if(edge.Arc)area+=edge.Radius*edge.Radius*(edge.Sweep-Math.Sin(edge.Sweep))/2;
            }
            Guard.Require(Guard.Finite(area)&&Math.Abs(area)>PolygonChecks.Eps*PolygonChecks.Eps,"Нулевая площадь обработанного контура.");
            SignedAreaMm2=area;AreaMm2=Math.Abs(area);
            if(curved)
                for(int i=0;i<edges.Count;i++)for(int j=i+1;j<edges.Count;j++)
                {
                    bool adjacent=j==i+1||(i==0&&j==edges.Count-1);
                    var common=j==i+1?edges[i].B:edges[i].A;
                    Guard.Require(!ContourEdge.Intersections(edges[i],edges[j]).Any(p=>!adjacent||ContourEdge.Distance(p,common)>PolygonChecks.Eps),"Самопересечение дугового контура.");
                }
            var bounds=edges.SelectMany(e=>e.Extrema()).ToList();
            MinX=bounds.Min(p=>p.X);MaxX=bounds.Max(p=>p.X);MinY=bounds.Min(p=>p.Y);MaxY=bounds.Max(p=>p.Y);
            for(int i=0;i<edges.Count;i++)
            {
                var edge=edges[i];int count=1;
                if(edge.Arc)
                {
                    double step=2*Math.Acos(Math.Max(-1,1-SagittaMm/edge.Radius));
                    double required=Math.Max(Math.Ceiling(Math.Abs(edge.Sweep)/Math.Max(step,1e-12)),Math.Ceiling(Math.Abs(edge.Sweep)/(Math.PI/12)));
                    Guard.Require(required<=2048,"Радиус слишком велик для точности проекции скругления.");count=Math.Max(1,(int)required);
                }
                for(int k=0;k<count;k++)
                {
                    if(k==0&&sharp[i])SharpVertices.Add(Points.Count);
                    Points.Add(k==0?edge.A:edge.PointAt((double)k/count));
                    EdgeKeys.Add(roles[i]);VertexKeys.Add(vertexRoles[i]);
                    EdgeFrom.Add((double)k/count);EdgeTo.Add((double)(k+1)/count);
                }
            }
            // Reject contours which cannot also be represented safely at projection tolerance.
            if(validateSamples)PolygonChecks.ValidateRing(Points);
        }
        internal bool Contains(Point2 p)=>edges.Count(e=>e.CrossesRay(p))%2==1;
        internal double DistanceToBoundary(Point2 p)=>edges.Min(e=>e.DistanceTo(p));
        internal bool Touches(List<Point2> ring)
        {
            for(int i=0;i<ring.Count;i++)
            {
                var segment=ContourEdge.Create(ring[i],ring[(i+1)%ring.Count]);
                if(edges.Any(e=>ContourEdge.Intersections(e,segment).Count>0))return true;
            }
            return false;
        }
    }
    public static class PlateCorners
    {
        public static bool HasCuts(PartDefinition part)=>part.Kind==PartKind.PolygonPlate&&part.PolygonPlate?.Corners!=null&&part.PolygonPlate.Corners.Count>0;
        public static bool HasFillets(PartDefinition part)=>HasCuts(part)&&part.PolygonPlate.Corners.Any(c=>c!=null&&c.Kind==PlateCornerKind.Fillet);
        public static string BindingProperty(int vertex)=>"PolygonPlate.CornerSize."+vertex.ToString(System.Globalization.CultureInfo.InvariantCulture);
        // Positive volume cutter at a convex corner. Its machined edge is
        // shared with the production contour, including the exact arc bulge.
        internal static PlateContour RemovedCorner(PolygonPlateShape shape,PlateCorner corner)
        {
            int vertex=corner.VertexIndex;
            var profile=Build(new PolygonPlateShape
            {
                Outer=shape.Outer,Corners=new List<PlateCorner>{corner}
            });
            int edgeCount=corner.Kind==PlateCornerKind.RectangularRelief?3:2;
            var cutter=new PlateContour();
            cutter.Add(shape.Outer[vertex],"","");
            for(int j=0;j<edgeCount;j++)
            {
                int index=vertex+j;
                cutter.Add(profile.ControlPoints[index],"","",j==edgeCount-1?0:profile.Bulges[index]);
            }
            cutter.Finish();
            return cutter;
        }

        public static PlateContour Build(PolygonPlateShape shape)
        {
            var ring=shape.Outer;PolygonChecks.ValidateRing(ring);
            if(shape.PipeEdge?.Oblique!=null)
            {
                shape.PipeEdge.Validate(shape);
                return shape.PipeEdge.Oblique.Contour(shape,0);
            }
            shape.PipeEdge?.Validate(shape);
            var corners=new Dictionary<int,PlateCorner>();
            double signed=0;for(int i=0;i<ring.Count;i++)signed+=(ring[i].X-ring[0].X)*(ring[(i+1)%ring.Count].Y-ring[0].Y)-(ring[(i+1)%ring.Count].X-ring[0].X)*(ring[i].Y-ring[0].Y);
            foreach(var corner in shape.Corners??new List<PlateCorner>())
            {
                Guard.Require(corner!=null&&corner.VertexIndex>=0&&corner.VertexIndex<ring.Count&&!corners.ContainsKey(corner.VertexIndex),"Неверная или повторная вершина обработки листа.");
                Guard.Require(Enum.IsDefined(typeof(PlateCornerKind),corner.Kind)&&Guard.Positive(corner.Size),"Неверный вид или размер обработки угла.");
                corners.Add(corner.VertexIndex,corner);
            }
            var trims=new Dictionary<int,double>();var turns=new Dictionary<int,double>();
            foreach(var pair in corners)
            {
                int i=pair.Key;var a=ring[(i+ring.Count-1)%ring.Count];var b=ring[i];var c=ring[(i+1)%ring.Count];
                double prev=PolygonChecks.Distance(a,b),next=PolygonChecks.Distance(b,c);
                double ix=(b.X-a.X)/prev,iy=(b.Y-a.Y)/prev,ox=(c.X-b.X)/next,oy=(c.Y-b.Y)/next;
                double turn=Math.Atan2(ix*oy-iy*ox,ix*ox+iy*oy);var corner=pair.Value;
                Guard.Require(Math.Abs(turn)>1e-9&&Math.Abs(turn)<Math.PI-1e-9,"Вырожденный угол обработки.");
                if(corner.Kind!=PlateCornerKind.Fillet)Guard.Require(turn*Math.Sign(signed)>0,"Фаска и прямоугольный вырез поддерживают только выпуклые углы.");
                double trim=corner.Kind==PlateCornerKind.Fillet?corner.Size*Math.Tan(Math.Abs(turn)/2):corner.Size;
                Guard.Require(Guard.Finite(trim)&&trim>PolygonChecks.Eps,"Недопустимый отступ скругления.");
                trims[i]=trim;turns[i]=turn;
            }
            var result=new PlateContour();
            Action<Point2,string,string> push=(p,edge,vertex)=>result.Add(p,edge,vertex);
            void OuterVertex(int i)
            {
                double bulge=shape.PipeEdge?.EdgeIndex==i?shape.PipeEdge.Bulge:0;
                if(bulge!=0&&shape.PipeEdge.StretchX>1)
                {
                    double stretch=shape.PipeEdge.StretchX;
                    var a=new Point2(ring[i].X/stretch,ring[i].Y);
                    var b=new Point2(ring[(i+1)%ring.Count].X/stretch,ring[(i+1)%ring.Count].Y);
                    var arc=ContourEdge.Create(a,b,bulge);
                    double step=2*Math.Acos(Math.Max(-1,1-PlateContour.SagittaMm/(arc.Radius*stretch)));
                    double required=Math.Ceiling(Math.Abs(arc.Sweep)/Math.Max(step,1e-12));
                    Guard.Require(required<=2048,"Наклон трубы слишком велик для точности контура.");
                    int count=Math.Max(2,(int)required);
                    for(int j=0;j<count;j++)
                    {
                        var p=arc.PointAt((double)j/count);
                        result.Add(new Point2(p.X*stretch,p.Y),"outer:"+i,"outer-v:"+i);
                    }
                    return;
                }
                result.Add(new Point2(ring[i].X,ring[i].Y),"outer:"+i,"outer-v:"+i,bulge);
            }
            if(corners.Count==0)
            {
                for(int i=0;i<ring.Count;i++)OuterVertex(i);
                result.Finish(shape.PipeEdge!=null);return result;
            }
            for(int i=0;i<ring.Count;i++)
            {
                var a=ring[(i+ring.Count-1)%ring.Count];var b=ring[i];var c=ring[(i+1)%ring.Count];
                double length=PolygonChecks.Distance(b,c);
                double used=(trims.TryGetValue(i,out var before)?before:0)+(trims.TryGetValue((i+1)%ring.Count,out var after)?after:0);
                Guard.Require(used<length-PolygonChecks.Eps,"Обработки соседних углов перекрываются или удаляют ребро целиком.");
                corners.TryGetValue(i,out var here);
                if(here==null){OuterVertex(i);continue;}
                double prev=PolygonChecks.Distance(a,b);
                double ux=(a.X-b.X)/prev,uy=(a.Y-b.Y)/prev,vx=(c.X-b.X)/length,vy=(c.Y-b.Y)/length;
                if(here.Kind==PlateCornerKind.RectangularRelief)
                    Guard.Require(Math.Abs(ux*vx+uy*vy)<1e-8,"Прямоугольный вырез требует прямого исходного угла.");
                double size=trims[i];var incoming=new Point2(b.X+size*ux,b.Y+size*uy);var outgoing=new Point2(b.X+size*vx,b.Y+size*vy);
                string role="corner:"+i;
                if(here.Kind==PlateCornerKind.Fillet)
                {
                    result.Add(incoming,role+":fillet",role+":fillet-v",Math.Tan(turns[i]/4),false);
                    result.Add(outgoing,"outer:"+i,role+":fillet-v",0,false);continue;
                }
                push(incoming,here.Kind==PlateCornerKind.Chamfer?role+":chamfer":role+":relief:0",role+":in");
                if(here.Kind==PlateCornerKind.RectangularRelief)
                    push(new Point2(b.X+size*(ux+vx),b.Y+size*(uy+vy)),role+":relief:1",role+":relief-v");
                push(outgoing,"outer:"+i,role+":out");
            }
            result.Finish();
            return result;
        }
    }
}
