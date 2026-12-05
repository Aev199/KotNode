using System;
using System.Collections.Generic;
using System.Linq;

namespace KotNode.Core
{
    public sealed class ModelWeldPath
    {
        public bool Top { get; set; }
        public bool? TrimObstacles { get; set; }
        public string FaceKey { get; set; }
    }

    public sealed class ModelWeldSegment
    {
        public Vector3 A { get; set; }
        public Vector3 B { get; set; }
        public Vector3 AlongPlate { get; set; }
        public Vector3 AlongPart { get; set; }
        // On a curved seam the radial direction changes continuously.
        // Per-end directions keep adjacent drawing rails and section toes joined.
        public Vector3 AlongPlateA { get; set; }
        public Vector3 AlongPlateB { get; set; }
        public Vector3 AlongPartA { get; set; }
        public Vector3 AlongPartB { get; set; }
        public Vector3 PlateNormal { get; set; }
        // Derived drawing geometry; never persisted as part of the weld rule.
        public Vector3 BarOutlineA { get; set; }
        public Vector3 BarOutlineB { get; set; }
        public Vector3 BarFlankDirection { get; set; }
        public bool ObstacleStart { get; set; }
        public bool ObstacleEnd { get; set; }
        public double? SourceFrom { get; set; }
        public double? SourceTo { get; set; }
        public string FaceKey { get; set; }
    }

    internal static partial class SpatialProjection
    {
        static Profile WeldSupportProfile(PartDefinition plate,bool top)
        {
            var profile=Shape(plate);
            if(top&&(plate.HasPlateSideBevel||plate.PolygonPlate?.PipeEdge?.Oblique!=null))
                profile.Rings[0]=plate.PolygonPlate.UpperContour().Points.Select(pt=>P(pt.X,pt.Y)).ToList();
            return profile;
        }

        // Intersect the physical primary faces in the support face's XY frame.
        // Clip each intersection against the real plate contour, including holes.
        internal static List<ModelWeldSegment> Contact(PartInstance primary,PartDefinition part,
            PartInstance support,PartDefinition plate,bool top,string faceKey)
        {
            var result=new List<ModelWeldSegment>();
            if(plate.Kind!=PartKind.RectangularPlate&&plate.Kind!=PartKind.PolygonPlate)return result;
            var profile=WeldSupportProfile(plate,top);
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
            // A true tangent cylinder may have no intersecting tessellated face
            // when its angular sampling misses the exact contact generator.
            // Recover the straight tangent span analytically, using the same
            // trimmed centreline and semantic span key as AddRebar.
            if(part.Kind==PartKind.Rebar)
            {
                AddTangentRebarContacts(primary,part,frame,profile,top,faceKey,result);
                AttachBarFlankOutlines(primary,part,frame,result);
            }
            return result;
        }

        // Derive the drawing outline of each real longitudinal flank from
        // the round bar axis and radius, even when the two roots are distinct.
        static void AttachBarFlankOutlines(PartInstance primary,PartDefinition part,RigidPlacement frame,
            List<ModelWeldSegment> result)
        {
            var bar=part.Rebar;double radius=bar.Diameter/2;
            for(int i=0;i<bar.Points.Count-1;i++)
            {
                var a=View(primary.Placement.ToWorld(bar.Points[i]),frame);
                var b=View(primary.Placement.ToWorld(bar.Points[i+1]),frame);
                var dir=Sub(b,a);double length=Math.Sqrt(dir.Dot(dir));
                if(length<=Join||Math.Abs(dir.Z)>length*.001)continue;
                var transverse=Norm(P(-dir.Y,dir.X));
                var worldTransverse=Sub(frame.ToWorld(transverse),frame.Origin);
                string key=Source(part,"cut:seg:"+i);
                foreach(var s in result.Where(s=>s.FaceKey==key))
                {
                    var ra=View(s.A,frame);var rb=View(s.B,frame);
                    double da=Sub(ra,a).Dot(transverse),db=Sub(rb,a).Dot(transverse);
                    double mid=(da+db)/2;
                    double orientation=Math.Abs(mid)>Join?mid:s.AlongPlate.Dot(worldTransverse);
                    if(Math.Abs(orientation)<=E)continue;
                    double side=orientation>0?1:-1;
                    s.BarOutlineA=frame.ToWorld(Add(ra,Mul(transverse,side*radius-da)));
                    s.BarOutlineB=frame.ToWorld(Add(rb,Mul(transverse,side*radius-db)));
                    s.BarFlankDirection=Mul(worldTransverse,side);
                }
            }
        }

