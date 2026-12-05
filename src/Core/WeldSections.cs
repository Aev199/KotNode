using System;
using System.Collections.Generic;
using System.Linq;
namespace KotNode.Core
{
    public sealed class WeldCutPatch
    {
        public Guid WeldId { get; set; }
        public Point2 Root { get; set; }
        public List<Point2> Points { get; set; }=new List<Point2>();
    }
    public static class WeldSections
    {
        // The longitudinal boundaries of a curved cover plate have an explicit
        // contact with the supporting pipe. Smooth silhouettes do not identify a joint.
        public static bool TryEdge(string key,out int edge)
        {
            edge=0;
            if(key=="spatial:CurvedPlate:inner-start"||key=="spatial:CurvedPlate:outer-start")return true;
            if(key=="spatial:CurvedPlate:inner-end"||key=="spatial:CurvedPlate:outer-end"){edge=1;return true;}
            return false;
        }
        static bool PipeContact(AssemblyMark mark,Vector3 world)
        {
            foreach(var inst in mark.Instances.Where(i=>ArrayExclusions.IsActive(mark,i.Id)))
            {
                var part=mark.Parts.FirstOrDefault(p=>p.Id==inst.PartId);
                if(part?.Kind!=PartKind.Pipe)continue;
                var delta=new Vector3(world.X-inst.Placement.Origin.X,world.Y-inst.Placement.Origin.Y,world.Z-inst.Placement.Origin.Z);
                double x=delta.Dot(inst.Placement.AxisX),y=delta.Dot(inst.Placement.AxisY),z=delta.Dot(inst.Placement.AxisX.Cross(inst.Placement.AxisY));
                double start=MemberEndCuts.HasCuts(part)?MemberEndCuts.Z(part,true,x,y):0;
                double end=MemberEndCuts.HasCuts(part)?MemberEndCuts.Z(part,false,x,y):part.Pipe.Length;
                if(z>=start-1e-6&&z<=end+1e-6&&Math.Abs(Math.Sqrt(x*x+y*y)-part.Pipe.OuterDiameter/2)<1e-5)return true;
            }
            return false;
        }
        public static bool TryLocalFrame(ViewAnchor anchor,IList<ParametricProjection.Curve2> curves,out Point2 origin,out Point2 tangent)
        {
            origin=ViewAnnotations.ResolveAnchor(anchor,curves,null,1,out _);tangent=null;
            if(origin==null||anchor==null)return false;
            var c=curves.FirstOrDefault(x=>x.InstanceId==anchor.InstanceId&&x.SourceKey==anchor.SourceKey&&
                anchor.Param>=Math.Min(x.SourceFrom,x.SourceTo)-1e-8&&anchor.Param<=Math.Max(x.SourceFrom,x.SourceTo)+1e-8);
            if(c==null)return false;
            double sign=Math.Sign(c.SourceTo-c.SourceFrom),dx,dy;
            if(c.Circular)
            {
                double t=(anchor.Param-c.SourceFrom)/(c.SourceTo-c.SourceFrom),a=c.Start+c.Sweep*t;
                dx=-Math.Sin(a)*sign*Math.Sign(c.Sweep);dy=Math.Cos(a)*sign*Math.Sign(c.Sweep);
            }
            else{dx=(c.X1-c.X0)*sign;dy=(c.Y1-c.Y0)*sign;}
            double length=Math.Sqrt(dx*dx+dy*dy);if(length<1e-9)return false;
            tangent=new Point2(dx/length,dy/length);return true;
        }
        // Resolve the intersection of two straight supporting edges (or their extensions).
        // The semantic anchors identify edges, not a fixed world-space corner.
        public static bool TryCorner(ViewAnchor first,ViewAnchor second,IList<ParametricProjection.Curve2> curves,
            out Point2 root,out Point2 u,out Point2 v,bool allowExtension=false)
        {
            root=null;u=null;v=null;
            if(first==null||second==null||(first.InstanceId==second.InstanceId&&first.SourceKey==second.SourceKey))return false;
            var a=curves.Where(c=>c.InstanceId==first.InstanceId&&c.SourceKey==first.SourceKey&&!c.Circular).ToList();
            var b=curves.Where(c=>c.InstanceId==second.InstanceId&&c.SourceKey==second.SourceKey&&!c.Circular).ToList();
            if(a.Count==0||b.Count==0||!TryLocalFrame(first,a,out var p,out u)||!TryLocalFrame(second,b,out var q,out v))return false;
            double det=u.X*v.Y-u.Y*v.X;
            if(Math.Abs(det)<1e-6)return false;
            double t=((q.X-p.X)*v.Y-(q.Y-p.Y)*v.X)/det;
            root=new Point2(p.X+t*u.X,p.Y+t*u.Y);
            return allowExtension||(OnEdge(root,a)&&OnEdge(root,b));
        }
        static bool OnEdge(Point2 p,IEnumerable<ParametricProjection.Curve2> edges)
            =>edges.Any(c=>ViewLineOverrides.DistanceToCurve(c,p.X,p.Y,out _,out _,out _)<=1e-5);
        // For an extended corner, a toe must be on a real, collinear edge segment,
        // with a positive length of actual edge between the virtual root and toe.
        // This also bounds any extension to less than the leg length.
        static bool HasSupportedToe(Point2 root,Point2 direction,int sign,double leg,IEnumerable<ParametricProjection.Curve2> edges)
        {
            const double tol=1e-5;
            double ux=direction.X*sign,uy=direction.Y*sign;
            foreach(var edge in edges)
            {
                double ax=edge.X0-root.X,ay=edge.Y0-root.Y,bx=edge.X1-root.X,by=edge.Y1-root.Y;
                if(Math.Abs(ax*uy-ay*ux)>tol||Math.Abs(bx*uy-by*ux)>tol)continue;
                double a=ax*ux+ay*uy,b=bx*ux+by*uy;
                double lo=Math.Min(a,b),hi=Math.Max(a,b);
                if(leg>=lo-tol&&leg<=hi+tol&&leg-Math.Max(0,lo)>tol)return true;
            }
            return false;
        }
        // Schematic cross-section of a weld on the open side of an untrimmed tee.
        // e = straight chord between toes; g = outward projection from the
        // inclined plate face to the base toe. Flat face is a drawing simplification.
        // Three semantic edges define the actual gap; never cut the parent parts.
        static bool TryTee(ViewWeldOverlay w,IList<ParametricProjection.Curve2> curves,out WeldCutPatch patch)
        {
            patch=null;
            if(!TryCorner(w.SectionAnchor,w.SecondSectionAnchor,curves,out var virtualRoot,out var u,out var v,true)||
               !TryCorner(w.SecondSectionAnchor,w.EndSectionAnchor,curves,out var end,out _,out _)||
               !TryCorner(w.SectionAnchor,w.EndSectionAnchor,curves,out var heel,out _,out _))return false;
            double ux=u.X*w.SectionAlongSign,uy=u.Y*w.SectionAlongSign;
            double vx=v.X*w.SecondSectionAlongSign,vy=v.Y*w.SecondSectionAlongSign;
            double sine=Math.Abs(ux*vy-uy*vx),cos=ux*vx+uy*vy;
            // This profile fills the open wedge on the obtuse side of the untrimmed plate.
            if(sine<1e-6||cos>=-1e-6)return false;
            double d=w.TeeProjectionMm/sine;
            double rad=w.TeeWidthMm*w.TeeWidthMm-w.TeeProjectionMm*w.TeeProjectionMm;
            if(rad<=0)return false;
            double h=d*cos+Math.Sqrt(rad);
            double endAlong=(end.X-virtualRoot.X)*vx+(end.Y-virtualRoot.Y)*vy;
            double heelAlong=(heel.X-virtualRoot.X)*ux+(heel.Y-virtualRoot.Y)*uy;
            if(endAlong<=1e-5||heelAlong>=-1e-5||h<=endAlong+1e-5)return false;
            var baseToe=new Point2(virtualRoot.X+ux*d,virtualRoot.Y+uy*d);
            var sideToe=new Point2(virtualRoot.X+vx*h,virtualRoot.Y+vy*h);
            var baseEdges=curves.Where(c=>!c.Circular&&c.InstanceId==w.SectionAnchor.InstanceId&&c.SourceKey==w.SectionAnchor.SourceKey);
            var sideEdges=curves.Where(c=>!c.Circular&&c.InstanceId==w.SecondSectionAnchor.InstanceId&&c.SourceKey==w.SecondSectionAnchor.SourceKey);
            if(!HasSupportedToe(virtualRoot,u,w.SectionAlongSign,d,baseEdges)||
               !HasSupportedToe(virtualRoot,v,w.SecondSectionAlongSign,h,sideEdges))return false;
            // The end corner is the concave vertex, so the existing fan triangulator
            // draws both the gap and the outside metal without overlapping the plate.
            patch=new WeldCutPatch{WeldId=w.Id,Points=new List<Point2>{end,heel,baseToe,sideToe}};
            return true;
        }
        static double PlateThickness(AssemblyMark mark,Guid instanceId)
        {
            var instance=mark?.Instances.FirstOrDefault(i=>i.Id==instanceId);
            var p=instance==null?null:mark.Parts.FirstOrDefault(x=>x.Id==instance.PartId);
            if(p==null)return 0;
            return p.Kind==PartKind.RectangularPlate?p.Plate.Thickness:p.Kind==PartKind.PolygonPlate?p.PolygonPlate.Thickness:0;
        }
        // Table 10 geometry: e is measured normal to the support, g normal to
        // the inclined face. Use a straight schematic outer face, not a strength model.
        public static bool TryConstructiveT1(ViewWeldOverlay w,IList<ParametricProjection.Curve2> curves,AssemblyMark mark,
            out GostT1Dimensions dimensions,out WeldCutPatch patch)
        {
            dimensions=null;patch=null;
            if(w==null||w.SectionAnchor==null||w.SecondSectionAnchor==null||w.EndSectionAnchor==null||
                w.SectionAnchor.InstanceId==w.SecondSectionAnchor.InstanceId)return false;
            double thickness=PlateThickness(mark,w.SecondSectionAnchor.InstanceId);
            double baseThickness=PlateThickness(mark,w.SectionAnchor.InstanceId);
            if(thickness<=0||baseThickness<=0)return false;
            if(!TryCorner(w.SectionAnchor,w.SecondSectionAnchor,curves,out var root,out var u,out var v,true)||
               !TryCorner(w.SecondSectionAnchor,w.EndSectionAnchor,curves,out var end,out _,out var endDirection))return false;
            double ux=u.X*w.SectionAlongSign,uy=u.Y*w.SectionAlongSign;
            double vx=v.X*w.SecondSectionAlongSign,vy=v.Y*w.SecondSectionAlongSign;
            double sine=Math.Abs(ux*vy-uy*vx),cos=ux*vx+uy*vy;
            if(sine<1e-6||cos>=-1e-6||Math.Abs(vx*endDirection.X+vy*endDirection.Y)>1e-5)return false;
            double beta=Math.Acos(Math.Max(-1,Math.Min(1,cos)))*180/Math.PI;
            double nx=-uy,ny=ux;if(nx*vx+ny*vy<0){nx=-nx;ny=-ny;}
            // Opposite end corner is one physical thickness away, toward the plate interior.
            double sign=ux*endDirection.X+uy*endDirection.Y<0?1:-1;
            var heel=new Point2(end.X+sign*endDirection.X*thickness,end.Y+sign*endDirection.Y*thickness);
            var endEdges=curves.Where(c=>!c.Circular&&c.InstanceId==w.EndSectionAnchor.InstanceId&&c.SourceKey==w.EndSectionAnchor.SourceKey);
            if(!OnEdge(heel,endEdges))return false;
            double gap=(heel.X-root.X)*nx+(heel.Y-root.Y)*ny;
            if(!GostT1.TryGet(thickness,baseThickness,beta,gap,out dimensions))return false;
            var heelOnBase=new Point2(heel.X-nx*gap,heel.Y-ny*gap);
            var baseEdges=curves.Where(c=>!c.Circular&&c.InstanceId==w.SectionAnchor.InstanceId&&c.SourceKey==w.SectionAnchor.SourceKey);
            var sideEdges=curves.Where(c=>!c.Circular&&c.InstanceId==w.SecondSectionAnchor.InstanceId&&c.SourceKey==w.SecondSectionAnchor.SourceKey);
            double endAlong=(end.X-root.X)*vx+(end.Y-root.Y)*vy;
            double heelAlong=(heelOnBase.X-root.X)*ux+(heelOnBase.Y-root.Y)*uy;
            double d=dimensions.GNominal/sine,h=dimensions.EMax/sine;
            if(endAlong<=1e-5||heelAlong>=-1e-5||h<=endAlong+1e-5||
               !OnEdge(heelOnBase,baseEdges)||
               !HasSupportedToe(root,u,w.SectionAlongSign,d,baseEdges)||
               !HasSupportedToe(root,v,w.SecondSectionAlongSign,h,sideEdges))return false;
            var baseToe=new Point2(root.X+ux*d,root.Y+uy*d);
            var sideToe=new Point2(root.X+vx*h,root.Y+vy*h);
            var points=new List<Point2>{end,heel};
            if(gap>1e-5)points.Add(heelOnBase);
            points.Add(baseToe);points.Add(sideToe);
            patch=new WeldCutPatch{WeldId=w.Id,Points=points};
            return true;
        }
        public static List<WeldCutPatch> BuildLocal(IList<ParametricProjection.Curve2> curves,IEnumerable<ViewWeldOverlay> welds,out int unmatched,AssemblyMark mark=null,IEnumerable<Guid> omittedInstances=null)
        {
            var result=new List<WeldCutPatch>();unmatched=0;
            var list=(welds??Enumerable.Empty<ViewWeldOverlay>()).ToList();
            var lifecycle=new AnnotationLifecycle(mark,list,omittedInstances);
            foreach(var w in list)
            {
                if(!w.SectionOnly)continue;ViewWelds.Validate(w);
                var state=lifecycle.Weld(w);
                if(state!=AnnotationReferenceState.Active){if(state==AnnotationReferenceState.Lost)unmatched++;continue;}
                if(w.TeeAutomaticT1)
                {
                    if(TryConstructiveT1(w,curves,mark,out _,out var autoPatch))result.Add(autoPatch);else unmatched++;
                    continue;
                }
                if(w.EndSectionAnchor!=null)
                {
                    if(TryTee(w,curves,out var tee))result.Add(tee);else unmatched++;
                    continue;
                }
                if(w.SecondSectionAnchor!=null)
                {
                    if(!TryCorner(w.SectionAnchor,w.SecondSectionAnchor,curves,out var corner,out var a,out var b,w.AllowCornerExtension)){unmatched++;continue;}
                    var pa=new Point2(corner.X+a.X*w.SectionAlongSign*w.LegMm,corner.Y+a.Y*w.SectionAlongSign*w.LegMm);
                    var pb=new Point2(corner.X+b.X*w.SecondSectionAlongSign*w.LegMm,corner.Y+b.Y*w.SecondSectionAlongSign*w.LegMm);
                    var ea=curves.Where(c=>!c.Circular&&c.InstanceId==w.SectionAnchor.InstanceId&&c.SourceKey==w.SectionAnchor.SourceKey);
                    var eb=curves.Where(c=>!c.Circular&&c.InstanceId==w.SecondSectionAnchor.InstanceId&&c.SourceKey==w.SecondSectionAnchor.SourceKey);
                    bool fits=w.AllowCornerExtension
                        ?HasSupportedToe(corner,a,w.SectionAlongSign,w.LegMm,ea)&&HasSupportedToe(corner,b,w.SecondSectionAlongSign,w.LegMm,eb)
                        :OnEdge(pa,ea)&&OnEdge(pb,eb);
                    if(!fits){unmatched++;continue;}
                    result.Add(new WeldCutPatch{WeldId=w.Id,Root=corner,Points=new List<Point2>{corner,pa,pb}});
                    continue;
                }
                if(!TryLocalFrame(w.SectionAnchor,curves,out var root,out var direction)){unmatched++;continue;}
                double tx=direction.X*w.SectionAlongSign,ty=direction.Y*w.SectionAlongSign,nx=-ty,ny=tx;
                var p=new Point2(root.X+nx*w.OffsetMm,root.Y+ny*w.OffsetMm);
                foreach(var side in w.Side==ViewWeldSide.Both?new[]{-1,1}:new[]{(int)w.Side})
                    result.Add(new WeldCutPatch{WeldId=w.Id,Root=p,Points=new List<Point2>{p,new Point2(p.X+tx*w.LegMm,p.Y+ty*w.LegMm),new Point2(p.X+nx*side*w.LegMm,p.Y+ny*side*w.LegMm)}});
            }
            return result;
        }
        public static List<WeldCutPatch> Display(IEnumerable<WeldCutPatch> physical,IEnumerable<ViewWeldOverlay> welds,double scale,double nodeMinimumPaperMm=0)
        {
            var settings=(welds??Enumerable.Empty<ViewWeldOverlay>()).GroupBy(w=>w.Id).ToDictionary(g=>g.Key,g=>g.First());
            var result=new List<WeldCutPatch>();
            foreach(var patch in physical??Enumerable.Empty<WeldCutPatch>())
            {
                double paper=settings.TryGetValue(patch.WeldId,out var weld)?weld.MinimumSectionSizePaperMm??nodeMinimumPaperMm:nodeMinimumPaperMm;
                // This option is for triangular leg symbols, not four-vertex T1
                // profiles. Physical patches and all their validations stay intact.
                if(paper<=0||patch.Root==null||patch.Points.Count!=3){result.Add(patch);continue;}
                double leg=patch.Points.Select(p=>Math.Sqrt((p.X-patch.Root.X)*(p.X-patch.Root.X)+(p.Y-patch.Root.Y)*(p.Y-patch.Root.Y))).Where(d=>d>1e-7).DefaultIfEmpty(0).Min();
                if(leg<=0){result.Add(patch);continue;}
                double factor=Math.Max(1,paper*scale/leg);
                result.Add(new WeldCutPatch{WeldId=patch.WeldId,Root=new Point2(patch.Root.X,patch.Root.Y),
                    Points=patch.Points.Select(p=>new Point2(patch.Root.X+(p.X-patch.Root.X)*factor,patch.Root.Y+(p.Y-patch.Root.Y)*factor)).ToList()});
            }
            return result;
        }
        public static double Distance(WeldCutPatch patch,double x,double y)
        {
            if(patch?.Points==null||patch.Points.Count<3)return double.PositiveInfinity;
            bool inside=false;double nearest=double.PositiveInfinity;
            for(int i=0;i<patch.Points.Count;i++)
            {
                var a=patch.Points[i];var b=patch.Points[(i+1)%patch.Points.Count];
                if((a.Y>y)!=(b.Y>y)&&x<(b.X-a.X)*(y-a.Y)/(b.Y-a.Y)+a.X)inside=!inside;
                nearest=Math.Min(nearest,ViewLineOverrides.DistanceToCurve(new ParametricProjection.Curve2{X0=a.X,Y0=a.Y,X1=b.X,Y1=b.Y},x,y,out _,out _,out _));
            }
            return inside||nearest<=1e-9?0:nearest;
        }
        static List<Point2> SlicePrism(List<Vector3> points)
        {
            var hits=new List<Point2>();
            Action<Vector3> add=p=>{
                var q=new Point2(p.X,p.Y);
                if(!hits.Any(h=>(h.X-q.X)*(h.X-q.X)+(h.Y-q.Y)*(h.Y-q.Y)<1e-12))hits.Add(q);
            };
            var edges=new[]{new[]{0,1},new[]{1,2},new[]{2,0},new[]{3,4},new[]{4,5},new[]{5,3},new[]{0,3},new[]{1,4},new[]{2,5}};
            foreach(var e in edges)
            {
                var a=points[e[0]];var b=points[e[1]];
                if(Math.Abs(a.Z)<1e-7)add(a);
                if(a.Z*b.Z<0)
                {
                    double t=a.Z/(a.Z-b.Z);
                    add(new Vector3(a.X+(b.X-a.X)*t,a.Y+(b.Y-a.Y)*t,0));
                }
            }
            if(hits.Count<3)return hits;
            double cx=hits.Average(p=>p.X),cy=hits.Average(p=>p.Y);
            hits=hits.OrderBy(p=>Math.Atan2(p.Y-cy,p.X-cx)).ToList();
            return hits;
        }

