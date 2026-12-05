using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace KotNode.Core
{
    public enum ViewAnchorKind { EdgePoint=0, CurveCenter=1, PartExtremum=2, WeldMidpoint=3, EdgeIntersection=4, EdgeMidline=5 }
    public sealed class ViewAnchor
    {
        public ViewAnchorKind Kind { get; set; }
        public Guid ArrayRuleId { get; set; }
        public ArrayAnchorRole ColumnRole { get; set; }
        public ArrayAnchorRole RowRole { get; set; }
        public int Column { get; set; }
        public int Row { get; set; }
        public Guid InstanceId { get; set; }
        public string SourceKey { get; set; }
        public double Param { get; set; }
        public int Axis { get; set; }
        public int Sign { get; set; }
        public Guid WeldId { get; set; }
        public Guid WeldConnectionRuleId { get; set; }
        public string WeldConnectionSlot { get; set; }
        public ViewAnchor Secondary { get; set; }
        public bool AllowExtension { get; set; }
    }
    public sealed class AnchorSnap
    {
        public ViewAnchor Anchor { get; set; }
        public Point2 Point { get; set; }
        public double Distance { get; set; }
        public string Label { get; set; }
    }
    public enum ViewDimensionKind { Horizontal=0, Vertical=1, Aligned=2, Diameter=3, Radius=4, Angular=5 }
    public sealed class ViewDimension
    {
        public Guid Id { get; set; }=Guid.NewGuid();
        public ViewDimensionKind Kind { get; set; }
        public ViewAnchor AnchorA { get; set; }
        public ViewAnchor AnchorB { get; set; }
        public ViewAnchor Vertex { get; set; }
        public bool AngularByLines { get; set; }
        public bool FixedPlacement { get; set; }
        public ContourPlacement Layout { get; set; }
        public Point2 TextPlacement { get; set; }
        public double OffsetX { get; set; }
        public double OffsetY { get; set; }
        public string TextOverride { get; set; }="";
        public ViewDimensionChain Chain { get; set; }
        public double? TextOffsetX { get; set; }
        public double? TextOffsetY { get; set; }
        public int Precision { get; set; }
    }
    public enum ViewLeaderKind { Position=0, Weld=1, Note=2 }
    public enum ArraySliceKind { All=0, Row=1, Column=2, Perimeter=3 }
    public sealed class ViewLeader
    {
        public bool FixedPlacement { get; set; }
        public ContourPlacement Layout { get; set; }
        public Guid Id { get; set; }=Guid.NewGuid();
        public ViewLeaderKind Kind { get; set; }
        public ViewAnchor Target { get; set; }
        public List<ViewAnchor> ExtraTargets { get; set; }=new List<ViewAnchor>();
        public Guid TargetArrayId { get; set; }
        public Guid TargetConnectionRuleId { get; set; }
        public ArraySliceKind TargetSliceKind { get; set; }
        public ArrayAnchorRole TargetSliceRole { get; set; }
        public int TargetSliceIndex { get; set; }
        public Point2 CombLanding { get; set; }
        public double LandingOffsetX { get; set; }
        public double LandingOffsetY { get; set; }
        public string CustomText { get; set; }="";
        public bool FullWeldLabel { get; set; }
        public bool HideWeldLeg { get; set; }
        public bool HasArrowOverride { get; set; }
        public string ArrowBlockHandle { get; set; }
        public string WeldDesignation { get; set; }="Т3-Рш";
        public string WeldStandard { get; set; }="ГОСТ 5264-80*";
    }
    public sealed class ViewAxisMark
    {
        public Guid Id { get; set; }=Guid.NewGuid();
        public ViewAnchor Center { get; set; }
        public ViewAnchor End { get; set; }
        public bool Horizontal { get; set; }=true;
        public bool Vertical { get; set; }=true;
        public double OverhangScale { get; set; }=2.5;
    }
    public sealed class ViewSectionCallout
    {
        public Guid Id { get; set; }=Guid.NewGuid();
        public Guid TargetViewId { get; set; }
        public string Label { get; set; }="1";
        public ViewAnchor Start { get; set; }
        public ViewAnchor End { get; set; }
        public int DirectionSign { get; set; }=1;
        public bool SingleArrow { get; set; }
        public double StartOffsetX { get; set; }
        public double StartOffsetY { get; set; }
        public double EndOffsetX { get; set; }
        public double EndOffsetY { get; set; }
    }
    public sealed class ResolvedSectionCallout
    {
        public ViewSectionCallout Source { get; set; }
        public Point2 AnchorStart { get; set; }
        public Point2 AnchorEnd { get; set; }
        public Point2 Start { get; set; }
        public Point2 End { get; set; }
        public Point2 ArrowTip { get; set; }
        public Point2 ArrowTail { get; set; }
        public Point2 StrokeA0 { get; set; }
        public Point2 StrokeA1 { get; set; }
        public Point2 StrokeB0 { get; set; }
        public Point2 StrokeB1 { get; set; }
        public CalloutGraphics Graphics { get; set; }=new CalloutGraphics();
    }
    public sealed class ResolvedDimension
    {
        public Point2 TextPoint { get; set; }
        public Point2 LineAStart { get; set; }
        public Point2 LineAEnd { get; set; }
        public Point2 LineBStart { get; set; }
        public Point2 LineBEnd { get; set; }
        public ViewDimension Source { get; set; }
        public Point2 A { get; set; }
        public Point2 B { get; set; }
        public Point2 Center { get; set; }
        public double Radius { get; set; }
        public Point2 LinePoint { get; set; }
    }
    public sealed class ResolvedLeader
    {
        public ViewLeader Source { get; set; }
        public Point2 Tip { get; set; }
        public List<Point2> Tips { get; set; }=new List<Point2>();
        public Point2 Landing { get; set; }
        public string Text { get; set; }
    }
    public sealed class AxisStroke
    {
        public double X0 { get; set; }
        public double Y0 { get; set; }
        public double X1 { get; set; }
        public double Y1 { get; set; }
    }
    public sealed class CalloutGraphics
    {
        public List<AxisStroke> ThickLines { get; set; }=new List<AxisStroke>();
        public List<AxisStroke> ThinLines { get; set; }=new List<AxisStroke>();
        public List<Tuple<Point2,Point2,Point2>> Arrows { get; set; }=new List<Tuple<Point2,Point2,Point2>>();
        public List<Tuple<Point2,double,string>> Labels { get; set; }=new List<Tuple<Point2,double,string>>();
    }
    public static class ViewAnnotations
    {
        const double E=1e-9;
        static double Dist(Point2 a,Point2 b)=>Math.Sqrt((a.X-b.X)*(a.X-b.X)+(a.Y-b.Y)*(a.Y-b.Y));
        public static void ValidateAnchor(ViewAnchor a)
        {
            if(a==null||!Enum.IsDefined(typeof(ViewAnchorKind),a.Kind))
                throw new InvalidDataException("Повреждён якорь оформления.");
            if(a.WeldConnectionRuleId!=Guid.Empty&&(!WeldConnections.ValidKey(a.WeldConnectionSlot)||a.WeldId==Guid.Empty))throw new InvalidDataException("Повреждена ссылка на сварное соединение.");
            if(a.ArrayRuleId!=Guid.Empty&&(!Enum.IsDefined(typeof(ArrayAnchorRole),a.ColumnRole)||!Enum.IsDefined(typeof(ArrayAnchorRole),a.RowRole)||a.Column<0||a.Row<0))
                throw new InvalidDataException("Неверная роль элемента массива.");
            if(a.Kind==ViewAnchorKind.EdgeIntersection||a.Kind==ViewAnchorKind.EdgeMidline)
            {
                if(a.Secondary==null||a.Secondary.Kind!=ViewAnchorKind.EdgePoint)throw new InvalidDataException("Неверная вторая кромка пересечения.");
                ValidateAnchor(a.Secondary);
                if(a.Kind==ViewAnchorKind.EdgeMidline&&(a.InstanceId!=a.Secondary.InstanceId||a.SourceKey==a.Secondary.SourceKey||a.Secondary.ArrayRuleId!=Guid.Empty))
                    throw new InvalidDataException("Ось детали требует двух различных кромок одного экземпляра.");
            }
            if(a.Kind==ViewAnchorKind.EdgePoint||a.Kind==ViewAnchorKind.CurveCenter||a.Kind==ViewAnchorKind.EdgeIntersection||a.Kind==ViewAnchorKind.EdgeMidline)
            {
                if(a.InstanceId==Guid.Empty||string.IsNullOrWhiteSpace(a.SourceKey)||!Guard.Finite(a.Param)||a.Param<-E||a.Param>1+E)
                    throw new InvalidDataException("Неверная ссылка якоря на кромку.");
            }
            else if(a.Kind==ViewAnchorKind.PartExtremum)
            {
                if(a.InstanceId==Guid.Empty||(a.Axis!=0&&a.Axis!=1)||(a.Sign!=-1&&a.Sign!=1))
                    throw new InvalidDataException("Неверная ссылка якоря на габарит детали.");
            }
            else if(a.Kind==ViewAnchorKind.WeldMidpoint)
            {
                if(a.WeldId==Guid.Empty)throw new InvalidDataException("Неверная ссылка якоря на сварной шов.");
            }
        }
        public static void ValidateDimension(ViewDimension d)
        {
            if(d==null||d.Id==Guid.Empty||!Enum.IsDefined(typeof(ViewDimensionKind),d.Kind)||
                !Guard.Finite(d.OffsetX)||!Guard.Finite(d.OffsetY)||d.Precision<0||d.Precision>4)
                throw new InvalidDataException("Повреждена запись ассоциативного размера.");
            if(d.TextOffsetX.HasValue!=d.TextOffsetY.HasValue||(d.TextOffsetX.HasValue&&(!Guard.Finite(d.TextOffsetX.Value)||!Guard.Finite(d.TextOffsetY.Value))))
                throw new InvalidDataException("Неверное ручное положение текста размера.");
            d.Layout?.Validate();
            if(d.TextPlacement!=null&&(!Guard.Finite(d.TextPlacement.X)||!Guard.Finite(d.TextPlacement.Y)))throw new InvalidDataException("Повреждено положение текста размера.");
            ValidateAnchor(d.AnchorA);
            if(d.Chain!=null){ArrayAnnotations.Validate(d);return;}
            if(d.Kind==ViewDimensionKind.Horizontal||d.Kind==ViewDimensionKind.Vertical||d.Kind==ViewDimensionKind.Aligned||d.Kind==ViewDimensionKind.Angular)
                ValidateAnchor(d.AnchorB);
            if(d.AngularByLines&&(d.Kind!=ViewDimensionKind.Angular||d.AnchorA.Kind!=ViewAnchorKind.EdgePoint||d.AnchorB?.Kind!=ViewAnchorKind.EdgePoint))
                throw new InvalidDataException("Угол по двум линиям требует двух привязок к кромкам.");
            if(d.Kind==ViewDimensionKind.Angular&&!d.AngularByLines)ValidateAnchor(d.Vertex);
        }
        public static void ValidateLeader(ViewLeader l)
        {
            if(l==null||l.Id==Guid.Empty||!Enum.IsDefined(typeof(ViewLeaderKind),l.Kind)||
                !Guard.Finite(l.LandingOffsetX)||!Guard.Finite(l.LandingOffsetY))
                throw new InvalidDataException("Повреждена запись ассоциативной выноски.");
            if(l.CombLanding!=null&&(!Guard.Finite(l.CombLanding.X)||!Guard.Finite(l.CombLanding.Y)))throw new InvalidDataException("Повреждено положение общей полки.");
            Guard.Require(Enum.IsDefined(typeof(ArraySliceKind),l.TargetSliceKind)&&
                Enum.IsDefined(typeof(ArrayAnchorRole),l.TargetSliceRole)&&l.TargetSliceIndex>=0,"Повреждена фильтрация гребёнки массива.");
            l.Layout?.Validate();
            ValidateAnchor(l.Target);
            if(l.TargetConnectionRuleId!=Guid.Empty&&(l.Kind!=ViewLeaderKind.Weld||l.Target.WeldConnectionRuleId!=l.TargetConnectionRuleId||l.TargetArrayId!=Guid.Empty))throw new InvalidDataException("Гребёнка соединений требует правила соединения и соответствующего шаблона привязки.");
            foreach(var target in l.ExtraTargets??new List<ViewAnchor>())ValidateAnchor(target);
        }
        public static bool TryLoopCenterAndRadius(IEnumerable<ParametricProjection.Curve2> curves,out Point2 center,out double radius)
        {
            center=null;radius=0;
            var list=curves.ToList();
            if(list.Count==0)return false;
            var circ=list.FirstOrDefault(c=>c.Circular&&c.Radius>E);
            if(circ!=null){center=new Point2(circ.X0,circ.Y0);radius=circ.Radius;return true;}
            var pts=list.SelectMany(c=>new[]{c.At(0),c.At(1)}).ToList();
            var unique=new List<Point2>();
            foreach(var p in pts)if(!unique.Any(q=>Dist(p,q)<1e-7))unique.Add(p);
            if(unique.Count<6)return false;
            // HLR splits facets at intersections. Their interior points lie on
            // chords, not the ideal circle: remove them before fitting the rim.
            var sorted=unique.OrderBy(p=>p.X).ThenBy(p=>p.Y).ToList();
            Func<Point2,Point2,Point2,double> cross=(p,q,t)=>(q.X-p.X)*(t.Y-p.Y)-(q.Y-p.Y)*(t.X-p.X);
            var lower=new List<Point2>();var upper=new List<Point2>();
            foreach(var p in sorted)
            {
                while(lower.Count>=2&&cross(lower[lower.Count-2],lower[lower.Count-1],p)<=1e-8)lower.RemoveAt(lower.Count-1);
                lower.Add(p);
            }
            for(int i=sorted.Count-1;i>=0;i--)
            {
                var p=sorted[i];
                while(upper.Count>=2&&cross(upper[upper.Count-2],upper[upper.Count-1],p)<=1e-8)upper.RemoveAt(upper.Count-1);
                upper.Add(p);
            }
            unique=lower.Take(lower.Count-1).Concat(upper.Take(upper.Count-1)).ToList();
            if(unique.Count<6)return false;
            var a=unique[0];var b=unique.OrderByDescending(p=>Dist(a,p)).First();
            var c=unique.OrderByDescending(p=>Math.Abs((b.X-a.X)*(p.Y-a.Y)-(b.Y-a.Y)*(p.X-a.X))).First();
            double bx=b.X-a.X,by=b.Y-a.Y,cx=c.X-a.X,cy=c.Y-a.Y;
            double det=2*(bx*cy-by*cx);
            if(Math.Abs(det)<1e-10)return false;
            double ux=((bx*bx+by*by)*cy-(cx*cx+cy*cy)*by)/det;
            double uy=(bx*(cx*cx+cy*cy)-cx*(bx*bx+by*by))/det;
            var candidate=new Point2(a.X+ux,a.Y+uy);double r=Dist(candidate,a);
            if(!Guard.Positive(r)||unique.Any(p=>Math.Abs(Dist(p,candidate)-r)>Math.Max(1e-6,r*1e-7)))return false;
            center=candidate;radius=r;return true;
        }
        public static Point2 ResolveAnchor(ViewAnchor anchor,IEnumerable<ParametricProjection.Curve2> rawCurves,IEnumerable<ViewWeldOverlay> welds,double scale,out double radius,IEnumerable<WeldCutPatch> sectionPatches=null,AssemblyMark mark=null,IEnumerable<Guid> omittedInstances=null)
        {
            radius=0;
            if(omittedInstances!=null&&new AnnotationLifecycle(mark,welds,omittedInstances).Anchor(anchor)==AnnotationReferenceState.Dormant)return null;
            if(anchor!=null&&anchor.WeldConnectionRuleId!=Guid.Empty&&WeldConnections.State(mark,anchor.WeldConnectionRuleId,anchor.WeldConnectionSlot)!=AnnotationReferenceState.Active)return null;
            anchor=WeldConnections.CurrentAnchor(mark,anchor);
            anchor=ArrayAnchors.Current(mark,anchor);
            if(anchor==null)return null;
            var curves=(rawCurves??Enumerable.Empty<ParametricProjection.Curve2>()).ToList();
            if(anchor.Kind==ViewAnchorKind.EdgeIntersection)return ViewIntersections.Resolve(anchor,curves,mark);
            if(anchor.Kind==ViewAnchorKind.EdgeMidline)return ViewMidlineAnchors.Resolve(anchor,curves,mark);
            if(anchor.Kind==ViewAnchorKind.EdgePoint)
            {
                var matched=curves.Where(c=>ViewLineOverrides.HasSource(c)&&c.InstanceId==anchor.InstanceId&&string.Equals(c.SourceKey,anchor.SourceKey,StringComparison.Ordinal)).ToList();
                if(matched.Count==0)return null;
                ParametricProjection.Curve2 best=null;double bestErr=double.PositiveInfinity;double bestT=0;
                foreach(var c in matched)
                {
                    double d=c.SourceTo-c.SourceFrom;
                    if(Math.Abs(d)<=E)continue;
                    double t=(anchor.Param-c.SourceFrom)/d;
                    double clamped=Math.Max(0,Math.Min(1,t));
                    double sAt=c.SourceFrom+d*clamped;
                    double err=Math.Abs(sAt-anchor.Param);
                    if(err<bestErr){bestErr=err;best=c;bestT=clamped;}
                }
                return bestErr<=1e-7?best?.At(bestT):null;
            }
            if(anchor.Kind==ViewAnchorKind.CurveCenter)
            {
                var matched=curves.Where(c=>ViewLineOverrides.HasSource(c)&&c.InstanceId==anchor.InstanceId&&string.Equals(c.SourceKey,anchor.SourceKey,StringComparison.Ordinal)).ToList();
                if(matched.Count==0)return null;
                if(TryLoopCenterAndRadius(matched,out var c,out radius))return c;
                double minX=matched.Min(m=>Math.Min(m.At(0).X,m.At(1).X)),maxX=matched.Max(m=>Math.Max(m.At(0).X,m.At(1).X));
                double minY=matched.Min(m=>Math.Min(m.At(0).Y,m.At(1).Y)),maxY=matched.Max(m=>Math.Max(m.At(0).Y,m.At(1).Y));
                radius=Math.Max(maxX-minX,maxY-minY)/2;
                return new Point2((minX+maxX)/2,(minY+maxY)/2);
            }
            if(anchor.Kind==ViewAnchorKind.PartExtremum)
            {
                var matched=curves.Where(c=>c.InstanceId==anchor.InstanceId).ToList();
                if(matched.Count==0)return null;
                var pts=matched.SelectMany(c=>c.Circular
                    ? new[]{c.At(0),c.At(.25),c.At(.5),c.At(.75),c.At(1)}
                    : new[]{c.At(0),c.At(1)}).ToList();
                double minX=pts.Min(p=>p.X),maxX=pts.Max(p=>p.X),minY=pts.Min(p=>p.Y),maxY=pts.Max(p=>p.Y);
                if(anchor.Axis==0)return new Point2(anchor.Sign<0?minX:maxX,(minY+maxY)/2);
                return new Point2((minX+maxX)/2,anchor.Sign<0?minY:maxY);
            }
            if(anchor.Kind==ViewAnchorKind.WeldMidpoint)
            {
                var patch=sectionPatches?.FirstOrDefault(p=>p.WeldId==anchor.WeldId||(welds??Enumerable.Empty<ViewWeldOverlay>()).Any(w=>w.Id==p.WeldId&&w.ConnectionId==anchor.WeldId));
                if(patch!=null&&patch.Points.Count>0)return new Point2(patch.Points.Average(p=>p.X),patch.Points.Average(p=>p.Y));
                var group=(welds??Enumerable.Empty<ViewWeldOverlay>()).Where(x=>x.Id==anchor.WeldId||x.GroupId==anchor.WeldId||x.ConnectionId==anchor.WeldId).ToList();
                if(group.Count==0)return null;
                if(anchor.WeldConnectionRuleId!=Guid.Empty)
                {
                    // Prefer one image in the current view; combining other views'
                    // graphic offsets would move the arrow onto another presentation.
                    foreach(var image in group)
                    {
                        var imageStrokes=ViewWelds.Build(curves,new[]{image},scale,out var missing,mark);
                        // Hiding graphics must not destroy a saved leader to a physical weld.
                        // Prefer visible strokes; a fully occluded seam can still resolve its anchor.
                        if(missing==0&&imageStrokes.Count==0&&ModelWelds.IsModelSource(image.SourceKey))
                            imageStrokes=ViewWelds.Build(curves,new[]{image},scale,out missing,mark,includeHiddenModel:true);
                        if(missing>0||imageStrokes.Count==0)continue;
                        var middle=imageStrokes[imageStrokes.Count/2];return new Point2((middle.X0+middle.X1)/2,(middle.Y0+middle.Y1)/2);
                    }
                    return null;
                }
                var strokes=ViewWelds.Build(curves,group,scale,out var unmatched,mark);
                if(unmatched==0&&strokes.Count==0&&group.Any(w=>ModelWelds.IsModelSource(w.SourceKey)))
                    strokes=ViewWelds.Build(curves,group,scale,out unmatched,mark,includeHiddenModel:true);
                if(unmatched>0||strokes.Count==0)return null;
                var mid=strokes[strokes.Count/2];
                return new Point2((mid.X0+mid.X1)/2,(mid.Y0+mid.Y1)/2);
            }
            return null;
        }
        public static List<AnchorSnap> SnapCandidates(IList<CurveChain> chains,double x,double y,double tolerance,bool preferCenter=false,bool circlesOnly=false,bool preferIntersection=false)
        {
            var result=new List<AnchorSnap>();if(chains==null)return result;
            // Distinct semantic edges of the SAME part are separate choices,
            // as are overlapping edges of different parts. Never replace an
            // ordinary edge option with an intersection candidate.
            foreach(var group in chains.Where(ViewLineOverrides.HasSource).GroupBy(c=>new{c.InstanceId,c.SourceKey}))
            {
                var snap=SnapAnchor(group.ToList(),x,y,tolerance,preferCenter,circlesOnly,false);
                if(snap!=null)result.Add(snap);
            }
            if(preferIntersection&&!preferCenter&&!circlesOnly)
            {
                var segments=chains.SelectMany(c=>c.Segments).ToList();
                result.AddRange(ViewIntersections.SnapCandidates(segments,x,y,tolerance));
                result.AddRange(ViewMidlineAnchors.SnapCandidates(segments,x,y,tolerance));
            }
            return result.OrderBy(s=>s.Distance).ThenBy(s=>s.Anchor.InstanceId).ToList();
        }
        public static AnchorSnap SnapAnchor(IList<CurveChain> chains,double x,double y,double tolerance,bool preferCenter=false,bool circlesOnly=false,bool preferIntersection=false)
        {
            if(chains==null||chains.Count==0||!Guard.Finite(x)||!Guard.Finite(y)||tolerance<=0)return null;
            var click=new Point2(x,y);
            AnchorSnap best=null;
            Action<ViewAnchor,Point2,double,string> consider=(anchor,pt,score,label)=>{
                if(best==null||score<best.Distance)best=new AnchorSnap{Anchor=anchor,Point=pt,Distance=score,Label=label};
            };
            foreach(var ch in chains)
            {
                if(!ViewLineOverrides.HasSource(ch))continue;
                bool circle=TryLoopCenterAndRadius(ch.Segments,out var center,out var r);
                if(circle)
                {
                    double dc=Dist(click,center);
                    if(dc<=tolerance)
                        consider(new ViewAnchor{Kind=ViewAnchorKind.CurveCenter,InstanceId=ch.InstanceId,SourceKey=ch.SourceKey},center,preferCenter?dc*0.2:dc*0.6,"Центр");
                    if(preferCenter)
                    {
                        double dr=Math.Abs(dc-r);
                        if(dr<=tolerance)
                            consider(new ViewAnchor{Kind=ViewAnchorKind.CurveCenter,InstanceId=ch.InstanceId,SourceKey=ch.SourceKey},center,dr*0.4,"Окружность (Ø"+(2*r).ToString("0.#",CultureInfo.InvariantCulture)+")");
                    }
                }
                if(circlesOnly||(preferCenter&&circle))continue;
                if(!ch.IsFullLoop)
                {
                    var p0=ch.Segments[0].At(0);
                    double s0=ch.Segments[0].SourceFrom;
                    double d0=Dist(click,p0);
                    if(d0<=tolerance)
                        consider(new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=ch.InstanceId,SourceKey=ch.SourceKey,Param=Math.Max(0,Math.Min(1,s0))},p0,d0*0.5,"Конец кромки");
                    var last=ch.Segments[ch.Segments.Count-1];
                    var p1=last.At(1);
                    double s1=last.SourceTo;
                    double d1=Dist(click,p1);
                    if(d1<=tolerance)
                        consider(new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=ch.InstanceId,SourceKey=ch.SourceKey,Param=Math.Max(0,Math.Min(1,s1))},p1,d1*0.5,"Конец кромки");
                    // Midpoint of chain
                    var midSeg=ch.Segments[ch.Segments.Count/2];
                    var pm=midSeg.At(0.5);
                    double sm=(midSeg.SourceFrom+midSeg.SourceTo)/2;
                    double dm=Dist(click,pm);
                    if(dm<=tolerance)
                        consider(new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=ch.InstanceId,SourceKey=ch.SourceKey,Param=Math.Max(0,Math.Min(1,sm))},pm,dm*0.7,"Середина кромки");
                }
                double dcCurve=ViewLineOverrides.DistanceToChain(ch,x,y,out var u,out _,out _);
                if(dcCurve<=tolerance)
                {
                    // Find exact point & source parameter on closest segment
                    double bestSegD=double.PositiveInfinity;Point2 bestPt=null;double bestS=0;
                    foreach(var seg in ch.Segments)
                    {
                        double sd=ViewLineOverrides.DistanceToCurve(seg,x,y,out var t,out _,out _);
                        if(sd<bestSegD){bestSegD=sd;bestPt=seg.At(t);bestS=seg.SourceFrom+(seg.SourceTo-seg.SourceFrom)*t;}
                    }
                    if(bestPt!=null)
                        consider(new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=ch.InstanceId,SourceKey=ch.SourceKey,Param=Math.Max(0,Math.Min(1,bestS))},bestPt,bestSegD,"Точка на кромке");
                }
            }
            if(preferIntersection&&!preferCenter&&!circlesOnly)
            {
                var intersection=ViewIntersections.Snap(chains.SelectMany(c=>c.Segments),x,y,Math.Min(3,tolerance*.2));
                if(intersection!=null)return intersection;
            }
            return best;
        }
        public static List<ResolvedDimension> ResolveDimensions(IEnumerable<ViewDimension> dims,IEnumerable<ParametricProjection.Curve2> rawCurves,IEnumerable<ViewWeldOverlay> welds,double scale,out int unmatched,IEnumerable<WeldCutPatch> sectionPatches=null,AssemblyMark mark=null,IEnumerable<Guid> omittedInstances=null)
        {
            var result=new List<ResolvedDimension>();unmatched=0;
            if(dims==null)return result;
            var curves=(rawCurves??Enumerable.Empty<ParametricProjection.Curve2>()).ToList();
            var weldList=(welds??Enumerable.Empty<ViewWeldOverlay>()).ToList();
            var lifecycle=new AnnotationLifecycle(mark,weldList,omittedInstances);
            foreach(var d in dims)
            {
                ValidateDimension(d);
                var state=lifecycle.Dimension(d);
                if(state!=AnnotationReferenceState.Active){if(state==AnnotationReferenceState.Lost)unmatched++;continue;}
                if(d.Chain!=null)
                {
                    var children=ArrayAnnotations.Expand(d,mark,curves,weldList,scale,sectionPatches,out var lost);
                    unmatched+=lost;
                    result.AddRange(ResolveDimensions(children,curves,weldList,scale,out lost,sectionPatches,mark,omittedInstances));unmatched+=lost;continue;
                }
                if(d.Kind==ViewDimensionKind.Angular)
                {
                    Point2 c,a,b;
                    if(d.AngularByLines)
                    {
                        if(!ViewAngularLines.Resolve(d.AnchorA,d.AnchorB,curves,mark,out c,out a,out b)){unmatched++;continue;}
                    }
                    else
                    {
                        c=ResolveAnchor(d.Vertex,curves,weldList,scale,out _,sectionPatches,mark);
                        a=ResolveAnchor(d.AnchorA,curves,weldList,scale,out _,sectionPatches,mark);
                        b=ResolveAnchor(d.AnchorB,curves,weldList,scale,out _,sectionPatches,mark);
                    }
                    if(c==null||a==null||b==null||Dist(c,a)<1e-6||Dist(c,b)<1e-6||
                       Math.Abs((a.X-c.X)*(b.Y-c.Y)-(a.Y-c.Y)*(b.X-c.X))<1e-8*Dist(c,a)*Dist(c,b))
                    {unmatched++;continue;}
                    var resolved=new ResolvedDimension{Source=d,A=a,B=b,Center=c,LinePoint=new Point2(c.X+d.OffsetX,c.Y+d.OffsetY)};
                    if(d.AngularByLines)
                    {
                        ViewAngularLines.Ends(d.AnchorA,curves,mark,out var a0,out var a1);
                        ViewAngularLines.Ends(d.AnchorB,curves,mark,out var b0,out var b1);
                        resolved.LineAStart=a0;resolved.LineAEnd=a1;resolved.LineBStart=b0;resolved.LineBEnd=b1;
                    }
                    result.Add(resolved);
                }
                else if(d.Kind==ViewDimensionKind.Diameter||d.Kind==ViewDimensionKind.Radius)
                {
                    var effective=ArrayAnchors.Current(mark,d.AnchorA);
                    if(effective==null){unmatched++;continue;}
                    var c=ResolveAnchor(effective,curves,weldList,scale,out var r,sectionPatches,mark);
                    if(d.AnchorA.Kind!=ViewAnchorKind.CurveCenter||c==null||r<=1e-6||
                        !TryLoopCenterAndRadius(curves.Where(x=>x.InstanceId==effective.InstanceId&&x.SourceKey==effective.SourceKey),out _,out _)){unmatched++;continue;}
                    double ang=Math.Atan2(d.OffsetY,d.OffsetX);
                    if(Math.Abs(d.OffsetX)+Math.Abs(d.OffsetY)<=1e-6)ang=Math.PI/4;
                    var a=new Point2(c.X+r*Math.Cos(ang),c.Y+r*Math.Sin(ang));
                    var b=new Point2(c.X-r*Math.Cos(ang),c.Y-r*Math.Sin(ang));
                    result.Add(new ResolvedDimension{Source=d,A=a,B=b,Center=c,Radius=r,LinePoint=new Point2(c.X+d.OffsetX,c.Y+d.OffsetY)});
                }
                else
                {
                    var a=ResolveAnchor(d.AnchorA,curves,weldList,scale,out _,sectionPatches,mark);
                    var b=ResolveAnchor(d.AnchorB,curves,weldList,scale,out _,sectionPatches,mark);
                    if(a==null||b==null||Dist(a,b)<=1e-6){unmatched++;continue;}
                    var mid=new Point2((a.X+b.X)/2,(a.Y+b.Y)/2);
                    result.Add(new ResolvedDimension{Source=d,A=a,B=b,LinePoint=new Point2(mid.X+d.OffsetX,mid.Y+d.OffsetY)});
                }
            }
            return result;
        }
        public static string FormatLeaderText(ViewLeader leader,AssemblyMark mark,IEnumerable<ViewWeldOverlay> welds)
        {
            if(!string.IsNullOrWhiteSpace(leader.CustomText))return leader.CustomText;
            var target=ArrayAnchors.Current(mark,WeldConnections.CurrentAnchor(mark,leader.Target));
            if(target==null)return "?";
            if(leader.Kind==ViewLeaderKind.Position)
            {
                var inst=mark.Instances.FirstOrDefault(i=>i.Id==target.InstanceId);
                var part=inst==null?null:mark.Parts.FirstOrDefault(p=>p.Id==inst.PartId);
                if(part==null)return "?";
                if(part.IncludeInSpec&&!string.IsNullOrWhiteSpace(part.Position))
                    return part.Position.Trim();
                return PartDescription(part);
            }
            if(leader.Kind==ViewLeaderKind.Weld)
            {
                var w=(welds??Enumerable.Empty<ViewWeldOverlay>()).FirstOrDefault(x=>x.Id==target.WeldId||x.GroupId==target.WeldId||x.ConnectionId==target.WeldId);
                if(w==null)return "Шов";
                if(w.EndSectionAnchor!=null)
                {
                    if(w.TeeAutomaticT1&&!leader.FullWeldLabel)return "Т1";
                    if(!leader.FullWeldLabel)return "e="+w.TeeWidthMm.ToString("0.#",CultureInfo.InvariantCulture)+"; g="+w.TeeProjectionMm.ToString("0.#",CultureInfo.InvariantCulture);
                    return (leader.WeldDesignation??"Т1").Trim()+
                        (string.IsNullOrWhiteSpace(leader.WeldStandard)?"":"\\P"+leader.WeldStandard.Trim());
                }
                string k=w.LegMm.ToString("0.#",CultureInfo.InvariantCulture);
                string top=(leader.WeldDesignation??"").Trim();
                if(!leader.FullWeldLabel)return leader.HideWeldLeg?top:k;
                return (leader.HideWeldLeg?top:(top.Length==0?"":top+"-")+"◺"+k)+
                    (string.IsNullOrWhiteSpace(leader.WeldStandard)?"":"\\P"+leader.WeldStandard.Trim());
            }
            var instance=mark.Instances.FirstOrDefault(i=>i.Id==target.InstanceId);
            var definition=instance==null?null:mark.Parts.FirstOrDefault(p=>p.Id==instance.PartId);
            if(definition==null)return "?";
            return PartDescription(definition);
        }
        static string PartDescription(PartDefinition definition)
        {
            if(definition.Kind==PartKind.Pipe)
                return definition.Name+" из трубы Ø"+definition.Pipe.OuterDiameter.ToString("0.###",CultureInfo.InvariantCulture)+"×"+definition.Pipe.Thickness.ToString("0.###",CultureInfo.InvariantCulture);
            return definition.Name;
        }
        public static List<ResolvedLeader> ResolveLeaders(IEnumerable<ViewLeader> leaders,AssemblyMark mark,IEnumerable<ParametricProjection.Curve2> rawCurves,IEnumerable<ViewWeldOverlay> welds,double scale,out int unmatched,IEnumerable<WeldCutPatch> sectionPatches=null,IEnumerable<Guid> omittedInstances=null,IEnumerable<Guid> disabledModelConnections=null)
        {
            var result=new List<ResolvedLeader>();unmatched=0;
            if(leaders==null)return result;
            var curves=(rawCurves??Enumerable.Empty<ParametricProjection.Curve2>()).ToList();
            var weldList=(welds??Enumerable.Empty<ViewWeldOverlay>()).ToList();
            var lifecycle=new AnnotationLifecycle(mark,weldList,omittedInstances);
            var disabled=new HashSet<Guid>(disabledModelConnections??Enumerable.Empty<Guid>());
            foreach(var l in leaders)
            {
                ValidateLeader(l);
                if(l.TargetConnectionRuleId!=Guid.Empty&&disabled.Contains(l.TargetConnectionRuleId))continue;
                if(l.TargetArrayId!=Guid.Empty)
                {
                    var arrayState=lifecycle.Array(l.TargetArrayId);
                    if(arrayState!=AnnotationReferenceState.Active){if(arrayState==AnnotationReferenceState.Lost)unmatched++;continue;}
                }
                var targets=l.Kind==ViewLeaderKind.Weld&&l.TargetArrayId!=Guid.Empty
                    ?ArrayWeldAnnotations.Targets(l,mark,weldList):ArrayAnnotations.LeaderTargets(l,mark);
                var tips=new List<Point2>();ViewAnchor first=null;int unresolvedActive=0;
                foreach(var target in targets)
                {
                    if(target.WeldConnectionRuleId!=Guid.Empty&&disabled.Contains(target.WeldConnectionRuleId))continue;
                    if(target.WeldId!=Guid.Empty&&weldList.Any(w=>disabled.Contains(w.ConnectionRuleId)&&(w.Id==target.WeldId||w.ConnectionId==target.WeldId)))continue;
                    var state=lifecycle.Anchor(target);
                    if(state!=AnnotationReferenceState.Active){if(state==AnnotationReferenceState.Lost)unmatched++;continue;}
                    var point=ResolveAnchor(target,curves,weldList,scale,out _,sectionPatches,mark);
                    if(point==null){if(l.TargetConnectionRuleId==Guid.Empty&&l.TargetArrayId==Guid.Empty)unmatched++;else unresolvedActive++;continue;}
                    if(tips.Any(p=>Dist(p,point)<1e-6))continue;
                    if(first!=null&&l.Kind!=ViewLeaderKind.Weld&&string.IsNullOrWhiteSpace(l.CustomText))
                    {
                        var previous=Json.Copy(l);previous.Target=first;
                        var candidate=Json.Copy(l);candidate.Target=target;
                        if(FormatLeaderText(previous,mark,weldList)!=FormatLeaderText(candidate,mark,weldList)){unmatched++;continue;}
                    }
                    if(first!=null&&l.Kind==ViewLeaderKind.Weld)
                    {
                        var firstId=WeldConnections.CurrentAnchor(mark,first).WeldId;var targetId=WeldConnections.CurrentAnchor(mark,target).WeldId;
                        var a=weldList.FirstOrDefault(w=>w.Id==firstId||w.GroupId==firstId||w.ConnectionId==firstId);
                        var b=weldList.FirstOrDefault(w=>w.Id==targetId||w.GroupId==targetId||w.ConnectionId==targetId);
                        if(a==null||b==null||a.LegMm!=b.LegMm||a.Style!=b.Style||
                            (a.EndSectionAnchor!=null)!=(b.EndSectionAnchor!=null)||a.TeeAutomaticT1!=b.TeeAutomaticT1||a.TeeWidthMm!=b.TeeWidthMm||a.TeeProjectionMm!=b.TeeProjectionMm)
                        {unmatched++;continue;}
                    }
                    if(first==null)first=target;tips.Add(point);
                }
                if(tips.Count==0){if(targets.Count==0||unresolvedActive>0)unmatched++;continue;}
                var tip=tips[0];var landing=l.CombLanding??new Point2(tip.X+l.LandingOffsetX,tip.Y+l.LandingOffsetY);
                var label=Json.Copy(l);label.Target=first;
                result.Add(new ResolvedLeader{Source=l,Tip=tip,Tips=tips,Landing=landing,Text=FormatLeaderText(label,mark,weldList)});
            }
            return result;
        }
        public static List<AxisStroke> BuildAxes(IEnumerable<ViewAxisMark> axes,IEnumerable<ParametricProjection.Curve2> rawCurves,double annotationScale,out int unmatched,AssemblyMark mark=null,IEnumerable<Guid> omittedInstances=null)
        {
            var result=new List<AxisStroke>();unmatched=0;
            if(axes==null)return result;
            double scale=annotationScale>0?annotationScale:20;
            var curves=(rawCurves??Enumerable.Empty<ParametricProjection.Curve2>()).ToList();
            var lifecycle=new AnnotationLifecycle(mark,null,omittedInstances);
            foreach(var ax in axes)
            {
                ValidateAnchor(ax.Center);
                if(ax.End!=null)
                {
                    ValidateAnchor(ax.End);
                    var pairState=AnnotationLifecycle.Combine(new[]{lifecycle.Anchor(ax.Center),lifecycle.Anchor(ax.End)});
                    if(pairState!=AnnotationReferenceState.Active){if(pairState==AnnotationReferenceState.Lost)unmatched++;continue;}
                    var p0=ResolveAnchor(ax.Center,curves,null,scale,out _,null,mark);
                    var p1=ResolveAnchor(ax.End,curves,null,scale,out _,null,mark);
                    if(p0==null||p1==null||Dist(p0,p1)<=1e-6){unmatched++;continue;}
                    double len=Dist(p0,p1),tx=(p1.X-p0.X)/len,ty=(p1.Y-p0.Y)/len;
                    double over=(ax.OverhangScale>0?ax.OverhangScale:2.5)*scale;
                    result.Add(new AxisStroke{X0=p0.X-tx*over,Y0=p0.Y-ty*over,X1=p1.X+tx*over,Y1=p1.Y+ty*over});
                    continue;
                }
                var state=lifecycle.Anchor(ax.Center);
                if(state!=AnnotationReferenceState.Active){if(state==AnnotationReferenceState.Lost)unmatched++;continue;}
                var center=ResolveAnchor(ax.Center,curves,null,scale,out var r,null,mark);
                if(center==null){unmatched++;continue;}
                double half=Math.Max(r,5.0)+(ax.OverhangScale>0?ax.OverhangScale:2.5)*scale;
                if(ax.Horizontal)result.Add(new AxisStroke{X0=center.X-half,Y0=center.Y,X1=center.X+half,Y1=center.Y});
                if(ax.Vertical)result.Add(new AxisStroke{X0=center.X,Y0=center.Y-half,X1=center.X,Y1=center.Y+half});
            }
            return result;
        }
        public static List<ResolvedSectionCallout> ResolveSectionCallouts(IEnumerable<ViewSectionCallout> callouts,IEnumerable<ParametricProjection.Curve2> rawCurves,Func<Guid,string> viewNameLookup,double annotationScale,out int unmatched,AssemblyMark mark=null,IEnumerable<Guid> omittedInstances=null)
        {
            var resolved=new List<ResolvedSectionCallout>();unmatched=0;
            if(callouts==null)return resolved;
            double scale=annotationScale>0?annotationScale:20;
            double h=2.5*scale;
            var curves=(rawCurves??Enumerable.Empty<ParametricProjection.Curve2>()).ToList();
            var lifecycle=new AnnotationLifecycle(mark,null,omittedInstances);
            foreach(var c in callouts)
            {
                ValidateAnchor(c.Start);ValidateAnchor(c.End);
                var state=AnnotationLifecycle.Combine(new[]{lifecycle.Anchor(c.Start),lifecycle.Anchor(c.End)});
                if(state!=AnnotationReferenceState.Active){if(state==AnnotationReferenceState.Lost)unmatched++;continue;}
                var a0=ResolveAnchor(c.Start,curves,null,scale,out _,null,mark);
                var b0=ResolveAnchor(c.End,curves,null,scale,out _,null,mark);
                if(a0==null||b0==null||Dist(a0,b0)<=1e-6){unmatched++;continue;}
                double dx0=b0.X-a0.X,dy0=b0.Y-a0.Y,len0=Math.Sqrt(dx0*dx0+dy0*dy0);
                double tx0=dx0/len0,ty0=dy0/len0;
                int dir=c.DirectionSign>=0?1:-1;
                double nx0=-ty0*dir,ny0=tx0*dir;
                double strokeLen=3.2*h,over=1.5*h;
                string label=c.TargetViewId!=Guid.Empty&&viewNameLookup!=null?viewNameLookup(c.TargetViewId):null;
                if(string.IsNullOrWhiteSpace(label))label=string.IsNullOrWhiteSpace(c.Label)?"1":c.Label;
                var g=new CalloutGraphics();
                if(c.SingleArrow)
                {
                    string viewLetter=string.IsNullOrWhiteSpace(c.Label)?label.Trim():c.Label.Trim();
                    if(viewLetter.StartsWith("Вид ",StringComparison.OrdinalIgnoreCase))viewLetter=viewLetter.Substring(4).Trim();
                    var tip0=new Point2((a0.X+b0.X)/2,(a0.Y+b0.Y)/2);
                    var tail0=new Point2(tip0.X-nx0*h*4.5,tip0.Y-ny0*h*4.5);
                    var arrowTip=new Point2(tip0.X+c.StartOffsetX,tip0.Y+c.StartOffsetY);
                    var arrowTail=new Point2(tail0.X+c.EndOffsetX,tail0.Y+c.EndOffsetY);
                    double adx=arrowTip.X-arrowTail.X,ady=arrowTip.Y-arrowTail.Y,alen=Math.Sqrt(adx*adx+ady*ady);
                    double nx=alen>1e-6?adx/alen:nx0,ny=alen>1e-6?ady/alen:ny0;
                    double tx=ny*dir,ty=-nx*dir;
                    g.ThinLines.Add(new AxisStroke{X0=arrowTail.X,Y0=arrowTail.Y,X1=arrowTip.X,Y1=arrowTip.Y});
                    var base1=new Point2(arrowTip.X-nx*h*1.1+tx*h*0.32,arrowTip.Y-ny*h*1.1+ty*h*0.32);
                    var base2=new Point2(arrowTip.X-nx*h*1.1-tx*h*0.32,arrowTip.Y-ny*h*1.1-ty*h*0.32);
                    g.Arrows.Add(Tuple.Create(arrowTip,base1,base2));
                    var textAt=new Point2(arrowTail.X-nx*h*0.4-tx*h*1.4,arrowTail.Y-ny*h*0.4-ty*h*0.4);
                    g.Labels.Add(Tuple.Create(textAt,h*1.4,viewLetter));
                    resolved.Add(new ResolvedSectionCallout{Source=c,AnchorStart=tip0,AnchorEnd=tail0,ArrowTip=arrowTip,ArrowTail=arrowTail,Graphics=g});
                    continue;
                }
                var a=new Point2(a0.X+c.StartOffsetX,a0.Y+c.StartOffsetY);
                var b=new Point2(b0.X+c.EndOffsetX,b0.Y+c.EndOffsetY);
                if(Dist(a,b)<=1e-6){a=a0;b=b0;}
                double dx=b.X-a.X,dy=b.Y-a.Y,len=Math.Sqrt(dx*dx+dy*dy);
                double tx2=dx/len,ty2=dy/len,nx2=-ty2*dir,ny2=tx2*dir;
                var pA=new Point2(a.X-tx2*over,a.Y-ty2*over);
                var pB=new Point2(b.X+tx2*over,b.Y+ty2*over);
                var endA=new Point2(pA.X+tx2*strokeLen,pA.Y+ty2*strokeLen);
                var endB=new Point2(pB.X-tx2*strokeLen,pB.Y-ty2*strokeLen);
                int dash=label.IndexOf('-');
                string markText=dash>0?label.Substring(0,dash).Trim():label.Trim();
                foreach(var pair in new[]{Tuple.Create(pA,1.0,endA),Tuple.Create(pB,-1.0,endB)})
                {
                    var tip=pair.Item1;double sgn=pair.Item2;var end=pair.Item3;
                    g.ThickLines.Add(new AxisStroke{X0=tip.X,Y0=tip.Y,X1=end.X,Y1=end.Y});
                    var arrowTip=new Point2(tip.X+tx2*sgn*strokeLen*0.35,tip.Y+ty2*sgn*strokeLen*0.35);
                    var arrowTail=new Point2(arrowTip.X-nx2*h*2.0,arrowTip.Y-ny2*h*2.0);
                    g.ThinLines.Add(new AxisStroke{X0=arrowTail.X,Y0=arrowTail.Y,X1=arrowTip.X,Y1=arrowTip.Y});
                    var base1=new Point2(arrowTip.X-nx2*h*0.9+tx2*h*0.25,arrowTip.Y-ny2*h*0.9+ty2*h*0.25);
                    var base2=new Point2(arrowTip.X-nx2*h*0.9-tx2*h*0.25,arrowTip.Y-ny2*h*0.9-ty2*h*0.25);
                    g.Arrows.Add(Tuple.Create(arrowTip,base1,base2));
                    var textAt=new Point2(arrowTail.X-nx2*h*0.6-tx2*sgn*h*0.5,arrowTail.Y-ny2*h*0.6-ty2*sgn*h*0.5);
                    g.Labels.Add(Tuple.Create(textAt,h*1.4,markText));
                }
                resolved.Add(new ResolvedSectionCallout{Source=c,AnchorStart=a0,AnchorEnd=b0,Start=a,End=b,StrokeA0=pA,StrokeA1=endA,StrokeB0=pB,StrokeB1=endB,Graphics=g});
            }
            return resolved;
        }
        public static CalloutGraphics BuildSectionCallouts(IEnumerable<ViewSectionCallout> callouts,IEnumerable<ParametricProjection.Curve2> rawCurves,Func<Guid,string> viewNameLookup,double annotationScale,out int unmatched,AssemblyMark mark=null,IEnumerable<Guid> omittedInstances=null)
        {
            var g=new CalloutGraphics();
            foreach(var item in ResolveSectionCallouts(callouts,rawCurves,viewNameLookup,annotationScale,out unmatched,mark,omittedInstances))
            {
                g.ThickLines.AddRange(item.Graphics.ThickLines);
                g.ThinLines.AddRange(item.Graphics.ThinLines);
                g.Arrows.AddRange(item.Graphics.Arrows);
                g.Labels.AddRange(item.Graphics.Labels);
            }
            return g;
        }
    }
}