        static void AddTangentRebarContacts(PartInstance primary,PartDefinition part,RigidPlacement frame,
            Profile profile,bool top,string faceKey,List<ModelWeldSegment> result)
        {
            var bar=part.Rebar;double radius=bar.Diameter/2;
            var points=bar.Points;int count=points.Count;
            var dirs=new Vector3[count-1];var trim=new double[count];
            for(int i=0;i<count-1;i++)dirs[i]=Norm(Sub(points[i+1],points[i]));
            for(int i=1;i<count-1;i++)
            {
                double angle=Math.Acos(Math.Max(-1,Math.Min(1,dirs[i-1].Dot(dirs[i]))));
                if(angle>1e-8)trim[i]=bar.BendRadii[i-1]*Math.Tan(angle/2);
            }
            double sign=top?1:-1;
            var up=new Vector3(0,0,sign);
            int facets=Math.Max(16,Math.Min(48,Steps(radius,Tau)));
            for(int i=0;i<count-1;i++)
            {
                string key=Source(part,"cut:seg:"+i);
                if(faceKey!=null&&key!=faceKey)continue;
                var a=View(primary.Placement.ToWorld(Add(points[i],Mul(dirs[i],trim[i]))),frame);
                var b=View(primary.Placement.ToWorld(Sub(points[i+1],Mul(dirs[i],trim[i+1]))),frame);
                if(Math.Abs(a.Z-sign*radius)>1e-6||Math.Abs(b.Z-sign*radius)>1e-6)continue;
                var rootA=P(a.X,a.Y);var rootB=P(b.X,b.Y);
                if(Len2(rootA,rootB)<=Join*Join)continue;
                var existing=result.Where(s=>s.FaceKey==key).ToList();
                // Keep the original geometric flanks if tessellation found both.
                if(existing.Any(s=>existing.Any(t=>s.AlongPlate.Dot(t.AlongPlate)<-.9&&
                    ((Dist2(s.A,t.A)<=Join*Join&&Dist2(s.B,t.B)<=Join*Join)||
                     (Dist2(s.A,t.B)<=Join*Join&&Dist2(s.B,t.A)<=Join*Join)))))continue;
                result.RemoveAll(s=>s.FaceKey==key);
                var segment=new Segment(rootA,rootB,primary.Id);
                var cuts=new List<double>{0,1};
                foreach(var ring in profile.Rings)
                    for(int j=0;j<ring.Count;j++)Splits(segment,ring[j],ring[(j+1)%ring.Count],cuts);
                cuts.Sort();
                var transverse=Norm(P(rootA.Y-rootB.Y,rootB.X-rootA.X));
                for(int j=1;j<cuts.Count;j++)
                {
                    double lo=cuts[j-1],hi=cuts[j];
                    if((hi-lo)*Math.Sqrt(Len2(rootA,rootB))<=Join)continue;
                    var mid=segment.At((lo+hi)/2);
                    if(!Inside(mid,profile.Rings[0],true)||profile.Rings.Skip(1).Any(r=>Inside(mid,r,false)))continue;
                    foreach(double side in new[]{-1.0,1.0})
                    {
                        var across=Mul(transverse,side);
                        var along=Norm(Add(across,Mul(up,Math.Tan(Math.PI/facets))));
                        result.Add(new ModelWeldSegment{FaceKey=key,A=frame.ToWorld(segment.At(lo)),B=frame.ToWorld(segment.At(hi)),
                            AlongPlate=Sub(frame.ToWorld(across),frame.Origin),
                            AlongPart=Sub(frame.ToWorld(along),frame.Origin),
                            PlateNormal=Sub(frame.ToWorld(up),frame.Origin)});
                    }
                }
            }
        }

