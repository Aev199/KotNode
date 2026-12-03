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
        public Vector3 PlateNormal { get; set; }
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
                        AlongPlate=Sub(frame.ToWorld(across),frame.Origin),AlongPart=Sub(frame.ToWorld(along),frame.Origin),
                        PlateNormal=Sub(frame.ToWorld(up),frame.Origin)});
                }
            }
            return result;
        }

        // Build the same occluding faces as the ordinary parametric HLR once per view.
        internal static Func<Vector3,Vector3,List<Tuple<double,double,bool>>> ModelVisibility(AssemblyMark scene,RigidPlacement frame,bool section)
        {
            var faces=new List<Face>();var candidates=new List<Segment>();var result=new ParametricProjection.Result();
            foreach(var i in scene.Instances.Where(i=>ArrayExclusions.IsActive(scene,i.Id)))
                CollectBody(i,scene.Parts.Single(p=>p.Id==i.PartId),frame,section,faces,candidates,result);
            return (a,b)=>{
                var s=new Segment(View(a,frame),View(b,frame),Guid.Empty);
                var ranges=new List<Tuple<double,double,bool>>();
                if(Len2(s.A,s.B)<=Join*Join)return ranges;
                var near=faces.Where(f=>Overlaps(s,f)).ToList();var cuts=new List<double>{0,1};
                foreach(var f in near)
                {
                    foreach(var ring in f.Rings)for(int k=0;k<ring.Count;k++)Splits(s,ring[k],ring[(k+1)%ring.Count],cuts);
                    double x=Sub(s.A,f.Origin).Dot(f.Normal),y=Sub(s.B,f.Origin).Dot(f.Normal);
                    if(x*y<0)cuts.Add(x/(x-y));
                }
                cuts.Sort();
                for(int k=1;k<cuts.Count;k++)
                {
                    double lo=cuts[k-1],hi=cuts[k];if(hi-lo<=E)continue;
                    var mid=s.At((lo+hi)/2);
                    bool hidden=near.Any(f=>{var z=f.Depth(mid);return z.HasValue&&(!section||z.Value<=E)&&z.Value>mid.Z+E;});
                    if(ranges.Count>0&&ranges[ranges.Count-1].Item3==hidden)
                    {var prior=ranges[ranges.Count-1];ranges[ranges.Count-1]=Tuple.Create(prior.Item1,hi,hidden);}
                    else ranges.Add(Tuple.Create(lo,hi,hidden));
                }
                return ranges;
            };
        }
    }

    public static class ModelWelds
    {
        public static string Source(Guid ruleId)=>"model-weld:"+ruleId.ToString("N");
        public static bool IsModelSource(string key)=>key!=null&&key.StartsWith("model-weld:",StringComparison.Ordinal);
        public static Func<Vector3,Vector3,List<Tuple<double,double,bool>>> CreateVisibility(AssemblyMark scene,RigidPlacement frame,bool section)
            =>SpatialProjection.ModelVisibility(scene,frame,section);

        static Vector3 Offset(Vector3 p,Vector3 u,double a,Vector3 v,double b)
            =>new Vector3(p.X+(u?.X??0)*a+(v?.X??0)*b,p.Y+(u?.Y??0)*a+(v?.Y??0)*b,p.Z+(u?.Z??0)*a+(v?.Z??0)*b);
        // Three selectable spatial lines on the exposed fillet surface, rather than
        // the buried root line. The small lift avoids coincident CAD surfaces.
        public static IEnumerable<Tuple<Vector3,Vector3>> DisplayStripes(ModelWeldSegment s,double leg)
        {
            var up=s.PlateNormal??s.AlongPart;var across=s.AlongPlate;
            var along=s.AlongPart;
            if(along==null||along.Dot(along)<1e-12)along=up;
            const double lift=.2;
            foreach(double fraction in new[]{.15,.5,.85})
            {
                var a=Offset(Offset(s.A,up,lift,across,lift),across,leg*fraction,along,leg*(1-fraction));
                var b=Offset(Offset(s.B,up,lift,across,lift),across,leg*fraction,along,leg*(1-fraction));
                yield return Tuple.Create(a,b);
            }
        }

        public static IEnumerable<ParametricProjection.Curve2> Project(List<ModelWeldSegment> path,
            RigidPlacement frame,bool section,Guid primary,Guid rule,Func<Vector3,Vector3,List<Tuple<double,double,bool>>> visibility=null)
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
                // Prefer the outward side of the support. In a face-on view it
                // projects to zero, so use the physical transverse fillet direction.
                double sx=0,sy=0;
                foreach(var dir in new[]{path[i].PlateNormal,path[i].AlongPlate,path[i].AlongPart})
                {
                    if(dir==null)continue;
                    sx=dir.Dot(frame.AxisX);sy=dir.Dot(frame.AxisY);
                    if(Math.Abs(dx*sy-dy*sx)>1e-8*Math.Sqrt(dx*dx+dy*dy))break;
                }
                // A tiny offset into the exposed weld avoids classifying the root
                // itself as hidden by its own coincident support face.
                var av=Offset(a,path[i].PlateNormal,.05,path[i].AlongPlate,.05);
                var bv=Offset(b,path[i].PlateNormal,.05,path[i].AlongPlate,.05);
                var ranges=visibility==null?new List<Tuple<double,double,bool>>{Tuple.Create(0.0,1.0,false)}:visibility(av,bv);
                foreach(var range in ranges)
                {
                    double lo=Math.Max(start,range.Item1),hi=Math.Min(end,range.Item2);
                    if((hi-lo)*Math.Sqrt(dx*dx+dy*dy)<1e-7)continue;
                    yield return new ParametricProjection.Curve2{X0=pa.X+lo*dx,Y0=pa.Y+lo*dy,
                        X1=pa.X+hi*dx,Y1=pa.Y+hi*dy,InstanceId=primary,SourceKey=Source(rule),Hidden=range.Item3,
                        WeldSideX=sx,WeldSideY=sy,SourceFrom=(i+lo)/path.Count,SourceTo=(i+hi)/path.Count};
                }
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
