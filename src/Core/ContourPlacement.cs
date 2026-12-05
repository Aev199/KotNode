using System;
using System.Collections.Generic;
using System.Linq;
namespace KotNode.Core
{
    // Exterior coordinates store paper gaps; interior coordinates store fractions.
    public sealed class ContourPlacement
    {
        public int XMode { get; set; }
        public int YMode { get; set; }
        public double XValue { get; set; }
        public double YValue { get; set; }
        public double[] LastBounds { get; set; }
        public double LastScale { get; set; }
        public ContourPlacement Rebase(Point2 point)=>LastBounds==null?null:Capture(LastBounds,point,LastScale);
        public void Validate()
        {
            Guard.Require(XMode>=-1&&XMode<=2&&YMode>=-1&&YMode<=2&&Guard.Finite(XValue)&&Guard.Finite(YValue)&&
                (XMode!=0||XValue>=0&&XValue<=1)&&(YMode!=0||YValue>=0&&YValue<=1)&&
                (LastBounds==null||LastBounds.Length==4&&LastBounds.All(Guard.Finite)&&LastBounds[0]<=LastBounds[2]&&LastBounds[1]<=LastBounds[3]&&Guard.Positive(LastScale)),"Повреждена привязка положения к контуру.");
        }
        static void CaptureAxis(double p,double lo,double hi,double scale,out int mode,out double value)
        {
            if(p<lo){mode=-1;value=(p-lo)/scale;}
            else if(p>hi){mode=1;value=(p-hi)/scale;}
            else if(hi-lo>1e-8){mode=0;value=(p-lo)/(hi-lo);}
            else{mode=2;value=(p-lo)/scale;}
        }
        public static ContourPlacement Capture(double[] box,Point2 p,double scale)
        {
            CaptureAxis(p.X,box[0],box[2],scale,out var xm,out var xv);
            CaptureAxis(p.Y,box[1],box[3],scale,out var ym,out var yv);
            return new ContourPlacement{XMode=xm,XValue=xv,YMode=ym,YValue=yv,LastBounds=(double[])box.Clone(),LastScale=scale};
        }
        static double Axis(int mode,double value,double lo,double hi,double scale)=>mode==0?lo+(hi-lo)*value:(mode==1?hi:lo)+value*scale;
        public Point2 Resolve(double[] box,double scale)
        {
            LastBounds=(double[])box.Clone();LastScale=scale;
            return new Point2(Axis(XMode,XValue,box[0],box[2],scale),Axis(YMode,YValue,box[1],box[3],scale));
        }
        public static double[] Bounds(IEnumerable<ParametricProjection.Curve2> curves,IEnumerable<Guid> instances)
        {
            var ids=new HashSet<Guid>(instances.Where(id=>id!=Guid.Empty));var points=new List<Point2>();
            foreach(var c in curves.Where(c=>ids.Contains(c.InstanceId)&&!(c.SourceKey??"").StartsWith("model-weld:",StringComparison.Ordinal)))
            {
                points.Add(c.At(0));points.Add(c.At(1));
                if(c.Circular)for(int i=0;i<4;i++)
                {
                    double a=i*Math.PI/2,delta=(a-c.Start)%(2*Math.PI);if(delta<0)delta+=2*Math.PI;
                    if(delta<=c.Sweep+1e-9)points.Add(new Point2(c.X0+c.Radius*Math.Cos(a),c.Y0+c.Radius*Math.Sin(a)));
                }
            }
            return points.Count==0?null:new[]{points.Min(p=>p.X),points.Min(p=>p.Y),points.Max(p=>p.X),points.Max(p=>p.Y)};
        }
        static IEnumerable<Guid> Instances(ViewAnchor a,AssemblyMark mark,IEnumerable<ViewWeldOverlay> welds)
        {
            if(a==null)yield break;
            a=ArrayAnchors.Current(mark,WeldConnections.CurrentAnchor(mark,a));if(a==null)yield break;
            yield return a.InstanceId;
            if(a.Secondary!=null)foreach(var id in Instances(a.Secondary,mark,welds))yield return id;
            if(a.Kind==ViewAnchorKind.WeldMidpoint)foreach(var w in welds.Where(w=>w.Id==a.WeldId||w.GroupId==a.WeldId||w.ConnectionId==a.WeldId))yield return w.InstanceId;
        }
        public static void ApplyDimensions(List<ResolvedDimension> resolved,IEnumerable<ViewDimension> owners,
            IList<ParametricProjection.Curve2> curves,AssemblyMark mark,IEnumerable<ViewWeldOverlay> welds,double scale)
        {
            var dims=owners.ToList();var groups=resolved.GroupBy(rd=>{ArrayAnnotations.Find(dims,rd.Source.Id,out var owner);return owner??rd.Source;});
            foreach(var group in groups)
            {
                var owner=group.Key;if(owner.FixedPlacement)continue;
                var ids=group.SelectMany(rd=>ArrayAnnotations.Anchors(rd.Source)).SelectMany(a=>Instances(a,mark,welds)).ToList();
                if(owner.Chain!=null){var array=mark?.PlacementRules.FirstOrDefault(r=>r.Id==owner.Chain.ArrayRuleId);if(array!=null)ids.AddRange(ArrayAnchors.Cells(array));}
                var box=Bounds(curves,ids);if(box==null)continue;
                var first=group.First();if(owner.Layout==null)owner.Layout=Capture(box,first.LinePoint,scale);
                var placed=owner.Layout.Resolve(box,scale);
                foreach(var rd in group)
                {
                    var old=rd.LinePoint;
                    rd.LinePoint=owner.Chain==null?placed:owner.Kind==ViewDimensionKind.Horizontal?new Point2(old.X,placed.Y):new Point2(placed.X,old.Y);
                    var origin=rd.Center??new Point2((rd.A.X+rd.B.X)/2,(rd.A.Y+rd.B.Y)/2);
                    if(rd.Source.TextOffsetX.HasValue)
                    {
                        if(rd.Source.TextPlacement==null)rd.Source.TextPlacement=new Point2((origin.X+rd.Source.TextOffsetX.Value-old.X)/scale,(origin.Y+rd.Source.TextOffsetY.Value-old.Y)/scale);
                        rd.TextPoint=new Point2(rd.LinePoint.X+rd.Source.TextPlacement.X*scale,rd.LinePoint.Y+rd.Source.TextPlacement.Y*scale);
                    }
                }
            }
        }
        public static void ApplyLeaders(IEnumerable<ResolvedLeader> leaders,IList<ParametricProjection.Curve2> curves,AssemblyMark mark,IEnumerable<ViewWeldOverlay> welds,double scale)
        {
            foreach(var rd in leaders)
            {
                var leader=rd.Source;if(leader.FixedPlacement)continue;
                var box=Bounds(curves,ArrayAnnotations.LeaderTargets(leader,mark).SelectMany(a=>Instances(a,mark,welds)));if(box==null)continue;
                if(leader.Layout==null)leader.Layout=Capture(box,rd.Landing,scale);
                rd.Landing=leader.Layout.Resolve(box,scale);
            }
        }
    }
}