        // Use the actual spatial boundary faces, including holes and cuts.
        sealed class WeldObstacle
        {
            internal Guid Id;
            internal List<Face> Faces;
            internal Vector3 Min,Max;
            internal bool Near(Vector3 a,Vector3 b)
                =>Math.Max(a.X,b.X)>=Min.X-E&&Math.Min(a.X,b.X)<=Max.X+E&&
                  Math.Max(a.Y,b.Y)>=Min.Y-E&&Math.Min(a.Y,b.Y)<=Max.Y+E&&
                  Math.Max(a.Z,b.Z)>=Min.Z-E&&Math.Min(a.Z,b.Z)<=Max.Z+E;
        }
        static bool OnWeldFace(Face f,Vector3 p)
        {
            var n=Norm(f.Normal);
            if(n.Dot(n)<E||Math.Abs(Sub(p,f.Origin).Dot(n))>1e-5)return false;
            var u=Norm(n.Cross(Math.Abs(n.Z)<.8?new Vector3(0,0,1):new Vector3(1,0,0)));
            var v=n.Cross(u);
            Func<Vector3,Vector3> local=x=>P(Sub(x,f.Origin).Dot(u),Sub(x,f.Origin).Dot(v));
            var q=local(p);
            return Inside(q,f.Rings[0].Select(local).ToList(),true)&&
                !f.Rings.Skip(1).Any(r=>Inside(q,r.Select(local).ToList(),false));
        }
        static List<double> WeldHits(WeldObstacle body,Vector3 a,Vector3 d)
        {
            var hits=new List<double>();
            foreach(var face in body.Faces)
            {
                var n=Norm(face.Normal);double divisor=n.Dot(d);
                if(Math.Abs(divisor)<=E)continue;
                double t=Sub(face.Origin,a).Dot(n)/divisor;
                if(OnWeldFace(face,Add(a,Mul(d,t))))hits.Add(t);
            }
            hits.Sort();
            var unique=new List<double>();
            foreach(double t in hits)
                if(unique.Count==0||Math.Abs(t-unique.Last())>1e-6)unique.Add(t);
            return unique;
        }
        static bool WeldInside(WeldObstacle body,Vector3 p)
        {
            // A tangent boundary alone is not material occupancy.
            if(body.Faces.Any(f=>OnWeldFace(f,p)))return false;
            int votes=0;
            foreach(var ray in new[]{new Vector3(1,.371,.613),new Vector3(.217,1,.547),new Vector3(.463,.293,1)})
                if(WeldHits(body,p,ray).Count(t=>t>E)%2==1)votes++;
            return votes>=2;
        }
        internal static Func<Guid,Guid,List<ModelWeldSegment>,List<ModelWeldSegment>> WeldTrimmer(AssemblyMark mark)
        {
            List<WeldObstacle> bodies=null;
            return (primary,secondary,path)=>{
                if(path.Count==0)return path;
                if(bodies==null)
                {
                    bodies=new List<WeldObstacle>();
                    foreach(var i in mark.Instances.Where(i=>ArrayExclusions.IsActive(mark,i.Id)))
                    {
                        var faces=new List<Face>();
                        CollectBody(i,mark.Parts.Single(p=>p.Id==i.PartId),new RigidPlacement(),false,
                            faces,new List<Segment>(),new ParametricProjection.Result());
                        var pts=faces.SelectMany(f=>f.Rings).SelectMany(r=>r).ToList();
                        if(pts.Count==0)continue;
                        bodies.Add(new WeldObstacle{Id=i.Id,Faces=faces,
                            Min=new Vector3(pts.Min(p=>p.X),pts.Min(p=>p.Y),pts.Min(p=>p.Z)),
                            Max=new Vector3(pts.Max(p=>p.X),pts.Max(p=>p.Y),pts.Max(p=>p.Z))});
                    }
                }
                var result=new List<ModelWeldSegment>();
                for(int index=0;index<path.Count;index++)
                {
                    var s=path[index];var d=Sub(s.B,s.A);
                    if(d.Dot(d)<=Join*Join)continue;
                    // Probe the exposed groove, not the opposite side.
                    var shift=Mul(Add(s.AlongPlate??P(0,0),s.PlateNormal??P(0,0)),.02);
                    var a=s.AlongPartA==null?Add(s.A,shift):ModelWelds.PipeGrooveProbe(s,true,.02);
                    var b=s.AlongPartB==null?Add(s.B,shift):ModelWelds.PipeGrooveProbe(s,false,.02);
                    var probeDirection=Sub(b,a);
                    var blocked=new List<Tuple<double,double>>();
                    foreach(var body in bodies.Where(x=>x.Id!=primary&&x.Id!=secondary&&x.Near(a,b)))
                    {
                        var cuts=new List<double>{0,1};
                        cuts.AddRange(WeldHits(body,a,probeDirection).Where(t=>t>E&&t<1-E));
                        cuts.Sort();
                        for(int k=1;k<cuts.Count;k++)
                        {
                            double lo=cuts[k-1],hi=cuts[k];
                            if(hi-lo>E&&WeldInside(body,Add(a,Mul(probeDirection,(lo+hi)/2))))
                                blocked.Add(Tuple.Create(lo,hi));
                        }
                    }
                    double sourceA=s.SourceFrom??(double)index/path.Count,sourceB=s.SourceTo??(double)(index+1)/path.Count;
                    Vector3 Interpolate(Vector3 x,Vector3 y,double t)=>x==null||y==null?null:Add(x,Mul(Sub(y,x),t));
                    void Keep(double lo,double hi)
                    {
                        if((hi-lo)*Math.Sqrt(d.Dot(d))<=Join)return;
                        result.Add(new ModelWeldSegment{A=Add(s.A,Mul(d,lo)),B=Add(s.A,Mul(d,hi)),
                            FaceKey=s.FaceKey,AlongPlate=s.AlongPlate,AlongPart=s.AlongPart,PlateNormal=s.PlateNormal,
                            AlongPlateA=s.AlongPlateA==null?null:Norm(Interpolate(s.AlongPlateA,s.AlongPlateB,lo)),
                            AlongPlateB=s.AlongPlateB==null?null:Norm(Interpolate(s.AlongPlateA,s.AlongPlateB,hi)),
                            AlongPartA=s.AlongPartA==null?null:Norm(Interpolate(s.AlongPartA,s.AlongPartB,lo)),
                            AlongPartB=s.AlongPartB==null?null:Norm(Interpolate(s.AlongPartA,s.AlongPartB,hi)),
                            BarOutlineA=Interpolate(s.BarOutlineA,s.BarOutlineB,lo),BarOutlineB=Interpolate(s.BarOutlineA,s.BarOutlineB,hi),
                            BarFlankDirection=s.BarFlankDirection,
                            ObstacleStart=lo>E||s.ObstacleStart,ObstacleEnd=hi<1-E||s.ObstacleEnd,
                            SourceFrom=sourceA+(sourceB-sourceA)*lo,SourceTo=sourceA+(sourceB-sourceA)*hi});
                    }
                    double cursor=0;
                    foreach(var gap in blocked.OrderBy(x=>x.Item1))
                    {
                        if(gap.Item1>cursor)Keep(cursor,gap.Item1);
                        cursor=Math.Max(cursor,gap.Item2);
                    }
                    Keep(cursor,1);
                }
                return result;
            };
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
        public const string PipeFitFaceKey="plate-fit:pipe-outside";

        public const string BothPipeEndFaces="pipe-end:both";
        public const string PositivePipeFlank="pipe-flank:positive";
        public const string NegativePipeFlank="pipe-flank:negative";

        public static bool IsPipeFlank(string key)=>key==PositivePipeFlank||key==NegativePipeFlank;

        internal static string PipeEndFaceKey(bool start,bool inner)
            =>"pipe-end:"+(start?"start:":"end:")+(inner?"inner":"outer");

        public static bool IsPipeEndFace(string key)
            =>key!=null&&key.StartsWith("pipe-end:",StringComparison.Ordinal);

        public static bool CanUsePipeEnd(AssemblyMark mark,Guid pipe,Guid plate)
        {
            PartKind? Kind(Guid id)
            {
                var instance=mark.Instances.FirstOrDefault(i=>i.Id==id);
                return instance==null?null:mark.Parts.FirstOrDefault(p=>p.Id==instance.PartId)?.Kind;
            }
            var support=Kind(plate);
            return Kind(pipe)==PartKind.Pipe&&(support==PartKind.RectangularPlate||support==PartKind.PolygonPlate);
        }

        // The combined path reserves one interval per contour even if the
        // support clips parts of it. View selections keep the same meaning.
        public static List<ModelWeldSegment> PairPipeEndContours(List<ModelWeldSegment> candidates)
        {
            var outer=candidates.Where(s=>IsPipeEndFace(s.FaceKey)&&s.FaceKey.EndsWith(":outer",StringComparison.Ordinal)).ToList();
            var inner=candidates.Where(s=>IsPipeEndFace(s.FaceKey)&&s.FaceKey.EndsWith(":inner",StringComparison.Ordinal)).ToList();
            if(outer.Count==0||inner.Count==0)return new List<ModelWeldSegment>();
            var path=new List<ModelWeldSegment>(outer.Count+inner.Count);
            foreach(var s in outer.Concat(inner))
            {
                double start=s.FaceKey.EndsWith(":inner",StringComparison.Ordinal)?.5:0;
                path.Add(new ModelWeldSegment
                {
                    A=s.A,B=s.B,FaceKey=s.FaceKey,AlongPlate=s.AlongPlate,AlongPart=s.AlongPart,
                    AlongPlateA=s.AlongPlateA,AlongPlateB=s.AlongPlateB,
                    AlongPartA=s.AlongPartA,AlongPartB=s.AlongPartB,PlateNormal=s.PlateNormal,
                    SourceFrom=start+s.SourceFrom/2,SourceTo=start+s.SourceTo/2
                });
            }
            return path;
        }

        static int PipeFitEdgeIndex(AssemblyMark mark,Guid pipe,Guid plate)
        {
            var fit=mark.PlateFits?.FirstOrDefault(r=>r.TargetInstanceId==plate);
            if(fit?.LeftFace==PlateFace.PipeOutside&&fit.LeftInstanceId==pipe)return 3;
            if(fit?.RightFace==PlateFace.PipeOutside&&fit.RightInstanceId==pipe)return 1;
            return -1;
        }

        public static bool IsPipeFitPair(AssemblyMark mark,Guid pipe,Guid plate)
            =>PipeFitEdgeIndex(mark,pipe,plate)>=0;

        public static string Source(Guid ruleId)=>"model-weld:"+ruleId.ToString("N");
        public static bool IsModelSource(string key)=>key!=null&&key.StartsWith("model-weld:",StringComparison.Ordinal);
        public static Func<Guid,Guid,List<ModelWeldSegment>,List<ModelWeldSegment>> CreateTrimmer(AssemblyMark mark)
            =>SpatialProjection.WeldTrimmer(mark);
        public static Func<Vector3,Vector3,List<Tuple<double,double,bool>>> CreateVisibility(AssemblyMark scene,RigidPlacement frame,bool section)
            =>SpatialProjection.ModelVisibility(scene,frame,section);

        static Vector3 Offset(Vector3 p,Vector3 u,double a,Vector3 v,double b)
            =>new Vector3(p.X+(u?.X??0)*a+(v?.X??0)*b,p.Y+(u?.Y??0)*a+(v?.Y??0)*b,p.Z+(u?.Z??0)*a+(v?.Z??0)*b);
        // Move into the open groove on both sides of the weld cross section.
        // At an acute contact, the plate normal alone can point into the pipe.
        internal static Vector3 PipeGrooveProbe(ModelWeldSegment segment,bool start,double distance)
            =>start?Offset(segment.A,segment.AlongPlateA,distance,segment.AlongPartA,distance):
                Offset(segment.B,segment.AlongPlateB,distance,segment.AlongPartB,distance);

        // Three rails of a raised presentation ribbon. They are NOT the
        // physical root or a weld solid and never enter HLR, mass or sections.
        // A tangent round bar has nearly parallel fillet directions; give that
        // narrow groove a readable display width rather than coincident rails.
        public static IEnumerable<Tuple<Vector3,Vector3>> DisplayStripes(ModelWeldSegment s,double leg)
        {
            var up=s.PlateNormal??s.AlongPart;var across=s.AlongPlate;
            var along=s.AlongPart;
            if(along==null||along.Dot(along)<1e-12)along=up;
            double size=Math.Max(leg,2);
            const double lift=.25;
            bool narrow=s.AlongPartA==null&&along!=null&&across!=null&&along.Dot(across)>.92;
            foreach(double fraction in new[]{0.0,.5,1.0})
            {
                double a,b,c;
                if(narrow)
                {
                    // The crown must stay outside the circular body, not disappear into it.
                    // Use the actual outline distance when the longitudinal bar is known.
                    double distance=s.BarOutlineA==null?0:new Vector3(s.BarOutlineA.X-s.A.X,s.BarOutlineA.Y-s.A.Y,s.BarOutlineA.Z-s.A.Z).Dot(across);
                    a=Math.Max(size*.4,distance*.65)+size*.9*fraction;
                    b=0;
                    c=lift+(fraction==.5?size*.35:0);
                }
                else
                {
                    a=lift+size*fraction;
                    b=size*(1-fraction);
                    c=lift+(fraction==.5?size*.28:0);
                }
                Vector3 Rail(Vector3 point,Vector3 transverse,Vector3 longitudinal)
                    =>Offset(Offset(point,s.AlongPartA==null?up:longitudinal,c,transverse,a),longitudinal,b,null,0);
                yield return Tuple.Create(Rail(s.A,s.AlongPlateA??across,s.AlongPartA??along),
                    Rail(s.B,s.AlongPlateB??across,s.AlongPartB??along));
            }
        }

        // Each adjacent rail pair bounds one planar quadrilateral. The crown
        // gives the surface contrast in shaded visual styles, while the rails
        // themselves remain selectable and readable in wireframe.
        public static IEnumerable<Vector3[]> DisplayPanels(ModelWeldSegment s,double leg)
        {
            var rails=DisplayStripes(s,leg).ToList();
            for(int i=1;i<rails.Count;i++)
            {
                var a=rails[i-1];var b=rails[i];
                yield return new[]{a.Item1,a.Item2,b.Item2,b.Item1};
            }
        }

        static bool SamePoint(Vector3 a,Vector3 b)
            =>Math.Abs(a.X-b.X)<1e-5&&Math.Abs(a.Y-b.Y)<1e-5&&Math.Abs(a.Z-b.Z)<1e-5;

        // At a tangent cylinder/plate contact the two neighbouring facets have
        // the same root but opposite transverse fillet directions. They are
        // two sides of one physical connection, not two independent rules.
        static bool TangentFlanks(List<ModelWeldSegment> path,ModelWeldSegment s)
            =>s.AlongPlate!=null&&path.Any(t=>!ReferenceEquals(t,s)&&t.AlongPlate!=null&&
                t.AlongPlate.Dot(s.AlongPlate)<-.9&&
                ((SamePoint(s.A,t.A)&&SamePoint(s.B,t.B))||(SamePoint(s.A,t.B)&&SamePoint(s.B,t.A))));

        public static IEnumerable<ParametricProjection.Curve2> Project(List<ModelWeldSegment> path,
            RigidPlacement frame,bool section,Guid primary,Guid rule,Func<Vector3,Vector3,List<Tuple<double,double,bool>>> visibility=null,
            double tangentBarRadius=0,bool fullCut=false)
        {
            var normal=frame.AxisX.Cross(frame.AxisY);
            // A full section includes the projection of material behind the cut.
            // Keep clipping by the section plane, but render uncut longitudinal
            // welds there by the same rules as an ordinary view.
            bool showOutline=!section||fullCut;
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
                // In a view normal to the plate, a tangent round bar hides its
                // common contact line. Show each flank at the corresponding
                // projected outline of the bar, not on the shared axis.
                // This is a drawing convention only: path and source interval
                // still refer to the same physical weld. An edge-on view retains
                // the root so coincident flank images can be merged normally.
                double flankOffset=0;
                var segment=path[i];
                bool outline=showOutline&&segment.PlateNormal!=null&&Math.Abs(segment.PlateNormal.Dot(normal))>.995&&
                    segment.BarOutlineA!=null&&segment.BarOutlineB!=null&&segment.BarFlankDirection!=null;
                if(outline)
                {
                    var oa=Offset(segment.BarOutlineA,frame.Origin,-1,null,0);
                    var ob=Offset(segment.BarOutlineB,frame.Origin,-1,null,0);
                    pa=new Point2(oa.Dot(frame.AxisX),oa.Dot(frame.AxisY));
                    pb=new Point2(ob.Dot(frame.AxisX),ob.Dot(frame.AxisY));
                    dx=pb.X-pa.X;dy=pb.Y-pa.Y;
                    sx=segment.BarFlankDirection.Dot(frame.AxisX);sy=segment.BarFlankDirection.Dot(frame.AxisY);
                }
                else if(showOutline&&tangentBarRadius>0&&segment.PlateNormal!=null&&
                    Math.Abs(segment.PlateNormal.Dot(normal))>1-1e-6&&TangentFlanks(path,segment))
                {
                    flankOffset=tangentBarRadius;
                    double ux=segment.AlongPlate.Dot(frame.AxisX),uy=segment.AlongPlate.Dot(frame.AxisY);
                    pa=new Point2(pa.X+flankOffset*ux,pa.Y+flankOffset*uy);
                    pb=new Point2(pb.X+flankOffset*ux,pb.Y+flankOffset*uy);
                }
                // Sample just outside the displayed flank. For all ordinary
                // seams the sample remains at the actual root.
                var av=Offset(outline?segment.BarOutlineA:a,segment.PlateNormal,.05,outline?segment.BarFlankDirection:segment.AlongPlate,flankOffset+.05);
                var bv=Offset(outline?segment.BarOutlineB:b,segment.PlateNormal,.05,outline?segment.BarFlankDirection:segment.AlongPlate,flankOffset+.05);
                if(segment.AlongPartA!=null)
                {
                    av=PipeGrooveProbe(segment,true,.05);
                    bv=PipeGrooveProbe(segment,false,.05);
                }
                var ranges=visibility==null?new List<Tuple<double,double,bool>>{Tuple.Create(0.0,1.0,false)}:visibility(av,bv);
                if(segment.FaceKey==PipeFitFaceKey&&ranges.Count>1)
                {
                    ranges=ranges.ToList();
                    // The outward visibility probe can cross the plate side at
                    // the two ends by its own 0.05 mm offset.
                    double length=Math.Sqrt(Math.Pow(b.X-a.X,2)+Math.Pow(b.Y-a.Y,2)+Math.Pow(b.Z-a.Z,2));
                    double probeReach=segment.AlongPartA==null?.05:.1;
                    if(segment.SourceFrom==0&&ranges[0].Item2*length<=probeReach)
                    {
                        ranges[1]=Tuple.Create(ranges[0].Item1,ranges[1].Item2,ranges[1].Item3);
                        ranges.RemoveAt(0);
                    }
                    int last=ranges.Count-1;
                    if(last>0&&segment.SourceTo==1&&(1-ranges[last].Item1)*length<=probeReach)
                    {
                        ranges[last-1]=Tuple.Create(ranges[last-1].Item1,ranges[last].Item2,ranges[last-1].Item3);
                        ranges.RemoveAt(last);
                    }
                }
                foreach(var range in ranges)
                {
                    double lo=Math.Max(start,range.Item1),hi=Math.Min(end,range.Item2);
                    if((hi-lo)*Math.Sqrt(dx*dx+dy*dy)<1e-7)continue;
                    yield return new ParametricProjection.Curve2{X0=pa.X+lo*dx,Y0=pa.Y+lo*dy,
                        X1=pa.X+hi*dx,Y1=pa.Y+hi*dy,InstanceId=primary,SourceKey=Source(rule),Hidden=range.Item3,
                        WeldSideX=sx,WeldSideY=sy,
                        WeldObstacleStart=segment.ObstacleStart&&lo<=1e-7,WeldObstacleEnd=segment.ObstacleEnd&&hi>=1-1e-7,
                        SourceFrom=(segment.SourceFrom??(double)i/path.Count)+((segment.SourceTo??(double)(i+1)/path.Count)-(segment.SourceFrom??(double)i/path.Count))*lo,
                        SourceTo=(segment.SourceFrom??(double)i/path.Count)+((segment.SourceTo??(double)(i+1)/path.Count)-(segment.SourceFrom??(double)i/path.Count))*hi};
                }
            }
        }