        // A longitudinal seam viewed along its axis has no projected root
        // line. Show its visible end profile, not a zero-length weld symbol.
        public static IEnumerable<WeldCutPatch> ModelEndView(List<ModelWeldSegment> path,RigidPlacement frame,ViewWeldOverlay weld,
            Func<Vector3,Vector3,List<Tuple<double,double,bool>>> visibility=null,bool section=false)
        {
            var mode=ViewWelds.Visibility(weld);
            if(mode==ModelWeldVisibility.Suppressed||mode==ModelWeldVisibility.Hidden)yield break;
            var normal=frame.AxisX.Cross(frame.AxisY);
            var candidates=new List<Tuple<double,WeldCutPatch>>();
            foreach(var s in path)
            {
                // A chord seen edge-on is not the end profile of a curved seam.
                if(s.FaceKey==ModelWelds.PipeFitFaceKey||ModelWelds.IsPipeEndFace(s.FaceKey))continue;
                var d=new Vector3(s.B.X-s.A.X,s.B.Y-s.A.Y,s.B.Z-s.A.Z);
                double length=Math.Sqrt(d.Dot(d));if(length<1e-7)continue;
                if(Math.Abs(d.Dot(frame.AxisX))>1e-7*length||Math.Abs(d.Dot(frame.AxisY))>1e-7*length)continue;
                double Depth(Vector3 p)=>new Vector3(p.X-frame.Origin.X,p.Y-frame.Origin.Y,p.Z-frame.Origin.Z).Dot(normal);
                bool atA=Depth(s.A)>Depth(s.B);
                var end=atA?s.A:s.B;
                if(section&&Depth(end)>1e-7)continue;
                Vector3 Toe(Vector3 u)=>new Vector3(end.X+weld.LegMm*u.X,end.Y+weld.LegMm*u.Y,end.Z+weld.LegMm*u.Z);
                var a=Toe((atA?s.AlongPlateA:s.AlongPlateB)??s.AlongPlate);var b=Toe(s.AlongPart);
                var center=new Vector3((end.X+a.X+b.X)/3,(end.Y+a.Y+b.Y)/3,(end.Z+a.Z+b.Z)/3);
                var probe=new Vector3(center.X+.01*frame.AxisX.X,center.Y+.01*frame.AxisX.Y,center.Z+.01*frame.AxisX.Z);
                if(mode!=ModelWeldVisibility.Visible&&visibility!=null&&!visibility(center,probe).Any(r=>!r.Item3))continue;
                Point2 InView(Vector3 p)
                {
                    var v=new Vector3(p.X-frame.Origin.X,p.Y-frame.Origin.Y,p.Z-frame.Origin.Z);
                    return new Point2(v.Dot(frame.AxisX),v.Dot(frame.AxisY));
                }
                var root=InView(end);var u2=InView(a);var v2=InView(b);
                if(Math.Abs((u2.X-root.X)*(v2.Y-root.Y)-(u2.Y-root.Y)*(v2.X-root.X))<1e-8)continue;
                candidates.Add(Tuple.Create(Depth(end),new WeldCutPatch{WeldId=weld.Id,Root=root,Points=new List<Point2>{root,u2,v2}}));
            }
            var seen=new HashSet<string>();
            foreach(var c in candidates.OrderByDescending(x=>x.Item1))
            {
                var key=string.Join(";",c.Item2.Points.Select(p=>Math.Round(p.X,5).ToString("R",System.Globalization.CultureInfo.InvariantCulture)+":"+Math.Round(p.Y,5).ToString("R",System.Globalization.CultureInfo.InvariantCulture)).OrderBy(x=>x));
                if(seen.Add(key))yield return c.Item2;
            }
        }

