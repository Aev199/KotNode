using System;
using System.Collections.Generic;
using System.Linq;

namespace KotNode.Core
{
    // Cylinder axis crosses the lower face at (CenterX, CenterY).
    // Slopes are the local X/Y advance per unit of plate thickness.
    public sealed class PlateObliquePipeCut
    {
        public double CenterX { get; set; }
        public double CenterY { get; set; }
        public double SlopeX { get; set; }
        public double SlopeY { get; set; }
        public double Radius { get; set; }

        internal double YScale=>Math.Sqrt(1+SlopeY*SlopeY);
        internal double Shear=>SlopeX*SlopeY/(1+SlopeY*SlopeY);
        internal double XScale=>Math.Sqrt(1+SlopeX*SlopeX/(1+SlopeY*SlopeY));
        internal double MajorRadius=>Radius*Math.Sqrt(1+SlopeX*SlopeX+SlopeY*SlopeY);
        double HalfY=>Radius*YScale;
        internal double Angle(double y,double depth)=>Math.Asin((y-CenterY-SlopeY*depth)/HalfY);

        internal Vector3 Point(double angle,double depth,bool left)
        {
            double dy=HalfY*Math.Sin(angle);
            return new Vector3(CenterX+SlopeX*depth+Shear*dy+(left?1:-1)*XScale*Radius*Math.Cos(angle),
                CenterY+SlopeY*depth+dy,depth);
        }

        internal double X(double y,double depth,bool left)=>Point(Angle(y,depth),depth,left).X;

        internal void ValidateSpan(double bottom,double top,double thickness)
        {
            Guard.Require(Guard.Positive(Radius)&&Guard.Finite(CenterX)&&Guard.Finite(CenterY)&&
                Guard.Finite(SlopeX)&&Guard.Finite(SlopeY)&&Guard.Finite(MajorRadius)&&
                Math.Max(Math.Max(Math.Abs(bottom-CenterY),Math.Abs(top-CenterY)),
                    Math.Max(Math.Abs(bottom-CenterY-SlopeY*thickness),Math.Abs(top-CenterY-SlopeY*thickness)))<HalfY-1e-6,
                "Обе границы по Y должны проходить внутри диаметра подгонки по всей толщине.");
        }

        internal void ValidatePlate(PolygonPlateShape plate)
        {
            var ring=plate.Outer;
            double bottom=ring[0].Y,top=ring[3].Y;
            int edge=plate.PipeEdge.EdgeIndex;
            int next=(edge+1)%4;
            bool left=edge==3;
            double shift=plate.SideBevel?.ShiftAt(left?1:0)??0;
            Guard.Require(SlopeY!=0&&Guard.Positive(plate.Thickness)&&Guard.Finite(shift)&&
                (plate.SideBevel?.ShiftAt(edge)??0)==0&&(plate.Corners?.Count??0)==0&&
                Math.Abs(bottom-ring[1].Y)<PolygonChecks.Eps&&Math.Abs(top-ring[2].Y)<PolygonChecks.Eps&&
                top-bottom>PolygonChecks.Eps,
                "Косая подгонка требует четырёх вершин и листа без обработки углов.");
            ValidateSpan(bottom,top,plate.Thickness);
            Guard.Require(Math.Abs(ring[edge].X-X(ring[edge].Y,0,left))<PolygonChecks.Eps&&
                Math.Abs(ring[next].X-X(ring[next].Y,0,left))<PolygonChecks.Eps,
                "Вершины выреза не лежат на цилиндре подгонки.");
            var low=ring[left?1:0];var high=ring[left?2:3];
            double byY=(high.X-low.X)/(top-bottom),byZ=shift/plate.Thickness;
            double intercept=low.X-byY*bottom;
            var bounds=Range(bottom,top,plate.Thickness,left,new Vector3(1,-byY,-byZ));
            Guard.Require((left?intercept-bounds.Max:bounds.Min-intercept)>PolygonChecks.Eps,
                "Подгонка пересекает противоположную опору в пределах высоты или толщины листа.");
        }

        // A linear functional on the clipped cylinder reduces to a sinusoid
        // on each of the four boundaries. Along a generator it is linear.
        internal (double Min,double Max) Range(double bottom,double top,double thickness,bool left,Vector3 direction)
        {
            double min=double.PositiveInfinity,max=double.NegativeInfinity;
            double sin=(direction.X*Shear+direction.Y)*HalfY;
            double cos=direction.X*(left?1:-1)*XScale*Radius;
            double depthFactor=direction.X*SlopeX+direction.Y*SlopeY+direction.Z;
            void Bound(double a,double b,Func<double,double> depth,double sine,double cosine)
            {
                double lo=Math.Min(a,b),hi=Math.Max(a,b);
                void Include(double angle)
                {
                    double v=Point(angle,depth(angle),left).Dot(direction);
                    min=Math.Min(min,v);max=Math.Max(max,v);
                }
                Include(lo);Include(hi);
                if(cosine!=0)
                {
                    double critical=Math.Atan(sine/cosine);
                    if(critical>lo&&critical<hi)Include(critical);
                }
            }
            Bound(Angle(bottom,0),Angle(top,0),_=>0,sin,cos);
            Bound(Angle(bottom,thickness),Angle(top,thickness),_=>thickness,sin,cos);
            if(SlopeY!=0)
                foreach(double y in new[]{bottom,top})
                    Bound(Angle(y,0),Angle(y,thickness),t=>Math.Max(0,Math.Min(thickness,(y-CenterY-HalfY*Math.Sin(t))/SlopeY)),
                        sin*SlopeY-depthFactor*HalfY,cos*SlopeY);
            return (min,max);
        }

