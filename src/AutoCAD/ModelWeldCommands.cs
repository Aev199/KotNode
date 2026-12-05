using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.GraphicsInterface;
using KotNode.Core;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;

namespace KotNode.AutoCAD
{
    public sealed partial class WeldCommands
    {
        static PromptResult Preview(Editor ed,IEnumerable<ModelWeldSegment> segments,string prompt,bool cycle)
        {
            var manager=TransientManager.CurrentTransientManager;
            var lines=new List<Line>();
            var ports=new IntegerCollection();
            try
            {
                foreach(var segment in segments)
                {
                    var line=new Line(ModelWeldDrawing.Point(segment.A),ModelWeldDrawing.Point(segment.B)){ColorIndex=3};
                    lines.Add(line);
                    manager.AddTransient(line,TransientDrawingMode.DirectTopmost,128,ports);
                }
                var options=new PromptKeywordOptions(prompt){AllowNone=true};
                options.Keywords.Add("Accept");
                if(cycle)options.Keywords.Add("Next");
                options.Keywords.Default="Accept";
                return ed.GetKeywords(options);
            }
            finally
            {
                foreach(var line in lines)
                {
                    try{manager.EraseTransient(line,ports);}finally{line.Dispose();}
                }
            }
        }

        static ModelWeldPath PickPath(Editor ed,AssemblyMark mark,Guid primary,Guid support,Point3d pick)
        {
            var choices=new List<Tuple<ModelWeldPath,List<ModelWeldSegment>>>();
            foreach(string key in new[]{ModelWelds.PositivePipeFlank,ModelWelds.NegativePipeFlank})
            {
                var flank=ModelWelds.Contact(mark,primary,support,true,key);
                if(flank.Count>0)choices.Add(Tuple.Create(new ModelWeldPath{Top=true,FaceKey=key},flank));
            }
            foreach(bool top in new[]{true,false})
            {
                var contacts=ModelWelds.Contact(mark,primary,support,top);
                var both=ModelWelds.PairPipeEndContours(contacts);
                if(both.Count>0)
                    choices.Add(Tuple.Create(new ModelWeldPath{Top=top,FaceKey=ModelWelds.BothPipeEndFaces},both));
                foreach(var group in contacts.GroupBy(s=>s.FaceKey))
                    choices.Add(Tuple.Create(new ModelWeldPath{Top=top,FaceKey=group.Key},group.ToList()));
            }
            if(choices.Count==0)
            {
                if(ModelWelds.IsPipeFitPair(mark,primary,support))
                    throw new InvalidOperationException("Нет контакта по дуге. Проверьте нулевой зазор и выход трубы за лицевую грань листа.");
                throw new InvalidOperationException("На лицевых гранях опорной плиты нет линии контакта с выбранной деталью.");
            }
            choices=choices.OrderBy(c=>c.Item2.Min(s=>{
                var a=ModelWeldDrawing.Point(s.A);var ab=ModelWeldDrawing.Point(s.B)-a;
                double t=Math.Max(0,Math.Min(1,(pick-a).DotProduct(ab)/ab.DotProduct(ab)));
                return pick.DistanceTo(a+ab*t);
            })).ToList();
            int index=0;
            while(true)
            {
                var choice=choices[index];
                string contour=ModelWelds.IsPipeFlank(choice.Item1.FaceKey)?" (двусторонний продольный шов)":
                    choice.Item1.FaceKey==ModelWelds.BothPipeEndFaces?" (оба контура торца)":
                    ModelWelds.IsPipeEndFace(choice.Item1.FaceKey)?
                        choice.Item1.FaceKey.EndsWith(":inner",StringComparison.Ordinal)?" (внутренний контур)":" (наружный контур)":"";
                var result=Preview(ed,choice.Item2,"\nУчасток "+(index+1)+" из "+choices.Count+contour+" [Accept/Next] <Accept>: ",true);
                if(result.Status==PromptStatus.None||result.StringResult=="Accept")return choice.Item1;
                if(result.Status!=PromptStatus.OK)return null;
                index=(index+1)%choices.Count;
            }
        }