        // With a curved inclined seam, a section may cross its root and
        // toes in different facets. Follow the contiguous path on each
        // side of the root so the drawn profile does not depend on facet size.
        static Point2 InclinedToeAtSection(List<ModelWeldSegment> path,int index,double rootFraction,
            bool onPipe,double leg,Func<Vector3,Vector3> inView)
        {
            const double tolerance=1e-7;
            double AtStation(ModelWeldSegment s,double t)=>s.SourceFrom.Value+
                (s.SourceTo.Value-s.SourceFrom.Value)*t;
            Vector3 Toe(Vector3 root,Vector3 dir)=>inView(new Vector3(
                root.X+dir.X*leg,root.Y+dir.Y*leg,root.Z+dir.Z*leg));
            bool Connected(ModelWeldSegment first,ModelWeldSegment next)
            {
                var a=first.B;var b=next.A;
                return Math.Abs(a.X-b.X)<=tolerance&&Math.Abs(a.Y-b.Y)<=tolerance&&
                    Math.Abs(a.Z-b.Z)<=tolerance&&!first.ObstacleEnd&&!next.ObstacleStart;
            }

            double target=AtStation(path[index],rootFraction),best=double.PositiveInfinity;
            Point2 result=null;
            void Check(int i,double shift=0)
            {
                var s=path[i];
                var a=Toe(s.A,onPipe?s.AlongPartA:s.AlongPlateA);
                var b=Toe(s.B,onPipe?s.AlongPartB:s.AlongPlateB);
                if(Math.Abs(a.Z-b.Z)<=tolerance||Math.Min(a.Z,b.Z)>tolerance||Math.Max(a.Z,b.Z)<-tolerance)return;
                double t=Math.Max(0,Math.Min(1,a.Z/(a.Z-b.Z)));
                double error=Math.Abs(AtStation(s,t)+shift-target);
                if(error<best)
                {
                    best=error;
                    result=new Point2(a.X+t*(b.X-a.X),a.Y+t*(b.Y-a.Y));
                }
            }
            Check(index);
            for(int i=index-1;i>=0&&Connected(path[i],path[i+1])&&target-path[i].SourceTo.Value<=best;i--)
                Check(i);
            for(int i=index+1;i<path.Count&&Connected(path[i-1],path[i])&&path[i].SourceFrom.Value-target<=best;i++)
                Check(i);
            if(ModelWelds.IsPipeEndFace(path[index].FaceKey))
            {
                int first=index,last=index;
                while(first>0&&path[first-1].FaceKey==path[index].FaceKey)first--;
                while(last+1<path.Count&&path[last+1].FaceKey==path[index].FaceKey)last++;
                if(first<last&&Connected(path[last],path[first]))
                {
                    double period=path[last].SourceTo.Value-path[first].SourceFrom.Value;
                    // A toe can cross the angular origin of an unbroken rim.
                    for(int i=last;i>index&&target-(path[i].SourceTo.Value-period)<=best;i--)
                    {
                        if(i<last&&!Connected(path[i],path[i+1]))break;
                        Check(i,-period);
                    }
                    for(int i=first;i<index&&path[i].SourceFrom.Value+period-target<=best;i++)
                    {
                        if(i>first&&!Connected(path[i-1],path[i]))break;
                        Check(i,period);
                    }
                }
            }
            return result;
        }