        internal void ValidateHoleClearance(PolygonPlateShape plate)
        {
            if(plate.Holes.Count==0&&plate.RoundHoles.Count==0)return;
            // In these coordinates the sweep of horizontal cylinder sections
            // is a capsule, so test each hole perimeter against its axis segment.
            Point2 Metric(Point2 p)=>new Point2((p.X-CenterX-Shear*(p.Y-CenterY))/XScale,(p.Y-CenterY)/YScale);
            var origin=new Point2(0,0);
            var end=Metric(new Point2(CenterX+SlopeX*plate.Thickness,CenterY+SlopeY*plate.Thickness));
            var axis=ContourEdge.Distance(origin,end)>PolygonChecks.Eps?ContourEdge.Create(origin,end):null;
            double DistanceToAxis(Point2 point)=>axis?.DistanceTo(point)??ContourEdge.Distance(origin,point);
            double Separation(ContourEdge segment)
            {
                if(axis!=null&&ContourEdge.Intersections(axis,segment).Count>0)return 0;
                return Math.Min(Math.Min(DistanceToAxis(segment.A),DistanceToAxis(segment.B)),
                    Math.Min(segment.DistanceTo(origin),segment.DistanceTo(end)));
            }
            void Check(List<Point2> ring)
            {
                var points=ring.Select(Metric).ToList();
                for(int i=0;i<points.Count;i++)
                    Guard.Require(Separation(ContourEdge.Create(points[i],points[(i+1)%points.Count]))>Radius+PolygonChecks.Eps,
                        "Отверстие пересекает цилиндрический вырез по толщине листа.");
            }
            foreach(var hole in plate.Holes)Check(hole);
            foreach(var hole in plate.RoundHoles)
            {
                // The projected radius cannot exceed the original radius.
                if(DistanceToAxis(Metric(hole.Center))>Radius+hole.Radius+PolygonChecks.Eps)continue;
                // Use a circumscribed polygon to avoid accepting a grazing hole.
                const int sides=128;
                double r=hole.Radius/Math.Cos(Math.PI/sides);
                Check(Enumerable.Range(0,sides).Select(i=>new Point2(
                    hole.Center.X+r*Math.Cos(2*Math.PI*i/sides),
                    hole.Center.Y+r*Math.Sin(2*Math.PI*i/sides))).ToList());
            }
        }

        internal List<double> Angles(double bottom,double top,double thickness)
        {
            var corners=new[]{Angle(bottom,0),Angle(top,0),Angle(bottom,thickness),Angle(top,thickness)};
            double start=corners.Min(),end=corners.Max();
            double step=2*Math.Acos(Math.Max(-1,1-PlateContour.SagittaMm/MajorRadius));
            double required=Math.Ceiling((end-start)/Math.Min(Math.PI/12,Math.Max(step,1e-12)));
            Guard.Require(required<=2048,"Наклон трубы слишком велик для точности контура.");
            int n=Math.Max(2,(int)required);
            var angles=new List<double>();
            foreach(double t in corners.Concat(Enumerable.Range(1,n-1).Select(i=>start+(end-start)*i/n)).OrderBy(t=>t))
                if(angles.Count==0||t-angles[angles.Count-1]>1e-10)angles.Add(t);
            return angles;
        }

        internal (Vector3 Start,Vector3 End) Generator(double angle,double bottom,double top,double thickness,bool left)
        {
            double y=Point(angle,0,left).Y;
            double a=(bottom-y)/SlopeY,b=(top-y)/SlopeY;
            double lo=Math.Max(0,Math.Min(thickness,Math.Min(a,b)));
            double hi=Math.Max(0,Math.Min(thickness,Math.Max(a,b)));
            return (Point(angle,lo,left),Point(angle,hi,left));
        }

        internal List<Point2> RimVertices(PolygonPlateShape plate,double depth)
        {
            int edge=plate.PipeEdge.EdgeIndex,next=(edge+1)%4;
            bool left=edge==3;
            var ring=plate.Outer.Select((p,i)=>i==edge||i==next
                ?new Point2(X(p.Y,depth,left),p.Y)
                :new Point2(p.X+(plate.SideBevel?.ShiftAt(i)??0)*depth/plate.Thickness,p.Y)).ToList();
            return ring;
        }