        static List<ArrayCell> PickCells(Editor ed,PlacementRule array,Dictionary<Guid,BlockReference> refs)
        {
            var options=new PromptSelectionOptions{MessageForAdding="\nВыберите детали исходного массива: "};
            var selection=ed.GetSelection(options);
            if(selection.Status!=PromptStatus.OK)return null;
            var picked=new HashSet<ObjectId>(selection.Value.GetObjectIds());
            var cells=ArrayAnchors.Cells(array);int columns=ArrayAnchors.Columns(array);
            var result=new List<ArrayCell>();
            for(int i=0;i<cells.Count;i++)
                if(refs.TryGetValue(cells[i],out var block)&&picked.Contains(block.ObjectId))
                    result.Add(new ArrayCell{Column=i%columns,Row=i/columns});
            if(result.Count!=picked.Count)throw new InvalidOperationException("Выберите только детали этого массива.");
            return result;
        }

        static List<AssemblyViews.Entry> EditableWeldViews(Document doc,Transaction tr,AssemblyMark mark)
            =>AssemblyViews.Find(doc.Database,tr,mark).Where(v=>!v.Data.ManualSnapshot&&!string.IsNullOrEmpty(v.Data.GeneratedChildHandle)).ToList();

        static WeldConnection PickModelConnection(AssemblyMark mark,Database db,Transaction tr,ObjectId entity)
            =>(mark.WeldConnectionRules??new List<WeldConnectionRule>()).Where(r=>r.ModelPath!=null)
                .SelectMany(r=>WeldConnections.Resolve(mark,r)).FirstOrDefault(c=>ModelWeldDrawing.Contains(db,tr,c,entity));

