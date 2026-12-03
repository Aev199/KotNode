using System;
using System.Collections.Generic;
using System.Linq;

namespace KotNode.Core
{
    public sealed class ModelWeldPath
    {
        public bool Top { get; set; }
        public string FaceKey { get; set; }
    }

    public sealed class ModelWeldSegment
    {
        public Vector3 A { get; set; }
        public Vector3 B { get; set; }
        public Vector3 AlongPlate { get; set; }
        public Vector3 AlongPart { get; set; }
        public string FaceKey { get; set; }
    }

    internal static partial class SpatialProjection
    {
        // Intersect the physical primary faces in the support face's XY frame.
        // Clip each intersection against the real plate contour, including holes.
        internal static List<ModelWeldSegment> Contact(PartInstance primary,PartDefinition part,
            PartInstance support,PartDefinition plate,bool top,string faceKey)
        {
            var result=new List<ModelWeldSegment>();
            if(plate.Kind!=PartKind.RectangularPlate&&plate.Kind!=PartKind.PolygonPlate)return result;
            var profile=Shape(plate);
            var frame=new RigidPlacement{Origin=support.Placement.ToWorld(new Vector3(0,0,top?profile.Length:0)),
                AxisX=support.Placement.AxisX,AxisY=support.Placement.AxisY};
            var faces=new List<Face>();
            CollectBody(primary,part,frame,false,faces,new List<Segment>(),new ParametricProjection.Result());
            foreach(var face in faces.Where(f=>f.CutKey!=null&&(faceKey==null||faceKey==f.CutKey)))
            foreach(var segment in CutFace(face,primary.Id))
            {
                var cuts=new List<double>{0,1};
                foreach(var ring in profile.Rings)
                    for(int k=0;k<ring.Count;k++)Splits(segment,ring[k],ring[(k+1)%ring.Count],cuts);
                cuts.Sort();
                for(int k=1;k<cuts.Count;k++)
                {
                    var a=segment.At(cuts[k-1]);var b=segment.At(cuts[k]);
                    if(Dist2(a,b)<=Join*Join)continue;
                    var mid=segment.At((cuts[k-1]+cuts[k])/2);
                    if(!Inside(mid,profile.Rings[0],true)||profile.Rings.Skip(1).Any(h=>Inside(mid,h,false)))continue;
                    var n=Norm(face.Normal);
                    var axis=part.Kind==PartKind.Rebar?null:primary.Placement.AxisX.Cross(primary.Placement.AxisY);
                    if(axis!=null&&(face.CutKey.EndsWith(":bottom")||face.CutKey.EndsWith(":top")))
                    {
                        var localAxis=Sub(View(Add(frame.Origin,axis),frame),View(frame.Origin,frame));
                        if((n.Dot(localAxis)>0)==face.CutKey.EndsWith(":bottom"))n=Mul(n,-1);
                    }
                    var across=Norm(new Vector3(n.X,n.Y,0));
                    var up=new Vector3(0,0,top?1:-1);
                    var along=Norm(Sub(up,Mul(n,n.Dot(up))));
                    result.Add(new ModelWeldSegment{FaceKey=face.CutKey,A=frame.ToWorld(a),B=frame.ToWorld(b),
                        AlongPlate=Sub(frame.ToWorld(across),frame.Origin),AlongPart=Sub(frame.ToWorld(along),frame.Origin)});
                }
            }
            return result;
        }
    }

    public static class ModelWelds
    {
        public static string Source(Guid ruleId)=>"model-weld:"+ruleId.ToString("N");

        public static IEnumerable<ParametricProjection.Curve2> Project(List<ModelWeldSegment> path,
            RigidPlacement frame,bool section,Guid primary,Guid rule)
        {
            var normal=frame.AxisX.Cross(frame.AxisY);
            for(int i=0;i<path.Count;i++)
            {
                var a=path[i].A;var b=path[i].B;
                var da=new Vector3(a.X-frame.Origin.X,a.Y-frame.Origin.Y,a.Z-frame.Origin.Z);
                var db=new Vector3(b.X-frame.Origin.X,b.Y-frame.Origin.Y,b.Z-frame.Origin.Z);
                var pa=new Point2(da.Dot(frame.AxisX),da.Dot(frame.AxisY));
                var pb=new Point2(db.Dot(frame.AxisX),db.Dot(frame.AxisY));
                double za=da.Dot(normal);
                double zb=db.Dot(normal);
                if(section&&za>1e-7&&zb>1e-7)continue;
                double start=section&&za>1e-7?za/(za-zb):0;
                double end=section&&zb>1e-7?za/(za-zb):1;
                double dx=pb.X-pa.X,dy=pb.Y-pa.Y;
                if((end-start)*Math.Sqrt(dx*dx+dy*dy)<1e-7)continue;
                yield return new ParametricProjection.Curve2{X0=pa.X+start*dx,Y0=pa.Y+start*dy,
                    X1=pa.X+end*dx,Y1=pa.Y+end*dy,InstanceId=primary,SourceKey=Source(rule),
                    SourceFrom=(i+start)/path.Count,SourceTo=(i+end)/path.Count};
            }
        }

        public static List<ModelWeldSegment> Contact(AssemblyMark mark,Guid primaryId,Guid supportId,bool top,string faceKey=null)
        {
            var primary=mark.Instances.FirstOrDefault(i=>i.Id==primaryId);
            var support=mark.Instances.FirstOrDefault(i=>i.Id==supportId);
            if(primary==null||support==null||primary==support)return new List<ModelWeldSegment>();
            return SpatialProjection.Contact(primary,mark.Parts.Single(p=>p.Id==primary.PartId),
                support,mark.Parts.Single(p=>p.Id==support.PartId),top,faceKey);
        }
    }
}
