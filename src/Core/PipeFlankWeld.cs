using System;
using System.Collections.Generic;
using System.Linq;

namespace KotNode.Core
{
    internal static partial class SpatialProjection
    {
        internal static List<ModelWeldSegment> PipeFlankContact(PartInstance pipe,PartDefinition part,
            PartInstance gusset,PartDefinition plate,bool positive)
        {
            var result=new List<ModelWeldSegment>();
            if(part.Kind!=PartKind.Pipe||(plate.Kind!=PartKind.RectangularPlate&&plate.Kind!=PartKind.PolygonPlate))
                return result;

            var frame=gusset.Placement;
            var relative=pipe.Placement.RelativeTo(frame);
            var axis=relative.AxisX.Cross(relative.AxisY);
            double length=part.Pipe.Length,radius=part.Pipe.OuterDiameter/2;
            if(Math.Abs(axis.Z)*length>Join)return result;
            var cross=Norm(P(-axis.Y,axis.X));
            string key=positive?ModelWelds.PositivePipeFlank:ModelWelds.NegativePipeFlank;
            Vector3 Direction(Vector3 local)=>Sub(frame.ToWorld(local),frame.Origin);

            foreach(bool top in new[]{false,true})
            {
                var profile=WeldSupportProfile(plate,top);
                double depth=top?profile.Length:0;
                double dz=depth-relative.Origin.Z;
                if(Math.Abs(dz)>=radius-Join)return new List<ModelWeldSegment>();
                double lateral=Math.Sqrt((radius-dz)*(radius+dz))*(positive?1:-1);
                var radial=Add(Mul(cross,lateral),new Vector3(0,0,dz));
                var up=new Vector3(0,0,top?1:-1);
                var n=Mul(radial,1/radius);
                var across=Mul(cross,positive?1:-1);
                var along=Norm(Sub(up,Mul(n,n.Dot(up))));
                var alongWorld=Direction(along);
                var acrossWorld=Direction(across);
                var normal=Direction(up);
                double x=radial.Dot(relative.AxisX),y=radial.Dot(relative.AxisY);
                double start=MemberEndCuts.Z(part,true,x,y),end=MemberEndCuts.Z(part,false,x,y);
                if(end-start<=Join)return new List<ModelWeldSegment>();
                Vector3 At(double z)=>Add(Add(relative.Origin,radial),Mul(axis,z));
                var root=new Segment(At(start),At(end),pipe.Id);
                var clips=new List<double>{0,1};
                foreach(var ring in profile.Rings)
                    for(int j=0;j<ring.Count;j++)Splits(root,ring[j],ring[(j+1)%ring.Count],clips);
                clips.Sort();

                int before=result.Count;
                for(int j=1;j<clips.Count;j++)
                {
                    double lo=clips[j-1],hi=clips[j];
                    if((hi-lo)*(end-start)<=Join)continue;
                    var mid=root.At((lo+hi)/2);
                    // The joint needs material on the outside of the pipe wall.
                    // An intersection on a backwards-facing free edge is not a weld.
                    var probe=Add(mid,Mul(across,2*Join));
                    if(!Inside(mid,profile.Rings[0],true)||!Inside(probe,profile.Rings[0],true)||
                        profile.Rings.Skip(1).Any(h=>Inside(mid,h,false)||Inside(probe,h,false)))continue;

                    double Station(double t)=>(top?.5:0)+(start+(end-start)*t)/(2*length);
                    result.Add(new ModelWeldSegment
                    {
                        FaceKey=key,A=frame.ToWorld(root.At(lo)),B=frame.ToWorld(root.At(hi)),
                        AlongPlate=acrossWorld,AlongPart=alongWorld,PlateNormal=normal,
                        AlongPlateA=acrossWorld,AlongPlateB=acrossWorld,AlongPartA=alongWorld,AlongPartB=alongWorld,
                        SourceFrom=Station(lo),SourceTo=Station(hi)
                    });
                }
                if(before==result.Count)return new List<ModelWeldSegment>();
            }
            return result;
        }
    }
}