        internal static void CreateModelWeld(Document doc)
        {
            using(var tr=doc.Database.TransactionManager.StartTransaction())
            {
                var mark=Load(doc,tr,out var refs);
                var ed=doc.Editor;
                var pick=ed.GetEntity("\nВыберите первую деталь возле будущего шва: ");
                if(pick.Status!=PromptStatus.OK)return;
                var primary=refs.FirstOrDefault(p=>p.Value.ObjectId==pick.ObjectId).Key;
                if(primary==Guid.Empty)
                {
                    if(PickModelConnection(mark,doc.Database,tr,pick.ObjectId)!=null)
                        throw new InvalidOperationException("Для редактирования существующего шва используйте NAWELDEDIT → Model.");
                    throw new InvalidOperationException("Выберите деталь активного узла.");
                }
                var views=EditableWeldViews(doc,tr,mark);
                ViewAnnotationDrawing.CaptureOffsets(doc.Database,tr,views);
                var other=ed.GetEntity("\nВыберите вторую деталь (для пары трубы и листа порядок выбора свободный): ");
                if(other.Status!=PromptStatus.OK)return;
                Guid support=refs.FirstOrDefault(p=>p.Value.ObjectId==other.ObjectId).Key;
                if(support==Guid.Empty||primary==support)throw new InvalidOperationException("Укажите другую деталь того же узла.");
                if(ModelWelds.CanUsePipeEnd(mark,support,primary))
                {
                    Guid pipe=support;
                    support=primary;
                    primary=pipe;
                }
                var path=PickPath(ed,mark,primary,support,pick.PickedPoint.TransformBy(ed.CurrentUserCoordinateSystem));
                if(path==null)return;
                var draft=new AnnotationRule{SourceInstanceId=primary,Scope=new AnnotationScope{InstanceId=primary}};
                bool pipeFit=path.FaceKey==ModelWelds.PipeFitFaceKey;
                if(!pipeFit&&!AnnotationCommands.ConfigureRuleScope(mark,draft,array=>PickCells(ed,array,refs)))return;
                var primaryArray=ArrayAnchors.Owner(mark,primary);
                var secondaryArray=ArrayAnchors.Owner(mark,support);
                bool canPair=!pipeFit&&primaryArray!=null&&secondaryArray!=null;
                bool pairArrays=false;
                double graphicGap=0;
                var definition=new WeldDefinition();
                var selected=new List<AssemblyViews.Entry>();
                using(var form=new Fields("Сварной шов в модели"))
                {
                    form.Number("Катет, мм","leg",definition.LegMm);
                    form.Check("Прерывать шов другими деталями","trim",true);
                    form.Number("Графический отступ от препятствия, мм","graphicGap",0);
                    if(canPair)form.Check("Связать ячейки массивов со смещением выбранной пары","pair",true);
                    form.Choice("Выполнение","style",new Dictionary<string,string>{{"Factory","Заводской"},{"Site","Монтажный"}},"Factory");
                    foreach(var v in views)form.Check("Показать на "+v.Data.Name,v.Data.Id.ToString(),false);
                    form.ValidateFields=()=>{definition.LegMm=form.Value("leg");definition.Validate();double v=form.Value("graphicGap");if(double.IsNaN(v)||double.IsInfinity(v)||v<0||v>10000)throw new InvalidOperationException("Отступ должен быть от 0 до 10000 мм.");};
                    if(AcApp.ShowModalDialog(form)!=DialogResult.OK)return;
                    definition.LegMm=form.Value("leg");definition.Style=(ViewWeldStyle)Enum.Parse(typeof(ViewWeldStyle),form.Get("style"));
                    selected.AddRange(views.Where(v=>form.Checked(v.Data.Id.ToString())));
                    path.TrimObstacles=form.Checked("trim")?(bool?)null:false;
                    pairArrays=canPair&&form.Checked("pair");graphicGap=form.Value("graphicGap");
                }
                mark.Schema=Math.Max(ModelWelds.IsPipeFlank(path.FaceKey)?50:
                    ModelWelds.IsPipeEndFace(path.FaceKey)?49:pipeFit?40:32,mark.Schema);
                if(mark.WeldDefinitions==null)mark.WeldDefinitions=new List<WeldDefinition>();
                mark.WeldDefinitions.Add(definition);
                var root=new WeldConnectionRule{SourcePrimaryId=primary,SourceSecondaryId=support,FixedSecondaryId=support,
                    DefinitionId=definition.Id,PrimaryScope=draft.Scope,ModelPath=path};
                if(pairArrays)
                {
                    int first=ArrayAnchors.Cells(primaryArray).IndexOf(primary),second=ArrayAnchors.Cells(secondaryArray).IndexOf(support);
                    int nx=ArrayAnchors.Columns(primaryArray),ny=ArrayAnchors.Columns(secondaryArray);
                    root.PartnerKind=WeldPartnerKind.CorrespondingArrayCell;root.SecondaryArrayId=secondaryArray.Id;
                    root.SecondaryColumnOffset=second%ny-first%nx;root.SecondaryRowOffset=second/ny-first/nx;
                }
                if(mark.WeldConnectionRules==null)mark.WeldConnectionRules=new List<WeldConnectionRule>();
                mark.WeldConnectionRules.Add(root);
                if(!ConfirmPairs(ed,mark,root))return;
                foreach(var v in selected)
                {
                    var image=Presentation(v,root,new ViewWeldOverlay{InstanceId=primary,DefinitionId=definition.Id,
                        SourceKey=ModelWelds.Source(root.Id),Style=definition.Style,LegMm=definition.LegMm,ObstacleClearanceMm=graphicGap});
                    // The connection owns the perimeter. An unrestricted presentation follows later scope edits.
                    image.Scope.SliceKind=ArraySliceKind.All;
                    v.Data.AnnotationRules.Add(image);
                }
                foreach(var v in views)AssemblyViews.Save(v.Reference,tr,v.Data);
                AssemblyViews.Update(doc.Database,tr,mark,refs);
                AssemblyDrawing.Save(doc.Database,tr,mark);
                tr.Commit();
            }
            Finish(doc);
        }