        public static IEnumerable<WeldCutPatch> ModelSection(List<ModelWeldSegment> path,RigidPlacement frame,ViewWeldOverlay weld)
        {
            var normal=frame.AxisX.Cross(frame.AxisY);
            Vector3 InView(Vector3 p)
            {
                var d=new Vector3(p.X-frame.Origin.X,p.Y-frame.Origin.Y,p.Z-frame.Origin.Z);
                return new Vector3(d.Dot(frame.AxisX),d.Dot(frame.AxisY),d.Dot(normal));
            }
            var fittedProfiles=new List<WeldCutPatch>();
            for(int index=0;index<path.Count;index++)
            {
                var s=path[index];
                var a=InView(s.A);var b=InView(s.B);
                if(Math.Abs(a.Z-b.Z)<1e-7||Math.Min(a.Z,b.Z)>1e-7||Math.Max(a.Z,b.Z)<-1e-7)continue;
                double t=Math.Max(0,Math.Min(1,a.Z/(a.Z-b.Z)));
                var root=new Point2(a.X+t*(b.X-a.X),a.Y+t*(b.Y-a.Y));
                List<Point2> hits=null;
                if(s.AlongPartA!=null)
                {
                    var plateToe=InclinedToeAtSection(path,index,t,false,weld.LegMm,InView);
                    var pipeToe=InclinedToeAtSection(path,index,t,true,weld.LegMm,InView);
                    if(plateToe!=null&&pipeToe!=null&&Math.Abs((plateToe.X-root.X)*(pipeToe.Y-root.Y)-
                        (plateToe.Y-root.Y)*(pipeToe.X-root.X))>1e-8)
                        hits=new List<Point2>{root,plateToe,pipeToe};
                }
                if(hits==null)
                {
                    var points=new List<Vector3>();
                    for(int i=0;i<2;i++)
                    {
                        var end=i==0?s.A:s.B;
                        var across=(i==0?s.AlongPlateA:s.AlongPlateB)??s.AlongPlate;
                        var along=(i==0?s.AlongPartA:s.AlongPartB)??s.AlongPart;
                        points.Add(InView(end));
                        foreach(var dir in new[]{across,along})points.Add(InView(new Vector3(
                            end.X+weld.LegMm*dir.X,end.Y+weld.LegMm*dir.Y,end.Z+weld.LegMm*dir.Z)));
                    }
                    hits=SlicePrism(points);
                    if(hits.Count<3)continue;
                }
                // Adjacent segments can be cut at their common radial station.
                var patch=new WeldCutPatch{WeldId=weld.Id,Root=root,Points=hits};
                if(s.FaceKey==ModelWelds.PipeFitFaceKey||ModelWelds.IsPipeEndFace(s.FaceKey))
                {
                    if(fittedProfiles.Any(p=>PolygonChecks.Distance(p.Root,root)<1e-6&&
                        p.Points.Count==hits.Count&&hits.All(h=>p.Points.Any(q=>PolygonChecks.Distance(q,h)<1e-6))))
                        continue;
                    fittedProfiles.Add(patch);
                }
                yield return patch;
            }
        }

