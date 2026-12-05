using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using KotNode.Core;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
[assembly: CommandClass(typeof(KotNode.AutoCAD.AnnotationCommands))]

namespace KotNode.AutoCAD
{
    // Stage 5: Associative view annotations (dimensions, position/weld leaders, axes, section marks).
    public sealed partial class AnnotationCommands
    {
        sealed class ViewSnapContext
        {
            public AssemblyMark Mark;
            public Guid ViewId;
            public string Name;
            public double AnnotationScale;
            public Matrix3d ToWorld;
            public Matrix3d ToLocal;
            public List<CurveChain> Chains;
            public List<ParametricProjection.Curve2> RawCurves;
            public List<ViewWeldOverlay> Welds;
            public Dictionary<Guid,string> PartLabels;
        }
        static double PickTol()
        {
            try
            {
                double vs=Convert.ToDouble(AcApp.GetSystemVariable("VIEWSIZE"));
                if(vs>0&&!double.IsNaN(vs)&&!double.IsInfinity(vs))return Math.Max(3.0,vs*0.02);
            }
            catch { }
            return 15.0;
        }
        static List<ViewSnapContext> PrepareViews(Document doc)
        {
            var list=new List<ViewSnapContext>();
            bool upgraded=false;
            using(var tr=doc.Database.TransactionManager.StartTransaction())
            {
                var m=AssemblyDrawing.Load(doc.Database,tr);
                if(m==null)throw new InvalidOperationException("Создайте марку командой NANEW.");
                var refs=AssemblyDrawing.Synchronize(doc.Database,tr,m);
                var sig=AssemblyViews.Signature(m);
                foreach(var entry in AssemblyViews.Find(doc.Database,tr,m))
                {
                    if(entry.Data.ManualSnapshot||string.IsNullOrEmpty(entry.Data.GeneratedChildHandle))continue;
                    if(entry.Data.SourceHash!=sig)continue;
                    if(entry.Data.GeneratorRevision!=AssemblyViews.Revision)
                    {
                        try{AssemblyViews.Rebuild(doc.Database,tr,m,refs,entry);upgraded=true;}
                        catch{continue;}
                    }
                    var world=entry.Reference.BlockTransform;
                    list.Add(new ViewSnapContext
                    {
                        Mark=m,ViewId=entry.Data.Id,Name=entry.Data.Name,
                        AnnotationScale=entry.Data.AnnotationScale>0?entry.Data.AnnotationScale:20,
                        ToWorld=world,ToLocal=world.Inverse(),
                        RawCurves=ParametricViewDrawing.ComputeRawCurves(m,entry.Data),
                        Chains=ParametricViewDrawing.ComputeChains(m,entry.Data),
                        Welds=entry.Data.Welds??new List<ViewWeldOverlay>(),
                        PartLabels=m.Instances.ToDictionary(i=>i.Id,i=>{var part=m.Parts.Single(p=>p.Id==i.PartId);return part.Name+(string.IsNullOrWhiteSpace(part.Position)?"":" (поз. "+part.Position+")");})
                    });
                }
                if(upgraded)AssemblyDrawing.Save(doc.Database,tr,m);
                tr.Commit();
            }
            if(upgraded){doc.TransactionManager.QueueForGraphicsFlush();doc.Editor.Regen();}
            if(list.Count==0)throw new InvalidOperationException("Нет актуальных параметрических видов. Создайте или обновите вид (NAUPDATEVIEWS).");
            return list;
        }
        static bool PickAnchor(Editor ed,List<ViewSnapContext> views,string prompt,bool preferCenter,ref ViewSnapContext locked,out AnchorSnap snap,bool circlesOnly=false,bool arrayRoles=true)
        {
            snap=null;
            var p=ed.GetPoint("\n"+prompt);
            if(p.Status!=PromptStatus.OK)return false;
            var world=p.Value.TransformBy(ed.CurrentUserCoordinateSystem);
            double tol=PickTol();
            var hits=new List<Tuple<ViewSnapContext,AnchorSnap>>();
            foreach(var v in views)
            {
                if(locked!=null&&v.ViewId!=locked.ViewId)continue;
                var local=world.TransformBy(v.ToLocal);
                var candidates=circlesOnly?v.RawCurves.Where(ViewLineOverrides.HasSource)
                    .GroupBy(c=>new{c.InstanceId,c.SourceKey}).Select(g=>new CurveChain{InstanceId=g.Key.InstanceId,SourceKey=g.Key.SourceKey,Segments=g.ToList()}).ToList():v.Chains;
                hits.AddRange(ViewMidlineAnchors.AnnotationCandidates(candidates,v.RawCurves,v.Mark,local.X,local.Y,tol,preferCenter,circlesOnly).Select(s=>Tuple.Create(v,s)));
            }
            if(hits.Count==0){ed.WriteMessage("\nРядом с точкой не найдено привязки на виде.");return false;}
            hits=hits.OrderBy(h=>h.Item2.Distance).ToList();
            // Candidate scores favour endpoints/centres and are not geometric
            // distances. A second score-based cutoff hid valid nearby ribs.
            int chosen=0;
            if(hits.Count>1)
            {
                var options=new Dictionary<string,string>();
                for(int i=0;i<hits.Count;i++)
                {
                    var v=hits[i].Item1;var anchor=hits[i].Item2.Anchor;
                    string name=SnapObjectLabel(v,anchor.InstanceId);
                    string edge=SnapEdgeLabel(v,anchor);
                    if(anchor.Kind==ViewAnchorKind.EdgeIntersection||anchor.Kind==ViewAnchorKind.EdgeMidline)
                    {
                        if(anchor.Secondary.InstanceId!=anchor.InstanceId)name+=" + "+SnapObjectLabel(v,anchor.Secondary.InstanceId);
                        edge+=" + "+SnapEdgeLabel(v,anchor.Secondary);
                    }
                    var pt=hits[i].Item2.Point;
                    options.Add(i.ToString(),name+" — "+hits[i].Item2.Label+"; "+edge+"; X="+pt.X.ToString("0.#")+", Y="+pt.Y.ToString("0.#")+"; вид «"+v.Name+"»");
                }
                using(var form=new Fields("Выбор объекта привязки"))
                {
                    form.Choice("К какому объекту привязать","target",options,"0");
                    if(AcApp.ShowModalDialog(form)!=System.Windows.Forms.DialogResult.OK)return false;
                    chosen=int.Parse(form.Get("target"));
                }
            }
            locked=hits[chosen].Item1;snap=hits[chosen].Item2;
            if(arrayRoles&&!ChooseArrayRole(locked,snap))return false;
            locked.PartLabels.TryGetValue(snap.Anchor.InstanceId,out var detail);
            ed.WriteMessage("\nПривязка: "+snap.Label+", "+detail+" (вид «"+locked.Name+"»)");
            return true;
        }
        static string SnapEdgeLabel(ViewSnapContext view,ViewAnchor anchor)
        {
            if(anchor.Kind==ViewAnchorKind.PartExtremum)return anchor.Axis==1?(anchor.Sign>0?"верхний торец":"нижний торец"):(anchor.Sign>0?"правый торец":"левый торец");
            var c=view.RawCurves.FirstOrDefault(p=>p.InstanceId==anchor.InstanceId&&p.SourceKey==anchor.SourceKey);
            if(c==null)return anchor.SourceKey??"";
            string direction=c.Circular?"дуга":Math.Abs(c.X1-c.X0)<1e-6?"вертикальная":Math.Abs(c.Y1-c.Y0)<1e-6?"горизонтальная":"наклонная";
            return direction+" ["+(anchor.SourceKey??"")+"]";
        }
        static string SnapObjectLabel(ViewSnapContext view,Guid instance)
        {
            view.PartLabels.TryGetValue(instance,out var name);name=name??"Деталь";
            var array=ArrayAnchors.Owner(view.Mark,instance);
            if(array!=null)
            {
                int index=ArrayAnchors.Cells(array).IndexOf(instance),columns=ArrayAnchors.Columns(array);
                name+=array.Kind==PlacementRuleKind.RectangularArray?" [столбец "+(index%columns+1)+", ряд "+(index/columns+1)+"]":" [место "+(index+1)+"]";
            }
            return name+" ["+instance.ToString("N").Substring(0,6)+"]";
        }
        static void CommitViewMutation(Document doc,Guid viewId,Action<AssemblyViews.ViewData> mutate)
        {
            using(var tr=doc.Database.TransactionManager.StartTransaction())
            {
                var m=AssemblyDrawing.Load(doc.Database,tr);
                if(m==null)throw new InvalidOperationException("Создайте марку командой NANEW.");
                var refs=AssemblyDrawing.Synchronize(doc.Database,tr,m);
                var entry=AssemblyViews.Find(doc.Database,tr,m).SingleOrDefault(e=>e.Data.Id==viewId);
                if(entry==null)throw new InvalidOperationException("Представление не найдено.");
                ViewAnnotationDrawing.CaptureOffsets(doc.Database,tr,entry);
                mutate(entry.Data);
                if(entry.Data.Dimensions?.Any(d=>d.AngularByLines)==true)m.Schema=Math.Max(m.Schema,33);
                if((entry.Data.Breaks?.Count??0)>0||(entry.Data.Dimensions?.Any(d=>d.Kind==ViewDimensionKind.Angular)??false))m.Schema=Math.Max(m.Schema,19);
                AssemblyViews.Rebuild(doc.Database,tr,m,refs,entry,false);
                AssemblyDrawing.Save(doc.Database,tr,m);
                tr.Commit();
            }
            doc.TransactionManager.QueueForGraphicsFlush();
            doc.Editor.Regen();
            AssemblyCommands.RefreshPalette(doc);
        }
        static void RunSafe(string cmd,Action<Document> body)
        {
            Diagnostics.Begin(cmd);
            var doc=AcApp.DocumentManager.MdiActiveDocument;
            if(doc==null)return;
            try
            {
                if(!doc.Database.TileMode||doc.Database.Insunits!=UnitsValue.Millimeters)
                    throw new InvalidOperationException("Откройте пространство модели (TILEMODE=1), единицы DWG — миллиметры (INSUNITS=4).");
                body(doc);
            }
            catch(System.Exception ex)
            {
                var log=Diagnostics.Write(ex);
                doc.Editor.WriteMessage("\nОформление: "+ex.Message+"\nЖурнал: "+log);
            }
        }
        [CommandMethod("NADIM",CommandFlags.Modal)]
        public void AddDimension()=>RunSafe("NADIM",doc=>{
            var views=PrepareViews(doc);
            var ed=doc.Editor;
            var opt=new PromptKeywordOptions("\nТип размера [Horizontal/Vertical/Aligned/Diameter/Radius/Angular] <Horizontal>: "){AllowNone=true};
            foreach(var k in new[]{"Horizontal","Vertical","Aligned","Diameter","Radius","Angular"})opt.Keywords.Add(k);
            opt.Keywords.Default="Horizontal";
            var ans=ed.GetKeywords(opt);
            if(ans.Status!=PromptStatus.OK&&ans.Status!=PromptStatus.None)return;
            var kind=ans.StringResult=="Angular"?ViewDimensionKind.Angular:ans.StringResult=="Vertical"?ViewDimensionKind.Vertical:ans.StringResult=="Aligned"?ViewDimensionKind.Aligned:ans.StringResult=="Diameter"?ViewDimensionKind.Diameter:ans.StringResult=="Radius"?ViewDimensionKind.Radius:ViewDimensionKind.Horizontal;

            ViewSnapContext view=null;
            if(kind==ViewDimensionKind.Angular)
            {
                CreateAngular(doc,views,ref view);return;
            }
            if(kind==ViewDimensionKind.Diameter||kind==ViewDimensionKind.Radius)
            {
                if(!PickAnchor(ed,views,"Укажите окружность или центр трубы/отверстия на виде: ",true,ref view,out var snap,true))return;
                var lp=ed.GetPoint("\nПоложение размерной линии: ");
                if(lp.Status!=PromptStatus.OK)return;
                var local=lp.Value.TransformBy(ed.CurrentUserCoordinateSystem).TransformBy(view.ToLocal);
                var dim=new ViewDimension{Kind=kind,AnchorA=snap.Anchor,OffsetX=local.X-snap.Point.X,OffsetY=local.Y-snap.Point.Y};
                CommitViewMutation(doc,view.ViewId,d=>{if(d.Dimensions==null)d.Dimensions=new List<ViewDimension>();d.Dimensions.Add(dim);});
                ed.WriteMessage("\nАссоциативный размер добавлен.");
                return;
            }
            if(!PickAnchor(ed,views,"Первая точка размера на виде: ",false,ref view,out var snapA))return;
            if(!PickAnchor(ed,views,"Вторая точка размера на виде: ",false,ref view,out var snapB))return;
            var linePt=ed.GetPoint("\nПоложение размерной линии: ");
            if(linePt.Status!=PromptStatus.OK)return;
            var locLine=linePt.Value.TransformBy(ed.CurrentUserCoordinateSystem).TransformBy(view.ToLocal);
            double midX=(snapA.Point.X+snapB.Point.X)/2,midY=(snapA.Point.Y+snapB.Point.Y)/2;
            var linear=new ViewDimension{Kind=kind,AnchorA=snapA.Anchor,AnchorB=snapB.Anchor,OffsetX=locLine.X-midX,OffsetY=locLine.Y-midY};
            CommitViewMutation(doc,view.ViewId,d=>{if(d.Dimensions==null)d.Dimensions=new List<ViewDimension>();d.Dimensions.Add(linear);});
            ed.WriteMessage("\nАссоциативный размер добавлен.");
        });
        [CommandMethod("NAPOS",CommandFlags.Modal)]
        public void AddPositionLeader()=>RunSafe("NAPOS",doc=>{
            var views=PrepareViews(doc);
            var ed=doc.Editor;
            var choice=new PromptKeywordOptions("\nСодержание выноски [Position/Description/Text] <Position>: "){AllowNone=true};
            foreach(var k in new[]{"Position","Description","Text"})choice.Keywords.Add(k);
            choice.Keywords.Default="Position";
            var answer=ed.GetKeywords(choice);
            if(answer.Status!=PromptStatus.OK&&answer.Status!=PromptStatus.None)return;
            string custom="";
            if(answer.StringResult=="Text")
            {
                var input=ed.GetString(new PromptStringOptions("\nТекст выноски: "){AllowSpaces=true});
                if(input.Status!=PromptStatus.OK||string.IsNullOrWhiteSpace(input.StringResult))return;
                custom=input.StringResult;
            }
            ViewSnapContext view=null;
            if(!PickAnchor(ed,views,"Укажите кромку нужной детали на плоском виде (для трубы — окружность): ",false,ref view,out var snap))return;
            var land=ed.GetPoint("\nУкажите начало горизонтальной полки (перегиб выноски): ");
            if(land.Status!=PromptStatus.OK)return;
            var local=land.Value.TransformBy(ed.CurrentUserCoordinateSystem).TransformBy(view.ToLocal);
            var leader=new ViewLeader{Kind=answer.StringResult=="Description"||answer.StringResult=="Text"?ViewLeaderKind.Note:ViewLeaderKind.Position,CustomText=custom,Target=snap.Anchor,LandingOffsetX=local.X-snap.Point.X,LandingOffsetY=local.Y-snap.Point.Y};
            CommitViewMutation(doc,view.ViewId,d=>{if(d.Leaders==null)d.Leaders=new List<ViewLeader>();d.Leaders.Add(leader);});
            ed.WriteMessage("\nАссоциативная выноска детали добавлена.");
        });
        [CommandMethod("NAWELDLEADER",CommandFlags.Modal)]
        public void AddWeldLeader()=>RunSafe("NAWELDLEADER",doc=>{
            using(var tr=doc.Database.TransactionManager.StartTransaction())
            {
                var mark=AssemblyDrawing.Load(doc.Database,tr);
                if(mark==null)throw new InvalidOperationException("В DWG нет марки.");
                var refs=AssemblyDrawing.Synchronize(doc.Database,tr,mark);
                if(WeldContext.RegisterExisting(doc.Database,tr,mark))AssemblyViews.Update(doc.Database,tr,mark,refs);
                var p=doc.Editor.GetPoint("\nУкажите ряд шва на виде или треугольник шва на сечении: ");
                if(p.Status!=PromptStatus.OK)return;
                var hit=WeldContext.Pick(doc.Database,tr,mark,p.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem),PickTol());
                if(hit==null)throw new InvalidOperationException("Шов не найден. Создайте его через NAWELD или NAWELDSECTION.");
                var entry=hit.Displayed;var raw=ParametricViewDrawing.ComputeRawCurves(mark,entry.Data);
                var all=WeldContext.Effective(mark,WeldContext.Sources(doc.Database,tr,mark,entry));
                var patches=WeldContext.Patches(mark,entry.Data,raw,all);
                var pick=p.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem).TransformBy(entry.Reference.BlockTransform.Inverse());
                var selected=hit.Source.Weld;
                var candidates=ViewLineOverrides.Chain(raw.Where(c=>c.InstanceId==selected.InstanceId&&c.SourceKey==selected.SourceKey));
                var snap=ViewAnnotations.SnapAnchor(candidates,pick.X,pick.Y,PickTol());
                var anchor=snap?.Anchor??new ViewAnchor{Kind=ViewAnchorKind.WeldMidpoint};
                anchor.WeldId=selected.Id;
                if(selected.ConnectionRuleId!=Guid.Empty)anchor=WeldConnections.BindAnchor(mark,selected.ConnectionRuleId,selected.ConnectionSlotKey,anchor);
                var at=ViewAnnotations.ResolveAnchor(anchor,raw,all,entry.Data.AnnotationScale,out _,patches,mark);
                if(at==null)throw new InvalidOperationException("Не удалось разрешить привязку шва.");
                bool hideLeg=false;
                string designation=selected.EndSectionAnchor!=null?"Т1":"Т3-Рш",standard=selected.EndSectionAnchor!=null?"ГОСТ 11534-75":"ГОСТ 5264-80*";
                using(var form=new Fields("Обозначение сварного шва"))
                {
                    form.TextField("Тип / способ шва (как в проекте)","symbol",designation);
                    form.TextField("Стандарт (как в проекте)","standard",standard);
                    form.Check("Показывать катет","showLeg",true);
                    if(AcApp.ShowModalDialog(form)!=System.Windows.Forms.DialogResult.OK)return;
                    designation=form.Get("symbol");standard=form.Get("standard");hideLeg=!form.Checked("showLeg");
                }
                var point=doc.Editor.GetPoint("\nУкажите начало горизонтальной полки шва (перегиб): ");
                if(point.Status!=PromptStatus.OK)return;
                var local=point.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem).TransformBy(entry.Reference.BlockTransform.Inverse());
                if(entry.Data.Leaders==null)entry.Data.Leaders=new List<ViewLeader>();
                entry.Data.Leaders.Add(new ViewLeader{Kind=ViewLeaderKind.Weld,FullWeldLabel=true,HideWeldLeg=hideLeg,WeldDesignation=designation,WeldStandard=standard,Target=anchor,LandingOffsetX=local.X-at.X,LandingOffsetY=local.Y-at.Y});
                AssemblyViews.Rebuild(doc.Database,tr,mark,refs,entry);
                AssemblyDrawing.Save(doc.Database,tr,mark);tr.Commit();
            }
            doc.TransactionManager.QueueForGraphicsFlush();doc.Editor.Regen();AssemblyCommands.RefreshPalette(doc);
            doc.Editor.WriteMessage("\nАссоциативная выноска общего катета добавлена.");
        });
        [CommandMethod("NAAXIS",CommandFlags.Modal)]
        public void AddAxis()=>RunSafe("NAAXIS",doc=>{
            var views=PrepareViews(doc);
            var ed=doc.Editor;
            var opt=new PromptKeywordOptions("\nТип оси [Cross/Horizontal/Vertical] <Cross>: "){AllowNone=true};
            foreach(var k in new[]{"Cross","Horizontal","Vertical"})opt.Keywords.Add(k);
            opt.Keywords.Default="Cross";
            var ans=ed.GetKeywords(opt);
            if(ans.Status!=PromptStatus.OK&&ans.Status!=PromptStatus.None)return;
            bool h=ans.StringResult!="Vertical",v=ans.StringResult!="Horizontal";
            ViewSnapContext view=null;
            if(!PickAnchor(ed,views,"Укажите центр трубы, отверстия или середину кромки на виде: ",true,ref view,out var snap))return;
            var axis=new ViewAxisMark{Center=snap.Anchor,Horizontal=h,Vertical=v};
            CommitViewMutation(doc,view.ViewId,d=>{if(d.Axes==null)d.Axes=new List<ViewAxisMark>();d.Axes.Add(axis);});
            ed.WriteMessage("\nАссоциативная ось добавлена.");
        });
        [CommandMethod("NASECTIONMARK",CommandFlags.Modal)]
        public void AddSectionMark()=>RunSafe("NASECTIONMARK",doc=>{
            var views=PrepareViews(doc);
            var ed=doc.Editor;
            ViewSnapContext view=null;
            if(!PickAnchor(ed,views,"Начальная точка линии разреза на виде: ",false,ref view,out var snapA))return;
            if(!PickAnchor(ed,views,"Конечная точка линии разреза на виде: ",false,ref view,out var snapB))return;
            var sidePt=ed.GetPoint("\nУкажите направление взгляда разреза (сторона стрелок): ");
            if(sidePt.Status!=PromptStatus.OK)return;
            var local=sidePt.Value.TransformBy(ed.CurrentUserCoordinateSystem).TransformBy(view.ToLocal);
            double dx=snapB.Point.X-snapA.Point.X,dy=snapB.Point.Y-snapA.Point.Y;
            double cross=dx*(local.Y-snapA.Point.Y)-dy*(local.X-snapA.Point.X);
            int dir=cross>=0?1:-1;
            var lblOpt=new PromptStringOptions("\nОбозначение разреза (или Enter — «1»): "){AllowSpaces=true};
            var lblRes=ed.GetString(lblOpt);
            if(lblRes.Status!=PromptStatus.OK&&lblRes.Status!=PromptStatus.None)return;
            string label=string.IsNullOrWhiteSpace(lblRes.StringResult)?"1":lblRes.StringResult.Trim();
            Guid targetViewId=Guid.Empty;
            var matchedSection=views.FirstOrDefault(v=>v.ViewId!=view.ViewId&&string.Equals(v.Name.Trim(),label,StringComparison.OrdinalIgnoreCase));
            if(matchedSection!=null)targetViewId=matchedSection.ViewId;
            var callout=new ViewSectionCallout{Start=snapA.Anchor,End=snapB.Anchor,DirectionSign=dir,Label=label,TargetViewId=targetViewId};
            CommitViewMutation(doc,view.ViewId,d=>{if(d.SectionCallouts==null)d.SectionCallouts=new List<ViewSectionCallout>();d.SectionCallouts.Add(callout);});
            ed.WriteMessage("\nОбозначение разреза «"+label+"» добавлено.");
        });
        [CommandMethod("NAANNOEDIT",CommandFlags.Modal)]
        public void EditAnnotation()=>RunSafe("NAANNOEDIT",doc=>ManageAnnotation(doc,false));
        [CommandMethod("NAANNODELETE",CommandFlags.Modal)]
        public void DeleteAnnotation()=>RunSafe("NAANNODELETE",doc=>ManageAnnotation(doc,true));
        static void ManageAnnotation(Document doc,bool delete)
        {
            var views=PrepareViews(doc);var ed=doc.Editor;
            var picked=ed.GetEntity(delete?"\nВыберите один размер или выноску для удаления: ":"\nВыберите размер или выноску для редактирования: ");
            if(picked.Status!=PromptStatus.OK)return;
            using(var tr=doc.Database.TransactionManager.StartTransaction())
            {
                var entity=tr.GetObject(picked.ObjectId,OpenMode.ForRead) as Entity;
                var tag=ViewAnnotationDrawing.ReadTag(entity,tr);
                if(tag==null)throw new InvalidOperationException("Выберите сам размер или выноску Knot, а не блок вида.");
                var mark=AssemblyDrawing.Load(doc.Database,tr);
                if(mark==null)throw new InvalidOperationException("В DWG нет марки.");
                var refs=AssemblyDrawing.Synchronize(doc.Database,tr,mark);
                var entry=AssemblyViews.Find(doc.Database,tr,mark).SingleOrDefault(e=>e.Data.Id==tag.ViewId);
                if(entry==null)throw new InvalidOperationException("Оформление относится к другому узлу.");
                ViewAnnotationDrawing.CaptureOffsets(doc.Database,tr,entry);
                var data=entry.Data;
                ViewDimension chainOwner=null;
                var dim=tag.Kind=="dim"?ArrayAnnotations.Find(RuleViewAnnotations.CachedDimensions(data),tag.AnnotationId,out chainOwner):null;
                var leader=(tag.Kind=="leader"||tag.Kind=="comb")?RuleViewAnnotations.CachedLeaders(data).SingleOrDefault(l=>l.Id==tag.AnnotationId):null;
                bool isCallout=tag.Kind=="callout_start"||tag.Kind=="callout_end"||tag.Kind=="callout_view"||tag.Kind=="callout_aux";
                var callout=isCallout?RuleViewAnnotations.CachedCallouts(data).SingleOrDefault(c=>c.Id==tag.AnnotationId):null;
                if(dim==null&&leader==null&&callout==null)throw new InvalidOperationException("Запись оформления не найдена.");
                var ruleMember=AnnotationRules.Members(data.AnnotationRules).FirstOrDefault(m=>m.Id==tag.AnnotationId);
                if(delete)
                {
                    if(ruleMember!=null)ruleMember.Suppressed=true;
                    else
                    {
                        if(dim!=null)data.Dimensions?.Remove(chainOwner);
                        if(leader!=null)data.Leaders?.Remove(leader);
                        if(callout!=null)data.SectionCallouts?.Remove(callout);
                    }
                }
                else if(callout!=null)
                {
                    using(var form=new Fields(callout.SingleArrow?"Изменить обозначение вида":"Изменить обозначение разреза"))
                    {
                        form.TextField("Обозначение","label",callout.Label);
                        form.Check("Поменять направление взгляда","flip",false);
                        form.Check("Сбросить смещения ручек","resetOffsets",false);
                        if(AcApp.ShowModalDialog(form)!=System.Windows.Forms.DialogResult.OK)return;
                        callout.Label=string.IsNullOrWhiteSpace(form.Get("label"))?callout.Label:form.Get("label").Trim();
                        if(form.Checked("flip"))callout.DirectionSign=callout.DirectionSign>=0?-1:1;
                        if(form.Checked("resetOffsets")){callout.StartOffsetX=0;callout.StartOffsetY=0;callout.EndOffsetX=0;callout.EndOffsetY=0;}
                    }
                }
                else
                {
                    bool arrow=false,landing=false;
                    using(var form=new Fields(dim!=null?"Изменить размер":"Изменить выноску"))
                    {
                        form.TextField("Текст (пусто — автоматически)","text",dim!=null?dim.TextOverride:leader.CustomText);
                        form.Check("Прежнее смещение от привязки (без учёта контура)","fixed",dim!=null?chainOwner.FixedPlacement:leader.FixedPlacement);
                        if(leader!=null)
                        {
                            if(leader.Kind==ViewLeaderKind.Weld)
                            {
                                form.Check("Полное обозначение шва","full",leader.FullWeldLabel);
                                form.Check("Показывать катет","showLeg",!leader.HideWeldLeg);
                                form.TextField("Тип / способ шва","symbol",leader.WeldDesignation??"Т3-Рш");
                                form.TextField("Стандарт","standard",leader.WeldStandard??"ГОСТ 5264-80*");
                            }
                            else form.Choice("Содержание", "kind",new Dictionary<string,string>{{"position","Позиция детали"},{"description","Описание детали / трубы"}},leader.Kind==ViewLeaderKind.Position?"position":"description");
                            form.Check("Указать новую точку первой стрелки","arrow",false);
                            form.Check("Вернуть стандартный наконечник","resetArrow",false);
                        }
                        form.Check(dim!=null?"Переместить размер / текст":"Переместить полку","landing",false);
                        if(AcApp.ShowModalDialog(form)!=System.Windows.Forms.DialogResult.OK)return;
                        if(dim!=null)dim.TextOverride=form.Get("text");
                        else
                        {
                            leader.CustomText=form.Get("text");arrow=form.Checked("arrow");
                            if(form.Checked("resetArrow")){leader.HasArrowOverride=false;leader.ArrowBlockHandle=null;}
                            if(leader.Kind==ViewLeaderKind.Weld)
                            {
                                leader.FullWeldLabel=form.Checked("full");leader.HideWeldLeg=!form.Checked("showLeg");leader.WeldDesignation=form.Get("symbol");leader.WeldStandard=form.Get("standard");
                            }
                            else leader.Kind=form.Get("kind")=="position"?ViewLeaderKind.Position:ViewLeaderKind.Note;
                        }
                        bool fixedPlacement=form.Checked("fixed");
                        if(dim!=null)
                        {
                            if(chainOwner.FixedPlacement!=fixedPlacement)
                            {
                                chainOwner.Layout=null;
                                if(fixedPlacement)ArrayAnnotations.CaptureChainOffset(chainOwner,dim,tag.LastOffsetX,tag.LastOffsetY);
                                if(dim.TextOffsetX.HasValue&&tag.LastTextOffsetX.HasValue){dim.TextOffsetX=tag.LastTextOffsetX;dim.TextOffsetY=tag.LastTextOffsetY;dim.TextPlacement=null;}
                            }
                            chainOwner.FixedPlacement=fixedPlacement;
                        }
                        else {if(leader.FixedPlacement!=fixedPlacement)leader.Layout=null;leader.FixedPlacement=fixedPlacement;}
                        landing=form.Checked("landing");
                    }
                    var view=views.Single(v=>v.ViewId==tag.ViewId);
                    Point2 land=null;
                    if(leader!=null&&entity is MLeader ml)
                    {
                        var pt=ViewAnnotationDrawing.LeaderElbow(ml).TransformBy(view.ToLocal);land=new Point2(pt.X,pt.Y);
                    }
                    if(arrow)
                    {
                        if(leader.TargetArrayId!=Guid.Empty||leader.TargetConnectionRuleId!=Guid.Empty)throw new InvalidOperationException("Для выноски всего массива изменяйте привязку через NAANNOLINKS.");
                        if(leader.Target.Kind==ViewAnchorKind.WeldMidpoint||leader.Target.WeldConnectionRuleId!=Guid.Empty)
                        {
                            if(!PickCombWeld(doc,views,ref view,out var anchor,out _))return;leader.Target=anchor;
                        }
                        else
                        {
                            var weldId=leader.Target.WeldId;
                            if(!PickAnchor(ed,views,"Новая точка стрелки на кромке детали этого вида: ",false,ref view,out var snap))return;
                            var previousTarget=leader.Target;leader.Target=snap.Anchor;leader.Target.WeldId=weldId;
                            if(previousTarget.WeldConnectionRuleId!=Guid.Empty)leader.Target=WeldConnections.BindAnchor(mark,previousTarget.WeldConnectionRuleId,previousTarget.WeldConnectionSlot,leader.Target);
                        }
                    }
                    if(landing)
                    {
                        var p=ed.GetPoint(dim!=null?"\nНовое положение размерной линии / текста: ":"\nНовое начало горизонтальной полки (перегиб): ");
                        if(p.Status!=PromptStatus.OK)return;
                        var pt=p.Value.TransformBy(ed.CurrentUserCoordinateSystem).TransformBy(view.ToLocal);land=new Point2(pt.X,pt.Y);
                    }
                    var welds=WeldContext.Effective(mark,WeldContext.Sources(doc.Database,tr,mark,entry));
                    var patches=WeldContext.Patches(mark,data,view.RawCurves,welds);
                    if(leader!=null&&land!=null)
                    {
                        var tip=ViewAnnotations.ResolveLeaders(new[]{leader},mark,view.RawCurves,welds,view.AnnotationScale,out _,patches).SingleOrDefault()?.Tip;
                        if(tip==null)throw new InvalidOperationException("Новая привязка не найдена.");
                        if(landing||arrow)leader.Layout=null;
                        leader.LandingOffsetX=land.X-tip.X;leader.LandingOffsetY=land.Y-tip.Y;
                        if(leader.CombLanding!=null)leader.CombLanding=land;
                    }
                    if(dim!=null&&landing)
                    {
                        var resolved=ViewAnnotations.ResolveDimensions(new[]{dim},view.RawCurves,welds,view.AnnotationScale,out _,patches,mark).SingleOrDefault();
                        if(resolved==null)throw new InvalidOperationException("Привязка размера не найдена.");
                        var origin=resolved.Center??new Point2((resolved.A.X+resolved.B.X)/2,(resolved.A.Y+resolved.B.Y)/2);
                        chainOwner.Layout=null;dim.TextPlacement=null;
                        ArrayAnnotations.CaptureChainOffset(chainOwner,dim,land.X-origin.X,land.Y-origin.Y);
                        dim.TextOffsetX=null;dim.TextOffsetY=null;
                    }
                }
                AnnotationRules.CaptureEdits(data.AnnotationRules);
                AssemblyViews.Rebuild(doc.Database,tr,mark,refs,entry,false);
                AssemblyDrawing.Save(doc.Database,tr,mark);tr.Commit();
            }
            doc.TransactionManager.QueueForGraphicsFlush();ed.Regen();AssemblyCommands.RefreshPalette(doc);
            ed.WriteMessage(delete?"\nУдалён выбранный элемент оформления.":"\nЭлемент оформления изменён.");
        }
        [CommandMethod("NAANNORESET",CommandFlags.Modal)]
        public void ResetAnnotations()=>RunSafe("NAANNORESET",doc=>{
            var ed=doc.Editor;
            var picked=ed.GetEntity("\nВыберите вид для очистки ассоциативного оформления: ");
            if(picked.Status!=PromptStatus.OK)return;
            var opt=new PromptKeywordOptions("\nОчистить [All/Dimensions/Leaders/Axes/Callouts/Breaks] <All>: "){AllowNone=true};
            foreach(var k in new[]{"All","Dimensions","Leaders","Axes","Callouts","Breaks"})opt.Keywords.Add(k);
            opt.Keywords.Default="All";
            var ans=ed.GetKeywords(opt);
            if(ans.Status!=PromptStatus.OK&&ans.Status!=PromptStatus.None)return;
            string mode=string.IsNullOrEmpty(ans.StringResult)?"All":ans.StringResult;
            Guid viewId;
            using(var tr=doc.Database.TransactionManager.StartTransaction())
            {
                var m=AssemblyDrawing.Load(doc.Database,tr);
                if(m==null)throw new InvalidOperationException("Создайте марку командой NANEW.");
                var entry=AssemblyViews.Find(doc.Database,tr,m).SingleOrDefault(e=>e.Reference.ObjectId==picked.ObjectId);
                if(entry==null||entry.Data.ManualSnapshot)throw new InvalidOperationException("Выберите параметрический вид.");
                viewId=entry.Data.Id;
                tr.Commit();
            }
            CommitViewMutation(doc,viewId,d=>{
                if(mode=="All"||mode=="Breaks")d.Breaks?.Clear();
                if(mode=="All"||mode=="Dimensions")d.Dimensions?.Clear();
                if(mode=="All"||mode=="Leaders")d.Leaders?.Clear();
                if(mode=="All"||mode=="Axes")d.Axes?.Clear();
                if(mode=="All"||mode=="Callouts")d.SectionCallouts?.Clear();
                d.AnnotationRules?.RemoveAll(r=>AnnotationRules.IsAnnotationCategory(r,mode));
            });
            ed.WriteMessage("\nАссоциативное оформление очищено ("+mode+").");
        });
    }
}