        // A single physical connection can be edited even if it has no enabled views.
        static void EditExistingModelWeld(Document doc)
        {
            using(var tr=doc.Database.TransactionManager.StartTransaction())
            {
                var mark=Load(doc,tr,out var refs);var ed=doc.Editor;
                var pick=ed.GetEntity("\nВыберите существующий 3D-шов: ");
                if(pick.Status!=PromptStatus.OK)return;
                var pair=PickModelConnection(mark,doc.Database,tr,pick.ObjectId);
                if(pair==null)throw new InvalidOperationException("Выберите графику 3D-шва активного узла, а не деталь. Для создания используйте NAWELD.");
                var root=mark.WeldConnectionRules.Single(r=>r.Id==pair.RuleId);
                var views=EditableWeldViews(doc,tr,mark);
                ViewAnnotationDrawing.CaptureOffsets(doc.Database,tr,views);
                var edit=new PromptKeywordOptions("\nРедактирование шва [Properties/Scope/Views/Trim/Clearance/Exclusions] <Properties>: "){AllowNone=true};
                foreach(var keyword in new[]{"Properties","Scope","Views","Trim","Clearance","Exclusions"})edit.Keywords.Add(keyword);
                edit.Keywords.Default="Properties";
                var action=ed.GetKeywords(edit);
                if(action.Status!=PromptStatus.OK&&action.Status!=PromptStatus.None)return;
                switch(action.StringResult)
                {
                    case "Views":
                        if(!ConfigureModelWeldViews(mark,root,views))return;
                        break;
                    case "Scope":
                        if(root.ModelPath.FaceKey==ModelWelds.PipeFitFaceKey)
                            throw new InvalidOperationException("Дуговой шов привязан к паре трубы и листа из NAPLATEFIT.");
                        var scope=new AnnotationRule{SourceInstanceId=root.SourcePrimaryId,Scope=KotNode.Core.Json.Copy(root.PrimaryScope)};
                        if(!AnnotationCommands.ConfigureRuleScope(mark,scope,array=>PickCells(ed,array,refs)))return;
                        root.PrimaryScope=scope.Scope;
                        if(!ConfirmPairs(ed,mark,root))return;
                        break;
                    case "Trim":
                        using(var form=new Fields("Прерывание шва"))
                        {
                            form.Height=180;form.Check("Прерывать шов другими деталями","trim",root.ModelPath.TrimObstacles!=false);
                            if(AcApp.ShowModalDialog(form)!=DialogResult.OK)return;
                            root.ModelPath.TrimObstacles=form.Checked("trim")?(bool?)null:false;
                        }
                        break;
                    case "Clearance":
                        if(!ConfigureModelClearance(root,views))return;
                        break;
                    case "Exclusions":
                        if(!ConfigureModelExclusions(root,pair))return;
                        break;
                    default:
                        if(!ConfigureModelProperties(mark,root))return;
                        break;
                }
                foreach(var view in views)AssemblyViews.Save(view.Reference,tr,view.Data);
                AssemblyViews.Update(doc.Database,tr,mark,refs);
                AssemblyDrawing.Save(doc.Database,tr,mark);tr.Commit();
            }
            Finish(doc);
        }

        static bool ConfigureModelProperties(AssemblyMark mark,WeldConnectionRule root)
        {
            var definition=mark.WeldDefinitions.Single(d=>d.Id==root.DefinitionId);
            using(var form=new Fields("Свойства пространственного шва"))
            {
                form.Height=260;
                form.Number("Общий катет k, мм","leg",definition.LegMm);
                form.Choice("Общий тип","style",new Dictionary<string,string>{{"Site","Монтажный"},{"Factory","Заводской"}},definition.Style.ToString());
                form.ValidateFields=()=>new WeldDefinition{LegMm=form.Value("leg"),Style=(ViewWeldStyle)Enum.Parse(typeof(ViewWeldStyle),form.Get("style"))}.Validate();
                if(AcApp.ShowModalDialog(form)!=DialogResult.OK)return false;
                WeldCatalog.Set(mark,definition.Id,form.Value("leg"),(ViewWeldStyle)Enum.Parse(typeof(ViewWeldStyle),form.Get("style")));
            }
            return true;
        }

