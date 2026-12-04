using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using KotNode.Core;
namespace KotNode.AutoCAD
{
    internal static class WeldContext
    {
        internal sealed class Source {internal AssemblyViews.Entry Owner;internal ViewWeldOverlay Weld;internal ViewWeldOverlay OriginalWeld;internal AnnotationRuleMember RuleMember;}
        internal sealed class Hit {internal AssemblyViews.Entry Displayed;internal Source Source;internal double Distance;}
        internal static List<Source> Sources(Database db,Transaction tr,AssemblyMark mark,AssemblyViews.Entry current=null)
        {
            var views=AssemblyViews.Find(db,tr,mark).Where(e=>!e.Data.ManualSnapshot&&e.Data.ParametricPrototype).ToList();
            if(current!=null){views.RemoveAll(e=>e.Data.Id==current.Data.Id);views.Insert(0,current);}
            return views.SelectMany(e=>{
                var members=AnnotationRules.Members(e.Data.AnnotationRules).ToDictionary(m=>m.Id);
                return All(mark,e.Data).Select(w=>{
                    members.TryGetValue(w.Id,out var member);
                    return new Source{Owner=e,Weld=w,RuleMember=member,
                        OriginalWeld=member!=null&&(member.Content==null||member.Baseline==null)?KotNode.Core.Json.Copy(w):null};
                });
            }).ToList();
        }
        internal static IEnumerable<ViewWeldOverlay> All(AssemblyMark mark,AssemblyViews.ViewData data)
            =>(data.Welds??new List<ViewWeldOverlay>()).Concat(AnnotationRules.Expand(mark,data.Id,data.AnnotationRules,false).Welds);
        internal static void Capture(Source source)
        {
            if(source.RuleMember==null)return;
            if(source.RuleMember.Content==null||source.RuleMember.Baseline==null)
            {
                if(source.OriginalWeld==null)throw new InvalidOperationException("Отсутствует исходное изображение шва для сохранения индивидуальных правок.");
                source.RuleMember.Content=new AnnotationTemplate{Weld=KotNode.Core.Json.Copy(source.OriginalWeld)};
                source.RuleMember.Baseline=KotNode.Core.Json.Copy(source.RuleMember.Content);
            }
            source.RuleMember.Content.Weld=KotNode.Core.Json.Copy(source.Weld);
            AnnotationRules.CaptureEdits(source.Owner.Data.AnnotationRules);
        }
        internal static bool RegisterExisting(Database db,Transaction tr,AssemblyMark mark)
        {
            bool changed=false;
            foreach(var group in Sources(db,tr,mark).GroupBy(s=>s.Owner.Data.Id))
            {
                bool viewChanged=false;
                foreach(var source in group)
                {
                    int count=mark.WeldDefinitions?.Count??0;var old=source.Weld.DefinitionId;
                    WeldCatalog.Register(mark,source.Weld);
                    viewChanged|=old!=source.Weld.DefinitionId;changed|=viewChanged||(mark.WeldDefinitions?.Count??0)!=count;
                }
                if(viewChanged)AssemblyViews.Save(group.First().Owner.Reference,tr,group.First().Owner.Data);
            }
            return changed;
        }
        internal static List<ViewWeldOverlay> Effective(AssemblyMark mark,IEnumerable<Source> sources)
        {
            var result=new List<ViewWeldOverlay>();var raw=new Dictionary<Tuple<Guid,bool>,List<ParametricProjection.Curve2>>();
            var lifecycle=new AnnotationLifecycle(mark);
            foreach(var source in sources.GroupBy(s=>s.Weld.Id).Select(g=>g.First()))
            {
                var weld=WeldCatalog.Effective(mark,source.Weld);
                // Keep dormant definitions available to leader dependency resolution.
                // Their geometry builders suppress them until the cell returns.
                if(lifecycle.Weld(weld)==AnnotationReferenceState.Dormant)
                {result.Add(weld);continue;}
                if(weld.StartBoundary!=null||weld.EndBoundary!=null)
                {
                    bool spatial=ModelWelds.IsModelSource(weld.SourceKey)||ModelWelds.IsModelSource(weld.StartBoundary?.Edge?.SourceKey)||ModelWelds.IsModelSource(weld.EndBoundary?.Edge?.SourceKey);
                    var key=Tuple.Create(source.Owner.Data.Id,spatial);
                    if(!raw.TryGetValue(key,out var curves))
                    {
                        // The physical fragment also feeds other sections. Resolve bounds
                        // against the complete active model if its source view omits a participant.
                        var sourceData=source.Owner.Data;
                        if(sourceData.IncludedPartIds!=null)
                        {sourceData=KotNode.Core.Json.Copy(sourceData);sourceData.IncludedPartIds=null;sourceData.SinglePartDetail=false;}
                        curves=ParametricViewDrawing.ComputeRawCurves(mark,sourceData,spatial);
                        raw.Add(key,curves);
                    }
                    if(!WeldBounds.TryResolve(weld,curves,mark,out weld))continue;
                }
                result.Add(weld);
            }
            return result;
        }
        internal static List<WeldCutPatch> Patches(AssemblyMark mark,AssemblyViews.ViewData data,IList<ParametricProjection.Curve2> raw,IEnumerable<ViewWeldOverlay> all)
        {
            var omitted=AnnotationViewContext.OmittedInstances(mark,data.IncludedPartIds);
            var lifecycle=new AnnotationLifecycle(mark,all,omitted);
            var patches=data.IsSection?WeldSections.Build(ViewComposition.Scene(mark,data.IncludedPartIds,data.SinglePartDetail),AssemblyViews.ResolveFrame(mark,data),all.Where(w=>lifecycle.Weld(w)==AnnotationReferenceState.Active)):new List<WeldCutPatch>();
            var local=All(mark,data).Select(w=>WeldCatalog.Effective(mark,w)).ToList();
            {
                var frame=AssemblyViews.ResolveFrame(mark,data);
                Func<Vector3,Vector3,List<Tuple<double,double,bool>>> visibility=null;
                foreach(var group in local.Where(w=>w.ConnectionRuleId!=Guid.Empty&&w.SourceKey==ModelWelds.Source(w.ConnectionRuleId)&&w.ShowInSections!=false&&ViewWelds.Visibility(w)!=ModelWeldVisibility.Suppressed)
                    .GroupBy(w=>w.ConnectionRuleId))
                {
                    var rule=mark.WeldConnectionRules.First(r=>r.Id==group.Key);
                    var pairs=WeldConnections.Resolve(mark,rule).Where(c=>c.Path!=null&&!omitted.Contains(c.PrimaryId)&&!omitted.Contains(c.SecondaryId)).ToDictionary(c=>c.Id);
                    foreach(var weld in group)
                        if(pairs.TryGetValue(weld.ConnectionId,out var pair))
                        {
                            var cut=data.IsSection?WeldSections.ModelSection(pair.Path,frame,weld).ToList():new List<WeldCutPatch>();
                            patches.AddRange(cut);
                            if(cut.Count==0&&(!data.IsSection||data.FullCut))
                            {
                                if(visibility==null)visibility=ParametricViewDrawing.VisibilityFor(mark,data,frame);
                                patches.AddRange(WeldSections.ModelEndView(pair.Path,frame,weld,visibility,data.IsSection));
                            }
                        }
                }
            }
            patches.AddRange(WeldSections.BuildLocal(raw,local,out _,mark,omitted));
            return patches;
        }
        internal static Hit Pick(Database db,Transaction tr,AssemblyMark mark,Point3d world,double tolerance,bool includeHiddenRoots=false)
        {
            using(var batch=WeldConnections.BeginReadBatch(mark))
            using(var projection=ParametricViewDrawing.BeginBatch(mark))
            {
            var sources=Sources(db,tr,mark);var all=Effective(mark,sources);Hit best=null,rootBest=null;
            foreach(var view in AssemblyViews.Find(db,tr,mark).Where(v=>v.Data.ParametricPrototype&&!v.Data.ManualSnapshot))
            {
                var local=world.TransformBy(view.Reference.BlockTransform.Inverse());
                var raw=ParametricViewDrawing.ComputeRawCurves(mark,view.Data);
                Action<Guid,double> consider=(id,d)=>{
                    if(d>tolerance||(best!=null&&d>best.Distance))return;
                    var source=sources.FirstOrDefault(s=>s.Owner.Data.Id==view.Data.Id&&s.Weld.Id==id)??sources.FirstOrDefault(s=>s.Weld.Id==id);
                    if(source!=null)best=new Hit{Displayed=view,Source=source,Distance=d};
                };
                foreach(var w in All(mark,view.Data).Select(w=>WeldCatalog.Effective(mark,w)))
                    foreach(var s in ViewWelds.Build(raw,new[]{w},view.Data.AnnotationScale,out _,mark))
                        consider(w.Id,ViewLineOverrides.DistanceToCurve(new ParametricProjection.Curve2{X0=s.X0,Y0=s.Y0,X1=s.X1,Y1=s.Y1},local.X,local.Y,out _,out _,out _));
                // Only the edit command can pick a suppressed seam via its raw
                // projected root; ordinary picking/deletion still sees drawn symbols.
                if(includeHiddenRoots)
                    foreach(var source in sources.Where(s=>s.Owner.Data.Id==view.Data.Id&&ModelWelds.IsModelSource(s.Weld.SourceKey)))
                    foreach(var curve in raw.Where(c=>c.InstanceId==source.Weld.InstanceId&&c.SourceKey==source.Weld.SourceKey))
                    {
                        double d=ViewLineOverrides.DistanceToCurve(curve,local.X,local.Y,out _,out _,out _);
                        if(d<=tolerance&&(rootBest==null||d<rootBest.Distance))rootBest=new Hit{Displayed=view,Source=source,Distance=d};
                    }
                foreach(var patch in WeldSections.Display(Patches(mark,view.Data,raw,all),all,view.Data.AnnotationScale,mark.WeldSectionMinimumPaperMm??0))consider(patch.WeldId,WeldSections.Distance(patch,local.X,local.Y));
            }
            return best??rootBest;
            }
        }
    }
}
