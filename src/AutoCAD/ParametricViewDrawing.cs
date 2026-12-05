using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using KotNode.Core;

namespace KotNode.AutoCAD
{
    internal static class ParametricViewDrawing
    {
        [ThreadStatic] static ProjectionBatch current;
        internal sealed class ProjectionBatch : IDisposable
        {
            internal AssemblyMark Mark;
            internal ProjectionBatch Previous,Shared;
            internal readonly Dictionary<string,ParametricProjection.Result> Results=new Dictionary<string,ParametricProjection.Result>();
            internal readonly Dictionary<string,Func<Vector3,Vector3,List<Tuple<double,double,bool>>>> Visibility=new Dictionary<string,Func<Vector3,Vector3,List<Tuple<double,double,bool>>>>();
            internal int Hits;
            internal int Projections=>Shared.Results.Count;
            internal int CacheHits=>Shared.Hits;
            internal ProjectionBatch(AssemblyMark mark)
            {
                Mark=mark;Previous=current;Shared=Previous!=null&&ReferenceEquals(Previous.Mark,mark)?Previous.Shared:this;current=this;
            }
            public void Dispose(){if(ReferenceEquals(current,this))current=Previous;}
        }
        internal static ProjectionBatch BeginBatch(AssemblyMark mark)=>new ProjectionBatch(mark);
        static ProjectionBatch Batch(AssemblyMark mark)=>current!=null&&ReferenceEquals(current.Mark,mark)?current.Shared:null;
        static string GeometryKey(AssemblyViews.ViewData data,RigidPlacement frame)
            =>data.Id.ToString("N")+":"+data.IsSection+":"+data.FullCut+":"+data.SinglePartDetail+":"+KotNode.Core.Json.Write(frame)+":"+
                (data.IncludedPartIds==null?"all":string.Join(",",data.IncludedPartIds.OrderBy(x=>x)));
        internal static Func<Vector3,Vector3,List<Tuple<double,double,bool>>> VisibilityFor(AssemblyMark mark,AssemblyViews.ViewData data,RigidPlacement frame)
        {
            var batch=Batch(mark);
            if(batch==null)return ModelWelds.CreateVisibility(ViewComposition.Scene(mark,data.IncludedPartIds,data.SinglePartDetail),frame,data.IsSection);
            var key=GeometryKey(data,frame);
            if(!batch.Visibility.TryGetValue(key,out var visibility))
            {
                visibility=ModelWelds.CreateVisibility(ViewComposition.Scene(mark,data.IncludedPartIds,data.SinglePartDetail),frame,data.IsSection);
                batch.Visibility.Add(key,visibility);
            }
            return visibility;
        }
        internal const string LineSourceTag="KOTNODE_LINE_SOURCE_1";
        internal static ParametricProjection.Curve2 Source(Transaction tr,Entity entity)
        {
            if(entity==null||entity.ExtensionDictionary.IsNull)return null;
            return AssemblyDrawing.Read<ParametricProjection.Curve2>((DBDictionary)tr.GetObject(entity.ExtensionDictionary,OpenMode.ForRead),LineSourceTag,tr);
        }
        internal static Curve CreateEntity(ParametricProjection.Curve2 c)
        {
            if(!c.Circular)return new Line(new Point3d(c.X0,c.Y0,0),new Point3d(c.X1,c.Y1,0));
            var center=new Point3d(c.X0,c.Y0,0);
            if(c.Sweep>=2*Math.PI-1e-9)return new Circle(center,Vector3d.ZAxis,c.Radius);
            return new Arc(center,Vector3d.ZAxis,c.Radius,c.Start,c.Start+c.Sweep);
        }
        internal static Curve CreateEntity(CurveChain chain)
        {
            if(chain.Segments.Count==1)return CreateEntity(chain.Segments[0]);
            int count=chain.Closed?chain.Segments.Count:chain.Segments.Count+1;
            var poly=new Polyline(count);
            try
            {
                for(int i=0;i<chain.Segments.Count;i++)
                {
                    var s=chain.Segments[i];
                    poly.AddVertexAt(i,new Point2d(s.X0,s.Y0),0,0,0);
                }
                if(!chain.Closed)
                {
                    var last=chain.Segments[chain.Segments.Count-1];
                    poly.AddVertexAt(chain.Segments.Count,new Point2d(last.X1,last.Y1),0,0,0);
                }
                poly.Closed=chain.Closed;
                poly.Plinegen=true;
                return poly;
            }
            catch {poly.Dispose();throw;}
        }
        internal static List<CurveChain> ComputeChains(AssemblyMark mark,AssemblyViews.ViewData data)
        {
            var raw=ComputeResult(mark,data).Curves;
            var omitted=AnnotationViewContext.OmittedInstances(mark,data.IncludedPartIds);
            var rules=AnnotationRules.Expand(mark,data.Id,data.AnnotationRules,false);
            return ViewLineOverrides.Chain(ViewLineOverrides.Apply(raw,rules.Lines.Concat(data.LineOverrides??new List<ViewLineOverride>()),data.Hidden,out _,mark,omitted));
        }
        internal static List<ViewAnchor> Anchors(AssemblyViews.ViewData d)
        {
            var result=new List<ViewAnchor>();
            foreach(var dim in d.Dimensions??new List<ViewDimension>()){result.AddRange(ArrayAnnotations.Anchors(dim));}
            foreach(var weld in d.Welds??new List<ViewWeldOverlay>()){result.Add(weld.StartBoundary?.Edge);result.Add(weld.EndBoundary?.Edge);}
            foreach(var item in d.Breaks??new List<ViewBreak>()){result.Add(item.A);result.Add(item.B);}
            foreach(var leader in d.Leaders??new List<ViewLeader>()){result.Add(leader.Target);result.AddRange(leader.ExtraTargets??new List<ViewAnchor>());}
            foreach(var axis in d.Axes??new List<ViewAxisMark>()){result.Add(axis.Center);result.Add(axis.End);}
            foreach(var callout in d.SectionCallouts??new List<ViewSectionCallout>()){result.Add(callout.Start);result.Add(callout.End);}
            result.AddRange((d.AnnotationRules??new List<AnnotationRule>()).SelectMany(r=>r.Template.Anchors()));
            result.AddRange(result.Where(a=>a?.Secondary!=null).Select(a=>a.Secondary).ToList());
            return result;
        }
        internal static List<ParametricProjection.Curve2> ComputeRawCurves(AssemblyMark mark,AssemblyViews.ViewData data,bool includeModelWelds=true)
        {
            var curves=ComputeResult(mark,data).Curves;
            if(includeModelWelds)curves.AddRange(ModelCurves(mark,data));
            return curves;
        }