        public static List<WeldCutPatch> Build(AssemblyMark mark,RigidPlacement frame,IEnumerable<ViewWeldOverlay> welds)
        {
            var result=new List<WeldCutPatch>();frame.Validate();
            foreach(var w in (welds??Enumerable.Empty<ViewWeldOverlay>()).Where(w=>!w.SectionOnly&&w.ShowInSections!=false)
                .GroupBy(w=>new{Id=w.ConnectionId==Guid.Empty?w.Id:w.ConnectionId,w.InstanceId,w.SourceKey,w.From,w.To}).Select(g=>g.First()))
            {
                if(w.StartBoundary!=null||w.EndBoundary!=null||w.SectionOnly||w.ShowInSections==false||!TryEdge(w.SourceKey,out var edge))continue;
                var inst=mark.Instances.FirstOrDefault(i=>i.Id==w.InstanceId&&ArrayExclusions.IsActive(mark,i.Id));
                var part=inst==null?null:mark.Parts.FirstOrDefault(p=>p.Id==inst.PartId);
                if(part?.Kind!=PartKind.CurvedPlate)continue;
                ViewWelds.Validate(w);
                var shape=part.CurvedPlate;
                double angle=edge==0?0:shape.AngleRadians,sign=edge==0?-1:1;
                double ux=Math.Cos(angle),uy=Math.Sin(angle),tx=-uy*sign,ty=ux*sign;
                double r=shape.InnerRadius,k=w.LegMm;
                var section=new[]{new Point2(r*ux,r*uy),new Point2((r+k)*ux,(r+k)*uy),new Point2(r*ux+tx*k,r*uy+ty*k)};
                var points=new List<Vector3>();
                foreach(double t in new[]{w.From,w.To})
                    foreach(var p in section)
                    {
                        var world=inst.Placement.ToWorld(new Vector3(p.X,p.Y,t*shape.Length));
                        var d=new Vector3(world.X-frame.Origin.X,world.Y-frame.Origin.Y,world.Z-frame.Origin.Z);
                        points.Add(new Vector3(d.Dot(frame.AxisX),d.Dot(frame.AxisY),d.Dot(frame.AxisX.Cross(frame.AxisY))));
                    }
                // A tangent end face is not a material section.
                if(points.Min(p=>p.Z)>=-1e-7||points.Max(p=>p.Z)<=1e-7)continue;
                double fraction=Math.Abs(points[0].Z-points[3].Z)>1e-9?points[0].Z/(points[0].Z-points[3].Z):.5;
                if(fraction<-1e-7||fraction>1+1e-7)continue;
                double axial=(w.From+(w.To-w.From)*fraction)*shape.Length;
                var root=inst.Placement.ToWorld(new Vector3(r*ux,r*uy,axial));
                if(!PipeContact(mark,root))continue;
                var hits=SlicePrism(points);
                if(hits.Count<3)continue;
                var rd=new Vector3(root.X-frame.Origin.X,root.Y-frame.Origin.Y,root.Z-frame.Origin.Z);
                result.Add(new WeldCutPatch{WeldId=w.Id,Root=new Point2(rd.Dot(frame.AxisX),rd.Dot(frame.AxisY)),Points=hits});
            }
            return result;
        }
    }
}