        static bool ConfigureModelClearance(WeldConnectionRule root,List<AssemblyViews.Entry> views)
        {
            var choices=views.Where(v=>(v.Data.AnnotationRules??new List<AnnotationRule>()).Any(r=>r.ConnectionRuleId==root.Id&&AnnotationRules.IsModelPresentation(r))).ToList();
            if(choices.Count==0)throw new InvalidOperationException("Сначала включите изображение на нужном виде через Views.");
            using(var form=new Fields("Графический отступ — по видам"))
            {
                foreach(var view in choices)
                {
                    var rules=view.Data.AnnotationRules.Where(r=>r.ConnectionRuleId==root.Id&&AnnotationRules.IsModelPresentation(r)).ToList();
                    form.Check("Изменить: "+view.Data.Name,"apply"+view.Data.Id,false);
                    form.Number("Отступ, мм: "+view.Data.Name,"gap"+view.Data.Id,rules[0].Template.Weld.ObstacleClearanceMm??0);
                    var id=view.Data.Id;Action change=()=>form.EnabledField("gap"+id,form.Checked("apply"+id));form.Changed("apply"+id,change);change();
                }
                form.ValidateFields=()=>{foreach(var v in choices.Where(v=>form.Checked("apply"+v.Data.Id)))ValidateGraphicClearance(form.Value("gap"+v.Data.Id));};
                if(AcApp.ShowModalDialog(form)!=DialogResult.OK)return false;
                foreach(var view in choices.Where(v=>form.Checked("apply"+v.Data.Id)))
                    SetPresentationClearance(view,root.Id,form.Value("gap"+view.Data.Id));
            }
            return true;
        }

        static bool ConfigureModelExclusions(WeldConnectionRule root,WeldConnection pair)
        {
            var suppressed=root.SuppressedSlots??new List<string>();
            var key=root.PrimaryScope.Kind==AnnotationScopeKind.Role?"instance:"+pair.PrimaryId.ToString("N"):pair.SlotKey;
            using(var form=new Fields("Исключения сварного соединения"))
            {
                form.Check("Исключить выбранное место","current",false);
                for(int i=0;i<suppressed.Count;i++)form.Check("Восстановить "+suppressed[i],"restore"+i,false);
                if(AcApp.ShowModalDialog(form)!=DialogResult.OK)return false;
                root.SuppressedSlots=suppressed.Where((v,i)=>!form.Checked("restore"+i)).ToList();
                if(form.Checked("current")&&!root.SuppressedSlots.Contains(key))root.SuppressedSlots.Add(key);
            }
            return true;
        }

        static bool ConfigureModelWeldViews(AssemblyMark mark,WeldConnectionRule root,List<AssemblyViews.Entry> views)
        {
            if(views.Count==0)throw new InvalidOperationException("Нет параметрических видов. Сначала создайте NAVIEW или NASECTION.");
            Func<AssemblyViews.Entry,List<AnnotationRule>> presentations=v=>(v.Data.AnnotationRules??new List<AnnotationRule>())
                .Where(r=>r.ConnectionRuleId==root.Id&&AnnotationRules.IsModelPresentation(r)).ToList();
            var definition=mark.WeldDefinitions.Single(d=>d.Id==root.DefinitionId);
            using(var form=new Fields("Отображение сварного соединения"))
            {
                form.ReadOnlyText("Область","info","Всё правило сварки, включая массив. Скрытые настройки и выноски сохраняются.");
                foreach(var v in views)
                    form.Check(v.Data.Name,v.Data.Id.ToString(),presentations(v).Any(r=>r.ModelPresentationDisabled!=true));
                if(AcApp.ShowModalDialog(form)!=DialogResult.OK)return false;
                foreach(var v in views)
                {
                    bool enabled=form.Checked(v.Data.Id.ToString());
                    var existing=presentations(v);
                    if(existing.Count==0)
                    {
                        if(!enabled)continue;
                        var image=Presentation(v,root,new ViewWeldOverlay{InstanceId=root.SourcePrimaryId,DefinitionId=root.DefinitionId,
                            SourceKey=ModelWelds.Source(root.Id),Style=definition.Style,LegMm=definition.LegMm});
                        image.Scope.SliceKind=ArraySliceKind.All;
                        if(v.Data.AnnotationRules==null)v.Data.AnnotationRules=new List<AnnotationRule>();
                        v.Data.AnnotationRules.Add(image);
                    }
                    else foreach(var image in existing)image.ModelPresentationDisabled=enabled?(bool?)null:true;
                }
            }
            return true;
        }