        public PolygonPlateShape ChordBlank(PolygonPlateShape plate)
        {
            bool left=plate.PipeEdge.EdgeIndex==3;
            double y0=plate.Outer[0].Y,y1=plate.Outer[3].Y,t=plate.Thickness;
            // This chord spans the full range of cylinder generators across
            // both faces. Its plane stays inside the cylinder at every Y/Z.
            var low=Point(Math.Min(Angle(y0,0),Angle(y0,t)),0,left);
            var high=Point(Math.Max(Angle(y1,0),Angle(y1,t)),0,left);
            double byY=(high.X-low.X)/(high.Y-low.Y);
            double shift=(SlopeX-byY*SlopeY)*t;
            var blank=new PolygonPlateShape{Thickness=t,Outer=RimVertices(plate,0)};
            foreach(int i in left?new[]{0,3}:new[]{1,2})
                blank.Outer[i].X=low.X+byY*(blank.Outer[i].Y-low.Y);
            double leftShift=left?shift:plate.SideBevel?.LeftShift??0;
            double rightShift=left?plate.SideBevel?.RightShift??0:shift;
            if(leftShift!=0||rightShift!=0)
                blank.SideBevel=new PlateSideBevel{LeftShift=leftShift,RightShift=rightShift};
            return blank;
        }

        internal PlateContour Contour(PolygonPlateShape plate,double depth)
        {
            var ring=RimVertices(plate,depth);
            int edge=plate.PipeEdge.EdgeIndex;
            bool left=edge==3;
            double start=Angle(ring[edge].Y,depth),end=Angle(ring[(edge+1)%4].Y,depth);
            var angles=Angles(ring[0].Y,ring[3].Y,plate.Thickness)
                .Where(t=>t>Math.Min(start,end)+1e-10&&t<Math.Max(start,end)-1e-10);
            if(left)angles=angles.Reverse();
            var contour=new PlateContour();
            for(int i=0;i<4;i++)
            {
                contour.Add(ring[i],"outer:"+i,"outer-v:"+i);
                if(i!=edge)continue;
                foreach(double t in angles)
                {
                    var p=Point(t,depth,left);
                    contour.Add(new Point2(p.X,p.Y),"outer:"+edge,"outer-v:"+edge,crease:false);
                }
            }
            contour.Finish(false);
            double Parameter(Point2 p)=>(Angle(p.Y,depth)-start)/(end-start);
            for(int i=0;i<contour.Points.Count;i++)
                if(contour.EdgeKeys[i]=="outer:"+edge)
                {
                    contour.EdgeFrom[i]=Parameter(contour.Points[i]);
                    contour.EdgeTo[i]=Parameter(contour.Points[(i+1)%contour.Points.Count]);
                }
            contour.AreaMm2=Area(plate,depth);
            return contour;
        }

        internal PlateContour Stock(PolygonPlateShape plate)
        {
            bool left=plate.PipeEdge.EdgeIndex==3;
            var lower=RimVertices(plate,0);var upper=RimVertices(plate,plate.Thickness);
            double extreme=left?new[]{lower[0].X,lower[3].X,upper[0].X,upper[3].X}.Min():
                new[]{lower[1].X,lower[2].X,upper[1].X,upper[2].X}.Max();
            for(int i=0;i<4;i++)
            {
                bool leftVertex=i==0||i==3;
                lower[i].X=leftVertex==left?extreme:
                    leftVertex?Math.Min(lower[i].X,upper[i].X):Math.Max(lower[i].X,upper[i].X);
            }
            return PlateCorners.Build(new PolygonPlateShape{Outer=lower});
        }

        internal double Area(PolygonPlateShape plate,double depth)
        {
            var ring=RimVertices(plate,depth);
            bool left=plate.PipeEdge.EdgeIndex==3;
            double y0=ring[0].Y,y1=ring[3].Y;
            double a=Angle(y0,depth),b=Angle(y1,depth);
            double flat=(ring[left?1:0].X+ring[left?2:3].X)/2;
            double axisX=CenterX+SlopeX*depth+Shear*((y0+y1)/2-CenterY-SlopeY*depth);
            double curved=HalfY*Radius*XScale*((b-a)/2+(Math.Sin(2*b)-Math.Sin(2*a))/4);
            return (left?flat-axisX:axisX-flat)*(y1-y0)-curved;
        }

        internal double MeanArea(PolygonPlateShape plate)
        {
            // Integrate the analytic face area through thickness with adaptive Simpson.
            double AreaAt(double t)=>Area(plate,plate.Thickness*t);
            double Integrate(double a,double b,double fa,double fm,double fb,double whole,double tolerance,int level)
            {
                double m=(a+b)/2,l=AreaAt((a+m)/2),r=AreaAt((m+b)/2);
                double s1=(m-a)*(fa+4*l+fm)/6,s2=(b-m)*(fm+4*r+fb)/6;
                double error=s1+s2-whole;
                if(level==0||Math.Abs(error)<=15*tolerance)return s1+s2+error/15;
                return Integrate(a,m,fa,l,fm,s1,tolerance/2,level-1)+Integrate(m,b,fm,r,fb,s2,tolerance/2,level-1);
            }
            double first=AreaAt(0),mid=AreaAt(.5),last=AreaAt(1),estimate=(first+4*mid+last)/6;
            return Integrate(0,1,first,mid,last,estimate,Math.Max(1e-6,estimate*1e-9),14);
        }
    }
}
