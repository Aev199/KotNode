using System;
using System.Collections.Generic;
using System.Linq;

namespace KotNode.Core
{
    internal static partial class SpatialProjection
    {
        // A pipe bearing on a plane has two distinct weld roots. Derive
        // them from the actual end plane and radii, including an oblique cut.
        internal static List<ModelWeldSegment> PipeEndContact(PartInstance pipe,PartDefinition part,
            PartInstance support,PartDefinition plate,bool top)
        {
            if(part.Kind!=PartKind.Pipe||(plate.Kind!=PartKind.RectangularPlate&&plate.Kind!=PartKind.PolygonPlate))
                return null;
            double outer=part.Pipe.OuterDiameter/2;
            double depth=top?(plate.Kind==PartKind.PolygonPlate?plate.PolygonPlate.Thickness:plate.Plate.Thickness):0;
            var frame=new RigidPlacement{Origin=support.Placement.ToWorld(new Vector3(0,0,depth)),
                AxisX=support.Placement.AxisX,AxisY=support.Placement.AxisY};
            var relative=pipe.Placement.RelativeTo(frame);
            var axis=relative.AxisX.Cross(relative.AxisY);
            var up=new Vector3(0,0,top?1:-1);
            Vector3 Orient(Vector3 local)=>Add(Add(Mul(relative.AxisX,local.X),Mul(relative.AxisY,local.Y)),Mul(axis,local.Z));
            foreach(bool start in new[]{true,false})
            {
                var cut=start?part.EndCuts?.Start:part.EndCuts?.End;
                double sx=MemberEndCuts.SlopeX(cut),sy=MemberEndCuts.SlopeY(cut);
                double intercept=MemberEndCuts.Intercept(part,start);
                var inward=Norm(Orient(new Vector3(-sx,-sy,1)));
                if(!start)inward=Mul(inward,-1);
                if(inward.Dot(up)<=0||Math.Abs(relative.Origin.Z+axis.Z*intercept)>Join||
                    outer*Math.Sqrt(Math.Pow(relative.AxisX.Z+axis.Z*sx,2)+Math.Pow(relative.AxisY.Z+axis.Z*sy,2))>Join)
                    continue;

                var profile=WeldSupportProfile(plate,top);
                var result=new List<ModelWeldSegment>();
                var normal=Sub(frame.ToWorld(up),frame.Origin);
                const double sagitta=.01;
                Vector3 Direction(Vector3 v)=>Sub(frame.ToWorld(v),frame.Origin);

                foreach(bool inner in new[]{false,true})
                {
                    double r=inner?outer-part.Pipe.Thickness:outer;
                    string key=ModelWelds.PipeEndFaceKey(start,inner);
                    int count=Steps(r*Math.Sqrt(1+sx*sx+sy*sy),Tau,sagitta);
                    (Vector3 Root,Vector3 Across,Vector3 Along) At(double station)
                    {
                        double t=Tau*(station==1?0:station),dx=Math.Cos(t),dy=Math.Sin(t);
                        var p=relative.ToWorld(new Vector3(r*dx,r*dy,intercept+r*(sx*dx+sy*dy)));
                        var radial=Orient(P(dx,dy));
                        var across=Norm(P(radial.X,radial.Y));
                        return (P(p.X,p.Y),Direction(Mul(across,inner?-1:1)),
                            Direction(Norm(Sub(up,Mul(radial,up.Dot(radial))))));
                    }

                    var a=At(0);
                    for(int i=0;i<count;i++)
                    {
                        double from=(double)i/count,to=(double)(i+1)/count;
                        var b=At(to);
                        var root=new Segment(a.Root,b.Root,pipe.Id);
                        var clips=new List<double>{0,1};
                        foreach(var ring in profile.Rings)
                            for(int j=0;j<ring.Count;j++)Splits(root,ring[j],ring[(j+1)%ring.Count],clips);
                        clips.Sort();
                        for(int j=1;j<clips.Count;j++)
                        {
                            double lo=clips[j-1],hi=clips[j];
                            if((hi-lo)*Math.Sqrt(Dist2(a.Root,b.Root))<=Join)continue;
                            var mid=root.At((lo+hi)/2);
                            if(!Inside(mid,profile.Rings[0],true)||profile.Rings.Skip(1).Any(h=>Inside(mid,h,false)))continue;
                            Vector3 Along(Vector3 u,Vector3 v,double t)=>Norm(Add(Mul(u,1-t),Mul(v,t)));
                            result.Add(new ModelWeldSegment
                            {
                                A=frame.ToWorld(root.At(lo)),B=frame.ToWorld(root.At(hi)),FaceKey=key,
                                AlongPlate=Along(a.Across,b.Across,(lo+hi)/2),
                                AlongPlateA=Along(a.Across,b.Across,lo),AlongPlateB=Along(a.Across,b.Across,hi),
                                AlongPart=Along(a.Along,b.Along,(lo+hi)/2),
                                AlongPartA=Along(a.Along,b.Along,lo),AlongPartB=Along(a.Along,b.Along,hi),
                                PlateNormal=normal,SourceFrom=from+(to-from)*lo,SourceTo=from+(to-from)*hi
                            });
                        }
                        a=b;
                    }
                }
                return result;
            }
            return null;
        }
    }
}
