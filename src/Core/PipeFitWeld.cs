using System;
using System.Collections.Generic;
using System.Linq;

namespace KotNode.Core
{
    internal static partial class SpatialProjection
    {
        // Use the exact fitted arc. Independent pipe and plate tessellations
        // otherwise create intermittent overlaps around the shared boundary.
        internal static List<ModelWeldSegment> PipeFitContact(PartInstance pipe,PartDefinition pipePart,
            PartInstance plate,PolygonPlateShape shape,bool top,int edgeIndex)
        {
            var result=new List<ModelWeldSegment>();
            if(pipePart.Kind!=PartKind.Pipe||shape?.PipeEdge?.EdgeIndex!=edgeIndex||(shape.PipeEdge.StretchX>1||shape.PipeEdge.Oblique!=null)||
                MemberEndCuts.HasCuts(pipePart))return result;

            var relative=pipe.Placement.RelativeTo(plate.Placement);
            var pipeAxis=relative.AxisX.Cross(relative.AxisY);
            if(Math.Abs(pipeAxis.X)>1e-8||Math.Abs(pipeAxis.Y)>1e-8)return result;
            double z=top?shape.Thickness:0;
            double z0=relative.Origin.Z,z1=z0+pipeAxis.Z*pipePart.Pipe.Length;
            double minZ=Math.Min(z0,z1),maxZ=Math.Max(z0,z1);
            if(minZ>Join||maxZ<shape.Thickness-Join||
                (top?maxZ-z:z-minZ)<=Join)return result;

            var cut=shape.PipeEdge;
            var arc=ContourEdge.Create(shape.Outer[edgeIndex],shape.Outer[(edgeIndex+1)%4],cut.Bulge);
            if(!arc.Arc||Math.Abs(arc.Radius-pipePart.Pipe.OuterDiameter/2)>Join||
                PolygonChecks.Distance(arc.Center,new Point2(relative.Origin.X,relative.Origin.Y))>Join)
                return result;

            int count=Steps(arc.Radius,Math.Abs(arc.Sweep));
            var frame=plate.Placement;
            var normal=Mul(frame.AxisX.Cross(frame.AxisY),top?1:-1);
            Vector3 World(Point2 point)=>frame.ToWorld(new Vector3(point.X,point.Y,z));
            Vector3 Radial(Point2 point)
                =>Add(Mul(frame.AxisX,(point.X-arc.Center.X)/arc.Radius),
                    Mul(frame.AxisY,(point.Y-arc.Center.Y)/arc.Radius));
            for(int i=0;i<count;i++)
            {
                double from=(double)i/count,to=(double)(i+1)/count;
                var a=arc.PointAt(from);
                var b=arc.PointAt(to);
                result.Add(new ModelWeldSegment
                {
                    A=World(a),B=World(b),FaceKey=ModelWelds.PipeFitFaceKey,
                    AlongPlate=Radial(arc.PointAt((from+to)/2)),AlongPlateA=Radial(a),AlongPlateB=Radial(b),
                    AlongPart=normal,PlateNormal=normal,SourceFrom=from,SourceTo=to
                });
            }
            return result;
        }
    }
}