        // Remove a physical connection, not just its drawing presentation.
        // A single array cell is suppressed persistently; deleting a rule
        // removes all its current and dormant presentations and leaders.
        static bool RemoveModelWeld(Editor ed,AssemblyMark mark,List<AssemblyViews.Entry> views,WeldConnection pair,bool wholeRule)
        {
            var rule=mark.WeldConnectionRules.Single(r=>r.Id==pair.RuleId);
            var confirm=new PromptKeywordOptions(wholeRule?
                "\nУдалить всё правило 3D-сварки, включая все элементы массива и изображения? [Yes/No] <No>: ":
                "\nУдалить выбранный 3D-шов на всех видах и разрезах? [Yes/No] <No>: "){AllowNone=true};
            confirm.Keywords.Add("Yes");confirm.Keywords.Add("No");confirm.Keywords.Default="No";
            var answer=ed.GetKeywords(confirm);
            if(answer.Status!=PromptStatus.OK||answer.StringResult!="Yes")return false;
            bool removeRule=wholeRule||rule.PrimaryScope.Kind==AnnotationScopeKind.Instance;
            var ids=new HashSet<Guid>{pair.Id};
            foreach(var view in views)
            {
                foreach(var r in view.Data.AnnotationRules??new List<AnnotationRule>())
                    if(r.ConnectionRuleId==rule.Id)
                        foreach(var member in r.Members??new Dictionary<string,AnnotationRuleMember>())
                            if(removeRule||member.Key==pair.SlotKey)ids.Add(member.Value.Id);
            }
            if(removeRule)mark.WeldConnectionRules.Remove(rule);
            else
            {
                if(rule.SuppressedSlots==null)rule.SuppressedSlots=new List<string>();
                var key=rule.PrimaryScope.Kind==AnnotationScopeKind.Role?"instance:"+pair.PrimaryId.ToString("N"):pair.SlotKey;
                if(!rule.SuppressedSlots.Contains(key))rule.SuppressedSlots.Add(key);
            }
            foreach(var view in views)
            {
                if(removeRule)view.Data.AnnotationRules?.RemoveAll(r=>r.ConnectionRuleId==rule.Id);
                view.Data.Welds?.RemoveAll(w=>w.ConnectionRuleId==rule.Id&&(removeRule||w.ConnectionSlotKey==pair.SlotKey));
                Func<ViewAnchor,bool> removed=a=>a!=null&&(ids.Contains(a.WeldId)||(a.WeldConnectionRuleId==rule.Id&&(removeRule||a.WeldConnectionSlot==pair.SlotKey)));
                foreach(var leader in view.Data.Leaders??new List<ViewLeader>())
                {
                    if(leader.TargetConnectionRuleId!=Guid.Empty)continue;
                    leader.ExtraTargets?.RemoveAll(a=>removed(a));
                    if(removed(leader.Target)&&(leader.ExtraTargets?.Count??0)>0)
                    {leader.Target=leader.ExtraTargets[0];leader.ExtraTargets.RemoveAt(0);}
                }
                view.Data.Leaders?.RemoveAll(l=>l.TargetConnectionRuleId!=Guid.Empty?removeRule&&l.TargetConnectionRuleId==rule.Id:removed(l.Target));
            }
            return true;
        }

        static bool ConfirmPairs(Editor ed,AssemblyMark mark,WeldConnectionRule rule)
        {
            var segments=new List<ModelWeldSegment>();
            int count=0,missing=0;
            foreach(var pair in WeldConnections.Resolve(mark,rule))
            {
                if(pair.State==AnnotationReferenceState.Lost){missing++;continue;}
                if(pair.State!=AnnotationReferenceState.Active)continue;
                var path=pair.Path;
                if(path.Count==0){missing++;continue;}
                count++;segments.AddRange(path);
            }
            if(count==0)throw new InvalidOperationException("В выбранной области нет активных участков контакта.");
            var answer=Preview(ed,segments,"\nШвов: "+count+", потерянных контактов: "+missing+". Применить [Accept] <Accept>: ",false);
            return answer.Status==PromptStatus.None||answer.Status==PromptStatus.OK;
        }
    }
}
