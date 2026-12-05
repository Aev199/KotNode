using System;
using System.Collections.Generic;

namespace KotNode.Core
{
    internal static partial class SpatialProjection
    {
        // Use the fitted cylinder directly. Independent pipe and plate
        // tessellations otherwise interrupt the shared weld path.
        internal static List<ModelWeldSegment> PipeFitContact(PartInstance pipe,PartDefinition pipePart,
            PartInstance plate,PolygonPlateShape shape,bool top,int edgeIndex)
        {
            var result=new List<ModelWeldSegment>();
            if(pipePart.Kind!=PartKind.Pipe||shape?.PipeEdge?.EdgeIndex!=edgeIndex||
                MemberEndCuts.HasCuts(pipePart))return result;

            var relative=pipe.Placement.RelativeTo(plate.Placement);
            var axis=relative.AxisX.Cross(relative.AxisY);
            if(Math.Abs(axis.Z)<=1e-6)return result;
            double z=top?shape.Thickness:0;
            double z0=relative.Origin.Z,z1=z0+axis.Z*pipePart.Pipe.Length;
            double minZ=Math.Min(z0,z1),maxZ=Math.Max(z0,z1);
            if(minZ>Join||maxZ<shape.Thickness-Join)return result;

            var edge=shape.PipeEdge;
            var start=shape.Outer[edgeIndex];
            var end=shape.Outer[(edgeIndex+1)%4];
            var cut=edge.Oblique;
            bool inclined=cut!=null||edge.StretchX>1;
            if(!inclined&&(top?maxZ-z:z-minZ)<=Join)return result;
            if(cut==null)
            {
                double stretch=edge.StretchX>1?edge.StretchX:1;
                var arc=ContourEdge.Create(new Point2(start.X/stretch,start.Y),new Point2(end.X/stretch,end.Y),edge.Bulge);
                if(!arc.Arc)return result;
                cut=new PlateObliquePipeCut
                {
                    CenterX=arc.Center.X*stretch,CenterY=arc.Center.Y,Radius=arc.Radius,
                    SlopeX=(shape.SideBevel?.ShiftAt(edgeIndex)??0)/shape.Thickness
                };
            }

            // The displayed cut may have a deliberate radial gap. Check the
            // resolved surface against the actual pipe before returning a path.
            var fittedAxis=Norm(new Vector3(cut.SlopeX,cut.SlopeY,1));
            var actualAxis=Mul(axis,Math.Sign(axis.Z));
            var axisCenter=new Vector3(cut.CenterX,cut.CenterY,0);
            var originOnAxis=Add(relative.Origin,Mul(axis,-z0/axis.Z));
            if(Math.Abs(cut.Radius-pipePart.Pipe.OuterDiameter/2)>Join||
                Dist2(fittedAxis,actualAxis)*cut.Radius*cut.Radius>Join*Join||
                Dist2(axisCenter,originOnAxis)>Join*Join)return result;

            bool left=edgeIndex==3;
            var stations=cut.Range(Math.Min(start.Y,end.Y),Math.Max(start.Y,end.Y),shape.Thickness,left,axis);
            double stationAtOrigin=relative.Origin.Dot(axis);
            if(stations.Min<stationAtOrigin-Join||stations.Max>stationAtOrigin+pipePart.Pipe.Length+Join)return result;

            double first=cut.Angle(start.Y,z),last=cut.Angle(end.Y,z);
            // A fine chord keeps the visibility probe outside the cylinder.
            int count=Steps(cut.MajorRadius,Math.Abs(last-first),inclined?.01:Sagitta);
            var frame=plate.Placement;
            var up=Mul(new Vector3(0,0,1),top?1:-1);
            Vector3 Direction(Vector3 local)=>Add(Add(Mul(frame.AxisX,local.X),Mul(frame.AxisY,local.Y)),
                Mul(frame.AxisX.Cross(frame.AxisY),local.Z));
            var normal=Direction(up);
            (Vector3 Root,Vector3 Across,Vector3 Along) At(double t)
            {
                var p=cut.Point(first+(last-first)*t,z,left);
                var v=Sub(p,axisCenter);
                var radial=Norm(Sub(v,Mul(fittedAxis,v.Dot(fittedAxis))));
                var across=Direction(Norm(P(radial.X,radial.Y)));
                var along=inclined?Direction(Norm(Sub(up,Mul(radial,up.Dot(radial))))):normal;
                return (frame.ToWorld(p),across,along);
            }
            var a=At(0);
            for(int i=0;i<count;i++)
            {
                double from=(double)i/count,to=(double)(i+1)/count;
                var b=At(to);var mid=At((from+to)/2);
                result.Add(new ModelWeldSegment
                {
                    A=a.Root,B=b.Root,FaceKey=ModelWelds.PipeFitFaceKey,
                    AlongPlate=mid.Across,AlongPlateA=a.Across,AlongPlateB=b.Across,
                    AlongPart=mid.Along,AlongPartA=inclined?a.Along:null,AlongPartB=inclined?b.Along:null,
                    PlateNormal=normal,SourceFrom=from,SourceTo=to
                });
                a=b;
            }
            return result;
        }
    }
}