        static IEnumerable<ParametricProjection.Curve2> ModelCurves(AssemblyMark mark,AssemblyViews.ViewData data)
        {
            var presentations=new HashSet<Guid>((data.AnnotationRules??new List<AnnotationRule>())
                .Where(r=>AnnotationRules.IsModelPresentation(r)&&r.ModelPresentationDisabled!=true).Select(r=>r.ConnectionRuleId));
            if(presentations.Count==0)yield break;
            var frame=AssemblyViews.ResolveFrame(mark,data);
            var visibility=VisibilityFor(mark,data,frame);
            var omitted=new HashSet<Guid>(AnnotationViewContext.OmittedInstances(mark,data.IncludedPartIds));
            foreach(var rule in mark.WeldConnectionRules.Where(r=>r.ModelPath!=null&&presentations.Contains(r.Id)))
            {
            bool traced=false;
            foreach(var pair in WeldConnections.Resolve(mark,rule))
            {
                if(pair.State!=AnnotationReferenceState.Active||omitted.Contains(pair.PrimaryId)||omitted.Contains(pair.SecondaryId))continue;
                var path=pair.Path;
                var instance=mark.Instances.Single(i=>i.Id==pair.PrimaryId);
                var part=mark.Parts.Single(x=>x.Id==instance.PartId);
                double barRadius=part.Kind==PartKind.Rebar?part.Rebar.Diameter/2:0;
                var projected=ModelWelds.Project(path,frame,data.IsSection,pair.PrimaryId,rule.Id,visibility,barRadius,data.FullCut).ToList();
                if(!traced)
                {
                    traced=true;
                    Diagnostics.Step("3D-шов "+data.Name+"; "+part.Kind+"; "+rule.ModelPath.FaceKey+
                        "; участков="+path.Count+"; контуров стержня="+path.Count(s=>s.BarOutlineA!=null)+
                        "; проекций="+projected.Count+"; разрез="+data.IsSection+"; полный="+data.FullCut+"; dot="+(path.Count==0?0:Math.Abs((new Vector3d(path[0].PlateNormal.X,path[0].PlateNormal.Y,path[0].PlateNormal.Z)).DotProduct((new Vector3d(frame.AxisX.X,frame.AxisX.Y,frame.AxisX.Z)).CrossProduct(new Vector3d(frame.AxisY.X,frame.AxisY.Y,frame.AxisY.Z))))));
                }
                foreach(var c in projected)yield return c;
            }
            }
        }
        static ParametricProjection.Result ComputeResult(AssemblyMark mark,AssemblyViews.ViewData data)
        {
            var frame=AssemblyViews.ResolveFrame(mark,data);
            var batch=Batch(mark);
            string key=batch==null?null:GeometryKey(data,frame);
            ParametricProjection.Result geometry;
            if(batch!=null&&batch.Results.TryGetValue(key,out geometry))batch.Hits++;
            else
            {
                geometry=ParametricProjection.BuildStable(ViewComposition.Scene(mark,data.IncludedPartIds,data.SinglePartDetail),frame,data.IsSection,true);
                if(batch!=null)batch.Results.Add(key,geometry);
            }
            // Never append weld curves to the cached projection or replace its
            // collections with user-edited geometry.
            var result=new ParametricProjection.Result{Curves=new List<ParametricProjection.Curve2>(geometry.Curves),Sections=new List<ParametricProjection.SectionArea>(geometry.Sections),CoincidentSources=geometry.CoincidentSources};
            var stable=result.Curves;
            var anchors=Anchors(data);
            if(ViewReferenceMigration.Needed(data.LineOverrides,data.Welds,anchors))
            {
                // Reconstruct legacy reference geometry without unrelated new shape
                // types that used to switch the whole scene to a different engine.
                var legacy=KotNode.Core.Json.Copy(ViewComposition.Scene(mark,data.IncludedPartIds,data.SinglePartDetail));
                legacy.Instances.RemoveAll(i=>{var p=legacy.Parts.Single(x=>x.Id==i.PartId);return p.Kind!=PartKind.Pipe&&p.Kind!=PartKind.RectangularPlate;});
                var old=ParametricProjection.Build(legacy,frame,data.IsSection,true).Curves;
                var lines=ViewReferenceMigration.Lines(data.LineOverrides,old,stable);
                var welds=ViewReferenceMigration.Welds(data.Welds,old,stable);
                // Work on copies: a rejected migration must not partially alter data.
                var copies=anchors.Select(x=>x==null?null:KotNode.Core.Json.Copy(x)).ToList();
                foreach(var anchor in copies)ViewReferenceMigration.Anchor(anchor,old,stable);
                data.LineOverrides=lines;data.Welds=welds;
                for(int i=0;i<anchors.Count;i++)if(anchors[i]!=null)
                {anchors[i].SourceKey=copies[i].SourceKey;anchors[i].Param=copies[i].Param;}
            }
            return result;
        }
        internal static ObjectId Build(Database db,Transaction tr,AssemblyMark mark,AssemblyViews.ViewData data,Func<Guid,string> viewNameLookup=null,List<ParametricProjection.Curve2> rawOut=null)
        {
            // Compute and validate everything before adding drawing objects.
            if(data.Dimensions?.Any(d=>d.AngularByLines)==true||data.AnnotationRules?.Any(r=>r.Template?.Dimension?.AngularByLines==true)==true)mark.Schema=Math.Max(mark.Schema,33);
            if((data.AnnotationRules?.Count??0)>0)mark.Schema=Math.Max(mark.Schema,data.AnnotationRules.Any(r=>r.Schema==2)?31:30);
            var rules=AnnotationRules.Expand(mark,data.Id,data.AnnotationRules,false);
            if(Anchors(data).Any(a=>a?.Kind==ViewAnchorKind.EdgeMidline))mark.Schema=Math.Max(mark.Schema,29);
            if(data.LineOverrides?.Any(r=>r.Scope!=ViewLineScope.Legacy)==true)mark.Schema=Math.Max(mark.Schema,20);
            if(data.Welds?.Any(w=>w.StartBoundary!=null||w.EndBoundary!=null||w.MinimumSectionSizePaperMm.HasValue)==true)mark.Schema=Math.Max(mark.Schema,25);
            if(data.Welds?.Any(w=>w.ReverseBoundaryLabels||w.StartBoundary?.ExtendEdge==true||w.EndBoundary?.ExtendEdge==true)==true)mark.Schema=Math.Max(mark.Schema,26);
            var result=ComputeResult(mark,data);
            var rawCurves=result.Curves;
            var omitted=AnnotationViewContext.OmittedInstances(mark,data.IncludedPartIds);

            var lineRules=rules.Lines.Concat(data.LineOverrides??new List<ViewLineOverride>()).ToList();
            var lineMatches=new List<bool>();
            data.LineOverridesWithoutProjection=0;data.InactiveLineSegments=0;
            var coincidentLines=new HashSet<ViewLineOverride>();
            result.Curves=ViewLineOverrides.Apply(rawCurves,lineRules,data.Hidden,out var unmatched,mark,omitted,lineMatches,
                result.CoincidentSources,r=>{data.LineOverridesWithoutProjection++;coincidentLines.Add(r);},
                r=>{data.InactiveLineSegments++;coincidentLines.Add(r);});
            data.UnmatchedLineOverrides=unmatched;
            if(rawCurves.Count==0)throw new InvalidOperationException("Параметрическое представление пустое: проверьте направление и секущую плоскость.");
            var chains=ProjectionDisplay.Chains(result.Curves,c=>CadPalette.CurveLayer(mark,c.InstanceId,c.Hidden,c.Cut));
            rawCurves.AddRange(ModelCurves(mark,data));
            if(rawOut!=null){rawOut.Clear();rawOut.AddRange(rawCurves);}
            double scale=data.AnnotationScale>0?data.AnnotationScale:20;
            var localWelds=(data.Welds??new List<ViewWeldOverlay>()).Concat(rules.Welds).Select(w=>WeldCatalog.Effective(mark,w)).ToList();
            var allWelds=WeldContext.Effective(mark,WeldContext.Sources(db,tr,mark,new AssemblyViews.Entry{Data=data}));
            var sectionWelds=WeldContext.Patches(mark,data,rawCurves,allWelds);
            var cutIds=new HashSet<Guid>(sectionWelds.Select(p=>p.WeldId));
            var longitudinal=localWelds.Where(w=>!cutIds.Contains(w.Id)||w.SourceKey!=ModelWelds.Source(w.ConnectionRuleId));
            data.RebuildIssues=new List<string>(rules.LostDetails);
            var lineLifecycle=new AnnotationLifecycle(mark,null,omitted);
            foreach(var line in lineRules.Where((r,i)=>!lineMatches[i]&&lineLifecycle.Instance(r.InstanceId)==AnnotationReferenceState.Active))
            {
                if(data.RebuildIssues.Count>=200)break;
                if(coincidentLines.Contains(line))continue;
                var instance=mark.Instances.FirstOrDefault(i=>i.Id==line.InstanceId);
                var part=instance==null?null:mark.Parts.FirstOrDefault(p=>p.Id==instance.PartId);
                data.RebuildIssues.Add("Линия "+(part?.Name??"Деталь")+"; "+line.InstanceId.ToString("N").Substring(0,8)+
                    "; "+line.Mode+" / "+line.Scope+"; "+line.SourceKey+": не найден исходный участок с выбранным состоянием.");
            }
            data.WeldsWithoutProjection=0;
            Action<ViewWeldOverlay,string> report=(w,reason)=>{
                if(data.RebuildIssues.Count>=200)return;
                var part=mark.Instances.FirstOrDefault(i=>i.Id==w.InstanceId);
                var name=part==null?"Деталь":mark.Parts.FirstOrDefault(p=>p.Id==part.PartId)?.Name??"Деталь";
                data.RebuildIssues.Add("Шов "+name+"; "+(w.ConnectionSlotKey??"2D")+"; "+w.Id.ToString("N").Substring(0,8)+": "+reason);
            };
            var weldStrokes=ViewWelds.Build(rawCurves,longitudinal,scale,out var unmatchedWelds,mark,omitted,reportFailure:report,
                reportNoProjection:w=>data.WeldsWithoutProjection++);
            data.UnmatchedWelds=unmatchedWelds;
            WeldSections.BuildLocal(rawCurves,localWelds,out var unmatchedLocalWelds,mark,omitted);
            data.UnmatchedWelds+=unmatchedLocalWelds;
            if(unmatchedLocalWelds>0&&data.RebuildIssues.Count<200)data.RebuildIssues.Add("Не разрешены привязки локальных швов сечения: "+unmatchedLocalWelds);
            var axisStrokes=ViewAnnotations.BuildAxes((data.Axes??new List<ViewAxisMark>()).Concat(rules.Axes),rawCurves,scale,out var unmatchedAxes,mark,omitted);
            data.UnmatchedAnnotations=unmatchedAxes+rules.LostRules;
            var table=(BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForWrite);
            var block=new BlockTableRecord{Name="NA_PARAM_VIEW_"+Guid.NewGuid().ToString("N"),Units=UnitsValue.Millimeters};
            var id=table.Add(block);tr.AddNewlyCreatedDBObject(block,true);
            double globalScale=db.Ltscale>1e-6?db.Ltscale:1;
            var types=(LinetypeTable)tr.GetObject(db.LinetypeTableId,OpenMode.ForRead);
            var dashed=types["NA_DASHED"];var continuous=types["Continuous"];
            double period=((LinetypeTableRecord)tr.GetObject(dashed,OpenMode.ForRead)).PatternLength;
            if(period<=1e-6)period=6;
            foreach(var chain in chains)
                using(var curve=CreateEntity(chain))
                {
                    var layer=CadPalette.CurveLayer(mark,chain.InstanceId,chain.Hidden,chain.Cut);
                    double ltScale=chain.Hidden?ViewLineOverrides.HiddenLineScale(chain.TotalLength,scale,globalScale,period):1;
                    var curveId=AssemblyViews.StoreCurve(block,tr,db,curve,layer,ltScale);
                    var entity=(Entity)tr.GetObject(curveId,OpenMode.ForWrite);
                    // Set the native linetype explicitly, even when existing DWG layers were customized.
                    entity.LinetypeId=chain.Hidden?dashed:continuous;
                    entity.LinetypeScale=ltScale;
                    if(entity is Polyline poly)poly.Plinegen=true;
                    if(chain.Segments.Count==1&&ViewLineOverrides.HasSource(chain.Segments[0]))
                    {
                        entity.CreateExtensionDictionary();
                        AssemblyDrawing.Write((DBDictionary)tr.GetObject(entity.ExtensionDictionary,OpenMode.ForRead),LineSourceTag,chain.Segments[0],tr);
                    }
                }
            foreach(var item in (data.Breaks??new List<ViewBreak>()).Concat(rules.Breaks))
            {
                var points=ViewBreaks.Build(item,rawCurves,mark,omitted);
                if(points.Count==0)
                {
                    var lifecycle=new AnnotationLifecycle(mark,null,omitted);
                    if(AnnotationLifecycle.Combine(new[]{lifecycle.Anchor(item.A),lifecycle.Anchor(item.B)})!=AnnotationReferenceState.Dormant)data.UnmatchedAnnotations++;
                    continue;
                }
                using(var poly=new Polyline(points.Count))
                {
                    for(int i=0;i<points.Count;i++)poly.AddVertexAt(i,new Point2d(points[i].X,points[i].Y),0,0,0);
                    var breakId=AssemblyViews.StoreCurve(block,tr,db,poly,CadPalette.CurveLayer(mark,item.A.InstanceId),1);
                    ((Entity)tr.GetObject(breakId,OpenMode.ForWrite)).LinetypeId=continuous;
                }
            }
            foreach(var stroke in weldStrokes)
                using(var line=new Line(new Point3d(stroke.X0,stroke.Y0,0),new Point3d(stroke.X1,stroke.Y1,0)))
                {
                    var lineId=AssemblyViews.StoreCurve(block,tr,db,line,AssemblyViews.WeldLayer,1);
                    var entity=(Entity)tr.GetObject(lineId,OpenMode.ForWrite);
                    entity.LinetypeId=continuous;
                    entity.LinetypeScale=1;
                }
            foreach(var patch in WeldSections.Display(sectionWelds,allWelds,scale,mark.WeldSectionMinimumPaperMm??0))
                for(int i=1;i<patch.Points.Count-1;i++)
                {
                    var a=patch.Points[0];var b=patch.Points[i];var c=patch.Points[i+1];
                    var solid=new Solid(new Point3d(a.X,a.Y,0),new Point3d(b.X,b.Y,0),new Point3d(c.X,c.Y,0),new Point3d(c.X,c.Y,0));
                    solid.SetDatabaseDefaults(db);solid.Layer=AssemblyViews.WeldLayer;solid.ColorIndex=256;
                    block.AppendEntity(solid);tr.AddNewlyCreatedDBObject(solid,true);
                }
            if(axisStrokes.Count>0&&types.Has("NA_CENTER"))
            {
                var centerType=types["NA_CENTER"];
                double centerPeriod=((LinetypeTableRecord)tr.GetObject(centerType,OpenMode.ForRead)).PatternLength;
                if(centerPeriod<=1e-6)centerPeriod=18;
                foreach(var ax in axisStrokes)
                    using(var line=new Line(new Point3d(ax.X0,ax.Y0,0),new Point3d(ax.X1,ax.Y1,0)))
                    {
                        double len=Math.Sqrt((ax.X1-ax.X0)*(ax.X1-ax.X0)+(ax.Y1-ax.Y0)*(ax.Y1-ax.Y0));
                        double ltScale=len>1e-6?ViewLineOverrides.HiddenLineScale(len,scale,globalScale,centerPeriod):1;
                        var lineId=AssemblyViews.StoreCurve(block,tr,db,line,ViewAnnotationDrawing.AxisLayer,ltScale);
                        var entity=(Entity)tr.GetObject(lineId,OpenMode.ForWrite);
                        entity.LinetypeId=centerType;
                        entity.LinetypeScale=ltScale;
                    }
            }
            if(data.NoHatch)return id;
            int index=0;
            foreach(var area in result.Sections)
            {
                // Native hatch boundaries; there is no generated bitmap or custom drawable.
                var hatch=new Hatch();hatch.SetDatabaseDefaults(db);hatch.Layer=AssemblyViews.HatchLayer;hatch.ColorIndex=256;
                block.AppendEntity(hatch);tr.AddNewlyCreatedDBObject(hatch,true);
                hatch.SetHatchPattern(HatchPatternType.UserDefined,"_USER");
                hatch.PatternAngle=index++%2==0?Math.PI/4:3*Math.PI/4;
                hatch.PatternSpace=2*scale;hatch.HatchStyle=HatchStyle.Normal;hatch.Associative=false;
                var boundaries=new List<ObjectId>();
                for(int i=0;i<area.Loops.Count;i++)
                {
                    var boundary=SectionHatchBoundary.Create(area.Loops[i]);
                    try
                    {
                        boundary.SetDatabaseDefaults(db);
                        boundary.Layer=AssemblyViews.CutLayer;
                        boundary.Visible=false;
                        var boundaryId=block.AppendEntity(boundary);
                        tr.AddNewlyCreatedDBObject(boundary,true);
                        boundaries.Add(boundaryId);
                        // Associative=false: AppendLoop extracts the closed geometry;
                        // temporary drawing entities are removed after evaluation.
                        hatch.AppendLoop(i==0?HatchLoopTypes.Outermost:HatchLoopTypes.Default,
                            new ObjectIdCollection(new[]{boundaryId}));
                    }
                    catch {if(boundary.ObjectId.IsNull)boundary.Dispose();throw;}
                }
                hatch.EvaluateHatch(true);
                foreach(var boundaryId in boundaries)tr.GetObject(boundaryId,OpenMode.ForWrite).Erase();
            }
            return id;
        }
    }
}