        public static List<ModelWeldSegment> Contact(AssemblyMark mark,Guid primaryId,Guid supportId,bool top,string faceKey=null)
        {
            var primary=mark.Instances.FirstOrDefault(i=>i.Id==primaryId);
            var support=mark.Instances.FirstOrDefault(i=>i.Id==supportId);
            if(primary==null||support==null||primary==support)return new List<ModelWeldSegment>();
            var primaryPart=mark.Parts.Single(p=>p.Id==primary.PartId);
            var supportPart=mark.Parts.Single(p=>p.Id==support.PartId);
            if(IsPipeFlank(faceKey))
                return SpatialProjection.PipeFlankContact(primary,primaryPart,support,supportPart,faceKey==PositivePipeFlank);
            int fittedEdge=PipeFitEdgeIndex(mark,primaryId,supportId);
            if(fittedEdge>=0&&(faceKey==null||faceKey==PipeFitFaceKey))
                return SpatialProjection.PipeFitContact(primary,primaryPart,support,supportPart.PolygonPlate,top,fittedEdge);
            if(faceKey==PipeFitFaceKey)return new List<ModelWeldSegment>();
            if(faceKey==null||IsPipeEndFace(faceKey))
            {
                var ends=SpatialProjection.PipeEndContact(primary,primaryPart,support,supportPart,top);
                if(faceKey==BothPipeEndFaces)
                    return ends==null?new List<ModelWeldSegment>():PairPipeEndContours(ends);
                if(faceKey!=null)
                    return ends?.Where(s=>s.FaceKey==faceKey).ToList()??new List<ModelWeldSegment>();
                if(ends!=null)return ends;
            }
            return SpatialProjection.Contact(primary,primaryPart,support,supportPart,top,faceKey);
        }
    }
}
