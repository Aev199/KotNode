using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace KotNode.Core
{
    public enum ViewWeldStyle { Factory=0, Site=1, Hidden=2 }
    public enum ViewWeldSide { Both=0, Left=1, Right=-1 }
    public enum ModelWeldVisibility { Auto=0, Visible=1, Hidden=2, Suppressed=3, VisibleOnly=4 }
    public sealed class ModelWeldVisibilityFragment
    {
        public double From { get; set; }
        public double To { get; set; }
        public ModelWeldVisibility Mode { get; set; }
    }
    public sealed class ViewWeldOverlay
    {
        public Guid Id { get; set; }=Guid.NewGuid();
        public Guid DefinitionId { get; set; }
        public Guid ConnectionId { get; set; }
        public Guid ConnectionRuleId { get; set; }
        public string ConnectionSlotKey { get; set; }
        public bool SectionOnly { get; set; }
        public ViewAnchor SectionAnchor { get; set; }
        public int SectionAlongSign { get; set; }=1;
        public ViewAnchor SecondSectionAnchor { get; set; }
        public int SecondSectionAlongSign { get; set; }=1;
        public bool AllowCornerExtension { get; set; }
        public ViewAnchor EndSectionAnchor { get; set; }
        public bool TeeAutomaticT1 { get; set; }
        public double TeeWidthMm { get; set; }
        public double TeeProjectionMm { get; set; }
        public Guid BatchId { get; set; }
        public Guid GroupId { get; set; }
        public Guid InstanceId { get; set; }
        public string SourceKey { get; set; }
        public double From { get; set; }
        public double To { get; set; }=1;
        public ViewWeldStyle Style { get; set; }=ViewWeldStyle.Site;
        public ViewWeldSide Side { get; set; }=ViewWeldSide.Left;
        public double LegMm { get; set; }=6;
        public double OffsetMm { get; set; }
        // Clearance of the displayed marks only, along the projected root in model mm.
        public double? ObstacleClearanceMm { get; set; }
        public bool ReverseBoundaryLabels { get; set; }
        public WeldBoundary StartBoundary { get; set; }
        public WeldBoundary EndBoundary { get; set; }
        public double? MinimumSectionSizePaperMm { get; set; }
        // Visibility belongs to a presentation, not to its shared factory/site definition.
        public bool IsHidden { get; set; }
        // Null preserves automatic behavior for existing model weld presentations.
        public bool? ModelAutoSide { get; set; }
        public bool? ModelHiddenOverride { get; set; }
        public ModelWeldVisibility? ModelVisibility { get; set; }
        public List<ModelWeldVisibilityFragment> ModelVisibilityFragments { get; set; }
        public bool? ShowInSections { get; set; }
    }
    public sealed class WeldStroke
    {
        public double X0 { get; set; }
        public double Y0 { get; set; }
        public double X1 { get; set; }
        public double Y1 { get; set; }
        public bool Hidden { get; set; }
        public Guid WeldId { get; set; }
    }
    public static class ViewWelds
    {
        const double E=1e-10;
        public static void Validate(ViewWeldOverlay w)
        {
            if(w==null||w.Id==Guid.Empty||w.InstanceId==Guid.Empty||string.IsNullOrWhiteSpace(w.SourceKey)||
                !Guard.Finite(w.From)||!Guard.Finite(w.To)||w.From<-E||w.To>1+E||w.To-w.From<=E||
                !Enum.IsDefined(typeof(ViewWeldStyle),w.Style)||!Enum.IsDefined(typeof(ViewWeldSide),w.Side)||
                !Guard.Finite(w.LegMm)||w.LegMm<=0||w.LegMm>100||!Guard.Finite(w.OffsetMm))
                throw new InvalidDataException("Повреждена запись параметрического сварного шва.");
            Guard.Require(!w.ObstacleClearanceMm.HasValue||(Guard.Finite(w.ObstacleClearanceMm.Value)&&w.ObstacleClearanceMm.Value>=0&&w.ObstacleClearanceMm.Value<=10000),"Графический отступ от препятствия должен быть от 0 до 10000 мм.");
            Guard.Require(!w.ModelVisibility.HasValue||Enum.IsDefined(typeof(ModelWeldVisibility),w.ModelVisibility.Value),"Неверный режим видимости шва.");
            var fragments=w.ModelVisibilityFragments??new List<ModelWeldVisibilityFragment>();
            Guard.Require(fragments.Count<=1000&&fragments.All(r=>r!=null&&Guard.Finite(r.From)&&Guard.Finite(r.To)&&r.From>=0&&r.To<=1&&r.To-r.From>E&&Enum.IsDefined(typeof(ModelWeldVisibility),r.Mode)),"Неверный участок видимости шва.");
            WeldBounds.Validate(w.StartBoundary);WeldBounds.Validate(w.EndBoundary);
            if(w.SectionOnly&&(w.StartBoundary!=null||w.EndBoundary!=null))throw new InvalidDataException("Границы участка допустимы только для продольного изображения шва.");
            if(w.MinimumSectionSizePaperMm.HasValue&&(!Guard.Finite(w.MinimumSectionSizePaperMm.Value)||w.MinimumSectionSizePaperMm.Value<0||w.MinimumSectionSizePaperMm.Value>20))throw new InvalidDataException("Минимальное изображение шва должно быть от 0 до 20 мм на бумаге.");
            if(w.TeeAutomaticT1&&w.EndSectionAnchor==null)
                throw new InvalidDataException("Для конструктивного Т1 необходимы три кромки.");
            if(w.EndSectionAnchor!=null)
            {
                ViewAnnotations.ValidateAnchor(w.EndSectionAnchor);
                if(!w.SectionOnly||w.SecondSectionAnchor==null||!w.AllowCornerExtension||w.EndSectionAnchor.Kind!=ViewAnchorKind.EdgePoint||
                    w.EndSectionAnchor.InstanceId!=w.SecondSectionAnchor.InstanceId||w.EndSectionAnchor.SourceKey==w.SecondSectionAnchor.SourceKey||
                    (!w.TeeAutomaticT1&&(!Guard.Finite(w.TeeWidthMm)||!Guard.Finite(w.TeeProjectionMm)||w.TeeProjectionMm<=0||w.TeeWidthMm<=w.TeeProjectionMm||w.TeeWidthMm>200)))
                    throw new InvalidDataException("Неверные кромки или размеры профиля таврового шва (e > g > 0).");
            }
            if(w.AllowCornerExtension&&(!w.SectionOnly||w.SecondSectionAnchor==null))
                throw new InvalidDataException("Продолжение кромок допустимо только для шва по двум кромкам.");
            if(w.SectionOnly)
            {
                ViewAnnotations.ValidateAnchor(w.SectionAnchor);
                if(w.SectionAnchor.Kind!=ViewAnchorKind.EdgePoint||w.SectionAnchor.InstanceId!=w.InstanceId||w.SectionAnchor.SourceKey!=w.SourceKey||Math.Abs(w.SectionAlongSign)!=1)
                    throw new InvalidDataException("Неверная привязка шва на сечении.");
                if(w.SecondSectionAnchor!=null)
                {
                    ViewAnnotations.ValidateAnchor(w.SecondSectionAnchor);
                    if(w.SecondSectionAnchor.Kind!=ViewAnchorKind.EdgePoint||Math.Abs(w.SecondSectionAlongSign)!=1||
                        (w.InstanceId==w.SecondSectionAnchor.InstanceId&&w.SourceKey==w.SecondSectionAnchor.SourceKey))
                        throw new InvalidDataException("Для углового шва нужны две разные кромки.");
                }
            }
        }
        public static ViewWeldSide SideFromPoint(CurveChain chain,double x,double y)
        {
            if(chain==null||chain.Segments.Count==0||!Guard.Finite(x)||!Guard.Finite(y))return ViewWeldSide.Left;
            double bestDist=double.PositiveInfinity;
            double bestPx=0,bestPy=0,bestTx=1,bestTy=0;
            foreach(var seg in chain.Segments)
            {
                double d=ViewLineOverrides.DistanceToCurve(seg,x,y,out var t,out var tx,out var ty);
                if(d<bestDist-1e-12)
                {
                    bestDist=d;
                    var p=seg.At(t);
                    bestPx=p.X;bestPy=p.Y;bestTx=tx;bestTy=ty;
                }
            }
            // Left normal is (-ty, tx).
            double sideVal=(x-bestPx)*(-bestTy)+(y-bestPy)*bestTx;
            return sideVal>=0?ViewWeldSide.Left:ViewWeldSide.Right;
        }
        public static List<ViewWeldOverlay> CreateForChain(CurveChain chain,ViewWeldStyle style,ViewWeldSide side,double legMm,bool whole,Guid batch)
        {
            var raw=ViewLineOverrides.CreateForChain(chain,ViewLineMode.Visible,whole,batch);
            return raw.Select(r=>{
                var w=new ViewWeldOverlay
                {
                    BatchId=batch,InstanceId=r.InstanceId,SourceKey=r.SourceKey,
                    From=r.From,To=r.To,Style=style,Side=side,LegMm=legMm
                };
                Validate(w);return w;
            }).ToList();
        }
        public static List<ViewWeldOverlay> CreateRangeForChain(CurveChain chain,ViewWeldStyle style,ViewWeldSide side,double legMm,double a,double b,bool longerArc,Guid batch)
        {
            var raw=ViewLineOverrides.CreateRangeForChain(chain,ViewLineMode.Visible,a,b,longerArc,batch);
            return raw.Select(r=>{
                var w=new ViewWeldOverlay
                {
                    BatchId=batch,InstanceId=r.InstanceId,SourceKey=r.SourceKey,
                    From=r.From,To=r.To,Style=style,Side=side,LegMm=legMm
                };
                Validate(w);return w;
            }).ToList();
        }
        static void SampleAt(CurveChain chain,double dist,out double px,out double py,out double tx,out double ty,out ParametricProjection.Curve2 sampled)
        {
            double accum=0;
            var last=chain.Segments[chain.Segments.Count-1];
            for(int i=0;i<chain.Segments.Count;i++)
            {
                var seg=chain.Segments[i];
                double len=ViewLineOverrides.CurveLength(seg);
                if(dist<=accum+len+1e-9||i==chain.Segments.Count-1)
                {
                    double t=len>E?Math.Max(0,Math.Min(1,(dist-accum)/len)):0.5;
                    var p=seg.At(t);
                    px=p.X;py=p.Y;sampled=seg;
                    if(seg.Circular)
                    {
                        double ang=seg.Start+seg.Sweep*t;
                        tx=-Math.Sin(ang);ty=Math.Cos(ang);
                    }
                    else
                    {
                        double dx=seg.X1-seg.X0,dy=seg.Y1-seg.Y0;
                        tx=len>E?dx/len:1;ty=len>E?dy/len:0;
                    }
                    return;
                }
                accum+=len;
            }
            var end=last.At(1);px=end.X;py=end.Y;tx=1;ty=0;sampled=last;
        }
        static int SideAt(ViewWeldOverlay w,ParametricProjection.Curve2 c,double tx,double ty)
        {
            if(!ModelWelds.IsModelSource(w.SourceKey)||w.ModelAutoSide==false)return (int)w.Side;
            double sign=tx*c.WeldSideY-ty*c.WeldSideX;
            return Math.Abs(sign)>1e-8?(sign>0?1:-1):1;
        }
        public static ModelWeldVisibility Visibility(ViewWeldOverlay w)
            =>w.ModelVisibility??(w.ModelHiddenOverride==true?ModelWeldVisibility.Suppressed:w.ModelHiddenOverride==false?ModelWeldVisibility.Visible:
                w.IsHidden?ModelWeldVisibility.Suppressed:ModelWeldVisibility.Auto);

        // Source fractions belong to the original seam, not the temporary HLR
        // segments or drawing coordinates. Last override wins on overlap.
        public static void SetVisibilityFragment(ViewWeldOverlay w,double a,double b,ModelWeldVisibility mode)
        {
            double from=Math.Max(0,Math.Min(a,b)),to=Math.Min(1,Math.Max(a,b));
            Guard.Require(Guard.Finite(from)&&Guard.Finite(to)&&to-from>E&&Enum.IsDefined(typeof(ModelWeldVisibility),mode),"Укажите две различные границы шва.");
            var result=new List<ModelWeldVisibilityFragment>();
            foreach(var r in w.ModelVisibilityFragments??new List<ModelWeldVisibilityFragment>())
            {
                if(r.To<=from||r.From>=to){result.Add(r);continue;}
                if(r.From<from)result.Add(new ModelWeldVisibilityFragment{From=r.From,To=from,Mode=r.Mode});
                if(r.To>to)result.Add(new ModelWeldVisibilityFragment{From=to,To=r.To,Mode=r.Mode});
            }
            result.Add(new ModelWeldVisibilityFragment{From=from,To=to,Mode=mode});
            Guard.Require(result.Count<=1000,"Слишком много правок видимости. Сбросьте участки.");
            w.ModelVisibilityFragments=result;
        }
        static IEnumerable<ParametricProjection.Curve2> VisibilityPieces(ParametricProjection.Curve2 c,ViewWeldOverlay w,bool forAnchor)
        {
            if(forAnchor){yield return c;yield break;}
            var fragments=w.ModelVisibilityFragments??new List<ModelWeldVisibilityFragment>();
            double d=c.SourceTo-c.SourceFrom;
            if(Math.Abs(d)<=E)yield break;
            var cuts=new List<double>{0,1};
            foreach(var r in fragments)
                foreach(double t in new[]{(r.From-c.SourceFrom)/d,(r.To-c.SourceFrom)/d})
                    if(t>E&&t<1-E)cuts.Add(t);
            cuts.Sort();
            for(int i=1;i<cuts.Count;i++)
            {
                double a=cuts[i-1],b=cuts[i];if(b-a<=E)continue;
                double mid=c.SourceFrom+d*(a+b)/2;
                var mode=fragments.LastOrDefault(r=>mid>=r.From&&mid<=r.To)?.Mode??Visibility(w);
                if(mode==ModelWeldVisibility.Suppressed||mode==ModelWeldVisibility.VisibleOnly&&c.Hidden)continue;
                var piece=c.Piece(a,b);
                if(mode==ModelWeldVisibility.Visible)piece.Hidden=false;
                else if(mode==ModelWeldVisibility.Hidden)piece.Hidden=true;
                yield return piece;
            }
        }
        static void EmitChainStrokes(CurveChain chain,ViewWeldOverlay w,double scale,List<WeldStroke> strokes,bool includeHiddenModel)
        {
            double L=chain.TotalLength;
            if(L<=1e-6)return;
            bool model=ModelWelds.IsModelSource(w.SourceKey);
            bool hidden=w.Style==ViewWeldStyle.Hidden||(model?chain.Hidden:w.IsHidden);
            double start=0,end=0;
            bool trimStart=model&&!chain.Closed&&chain.Segments[0].WeldObstacleStart;
            bool trimEnd=model&&!chain.Closed&&chain.Segments.Last().WeldObstacleEnd;
            if(!includeHiddenModel)
            {
                if(trimStart)start=w.ObstacleClearanceMm??0;
                if(trimEnd)end=w.ObstacleClearanceMm??0;
            }
            double available=L-start-end;
            if(available<=1e-6)return;
            if(w.Style==ViewWeldStyle.Site)
            {
                double r=Math.Min(0.45*scale,Math.Max(0.4,available/4));
                if(model)r=Math.Min(r,available/Math.Sqrt(2));
                double step=Math.Max(r*3.6,1e-3);
                int count=Math.Max(1,Math.Min(500,(int)Math.Round(available/step)));
                // Entire X, not only its center, must clear the obstacle.
                double margin=r/Math.Sqrt(2);
                double first=model?start+margin:start,last=model?L-end-margin:L-end;
                if(last<first)return;
                // The normal projection of each 45-degree stroke is r/sqrt(2).
                // Place its near endpoints directly on the selected straight edge;
                // only the explicitly requested OffsetMm may introduce clearance.
                for(int i=0;i<count;i++)
                {
                    if(hidden&&i%6>=3)continue;
                    SampleAt(chain,Math.Max(first,Math.Min(last,start+available*(i+0.5)/count)),out var px,out var py,out var tx,out var ty,out var sampled);
                    int sideSign=SideAt(w,sampled,tx,ty);
                    double nx=-ty,ny=tx;
                    px+=nx*w.OffsetMm;py+=ny*w.OffsetMm;
                    double off=sideSign*r*0.7071067811865476;
                    double cx=px+nx*off,cy=py+ny*off;
                    double d1x=(tx+nx)*r*0.7071067811865476,d1y=(ty+ny)*r*0.7071067811865476;
                    double d2x=(tx-nx)*r*0.7071067811865476,d2y=(ty-ny)*r*0.7071067811865476;
                    strokes.Add(new WeldStroke{X0=cx-d1x,Y0=cy-d1y,X1=cx+d1x,Y1=cy+d1y,Hidden=hidden,WeldId=w.Id});
                    strokes.Add(new WeldStroke{X0=cx-d2x,Y0=cy-d2y,X1=cx+d2x,Y1=cy+d2y,Hidden=hidden,WeldId=w.Id});
                }
            }
            else
            {
                double tickLen=Math.Min(1.1*scale,Math.Max(0.8,available/2));
                double step=Math.Max(0.75*scale,1e-3);
                int count=Math.Max(2,Math.Min(600,(int)Math.Floor(available/step)+1));
                for(int i=0;i<count;i++)
                {
                    if(hidden&&i%6>=3)continue;
                    SampleAt(chain,start+available*(i+0.5)/count,out var px,out var py,out var tx,out var ty,out var sampled);
                    int sideSign=SideAt(w,sampled,tx,ty);
                    double nx=-ty,ny=tx;
                    px+=nx*w.OffsetMm;py+=ny*w.OffsetMm;
                    if(sideSign==0)
                    {
                        double h=tickLen*0.6;
                        strokes.Add(new WeldStroke{X0=px-nx*h,Y0=py-ny*h,X1=px+nx*h,Y1=py+ny*h,Hidden=hidden,WeldId=w.Id});
                    }
                    else
                    {
                        double dx=nx*sideSign*tickLen,dy=ny*sideSign*tickLen;
                        strokes.Add(new WeldStroke{X0=px,Y0=py,X1=px+dx,Y1=py+dy,Hidden=hidden,WeldId=w.Id});
                    }
                }
            }
        }
        public static List<WeldStroke> Build(IEnumerable<ParametricProjection.Curve2> baseCurves,IEnumerable<ViewWeldOverlay> welds,double annotationScale,out int unmatched,AssemblyMark mark=null,IEnumerable<Guid> omittedInstances=null,bool includeHiddenModel=false,Action<ViewWeldOverlay,string> reportFailure=null,Action<ViewWeldOverlay> reportNoProjection=null)
        {
            var list=(welds??Enumerable.Empty<ViewWeldOverlay>()).ToList();
            foreach(var w in list)Validate(w);
            double scale=annotationScale>0&&Guard.Finite(annotationScale)?annotationScale:20;
            var curves=(baseCurves??Enumerable.Empty<ParametricProjection.Curve2>()).Where(ViewLineOverrides.HasSource).ToList();
            var strokes=new List<WeldStroke>();
            unmatched=0;
            var lifecycle=new AnnotationLifecycle(mark,list,omittedInstances);
            foreach(var stored in list)
            {
                if(stored.SectionOnly)continue;
                var state=lifecycle.Weld(stored);
                if(state!=AnnotationReferenceState.Active)
                {
                    if(state==AnnotationReferenceState.Lost){unmatched++;reportFailure?.Invoke(stored,"Утрачена ссылка на деталь или соединение.");}
                    continue;
                }
                if(!WeldBounds.TryResolve(stored,curves,mark,out var w,out var reason))
                {unmatched++;reportFailure?.Invoke(stored,reason);continue;}
                var matched=new List<ParametricProjection.Curve2>();
                foreach(var c in curves)
                {
                    if(c.InstanceId!=w.InstanceId||!string.Equals(c.SourceKey,w.SourceKey,StringComparison.Ordinal))continue;
                    double lo=Math.Min(c.SourceFrom,c.SourceTo),hi=Math.Max(c.SourceFrom,c.SourceTo);
                    double ovLo=Math.Max(lo,w.From),ovHi=Math.Min(hi,w.To);
                    if(ovHi-ovLo<=E)continue;
                    double d=c.SourceTo-c.SourceFrom;
                    double t0=(ovLo-c.SourceFrom)/d,t1=(ovHi-c.SourceFrom)/d;
                    double a=Math.Max(0,Math.Min(t0,t1)),b=Math.Min(1,Math.Max(t0,t1));
                    if(b-a<=E)continue;
                    var piece=c.Piece(a,b);
                    // Normalize Hidden/Cut flags so contiguous sub-pieces merge into one smooth chain.
                    if(!ModelWelds.IsModelSource(w.SourceKey))piece.Hidden=false;
                    piece.Cut=false;
                    matched.Add(piece);
                }
                if(matched.Count==0)
                {
                    // A valid, resolved physical seam may be parallel to the
                    // viewing direction, clipped by the section plane or have
                    // no longitudinal image. This is not a broken edge binding.
                    if(ModelWelds.IsModelSource(w.SourceKey)&&w.ConnectionRuleId!=Guid.Empty&&mark!=null&&stored.StartBoundary==null&&stored.EndBoundary==null)
                    {reportNoProjection?.Invoke(stored);continue;}
                    unmatched++;reportFailure?.Invoke(stored,"Не найдена исходная кромка или диапазон шва на виде.");continue;
                }
                // Coincident forward/back projections of the same physical seam are drawn once.
                if(ModelWelds.IsModelSource(w.SourceKey))matched=matched.GroupBy(c=>{
                    var a=Tuple.Create(Math.Round(c.X0,5),Math.Round(c.Y0,5));var b=Tuple.Create(Math.Round(c.X1,5),Math.Round(c.Y1,5));
                    return a.Item1<b.Item1||a.Item1==b.Item1&&a.Item2<=b.Item2?Tuple.Create(a,b):Tuple.Create(b,a);
                }).Select(g=>g.OrderBy(c=>c.Hidden).First()).ToList();
                if(ModelWelds.IsModelSource(w.SourceKey))matched=matched.SelectMany(c=>VisibilityPieces(c,w,includeHiddenModel)).ToList();
                foreach(var chain in ViewLineOverrides.Chain(matched))
                    EmitChainStrokes(chain,w,scale,strokes,includeHiddenModel);
            }
            return strokes;
        }
    }
}
