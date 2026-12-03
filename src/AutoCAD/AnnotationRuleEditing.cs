using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using KotNode.Core;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
namespace KotNode.AutoCAD
{
    public sealed partial class AnnotationCommands
    {
        internal static bool ConfigureRuleScope(AssemblyMark mark,AnnotationRule rule,Func<PlacementRule,List<ArrayCell>> pickCells=null)
        {
            var array=mark.PlacementRules.FirstOrDefault(r=>r.Id==rule.Scope?.ArrayRuleId&&PlacementArrays.IsArray(r.Kind))??ArrayAnchors.Owner(mark,rule.SourceInstanceId);
            var current=rule.Scope??new AnnotationScope();
            var choices=new Dictionary<string,string>{{"Instance","Один экземпляр"}};
            if(array!=null){choices.Add("Array","Весь массив, включая новые элементы");choices.Add("Role","По расположению: роль / индекс");choices.Add("SelectedCells","Выбранные ячейки массива");}
            if(array!=null&&(pickCells!=null||current.SliceKind==ArraySliceKind.Perimeter))choices.Add("Perimeter","Крайние элементы (периметр сетки)");
            if(array!=null&&pickCells!=null)choices.Add("Pick","Выбрать детали на 3D-модели");
            int index=array==null?0:ArrayAnchors.Cells(array).IndexOf(rule.SourceInstanceId),columns=array==null?1:ArrayAnchors.Columns(array);
            if(index<0){var old=array.DormantCells?.FirstOrDefault(c=>c.InstanceId==rule.SourceInstanceId);index=old==null?0:old.Row*columns+old.Column;}
            bool grid=array?.Kind==PlacementRuleKind.RectangularArray;
            using(var f=new Fields("Область действия оформления"))
            {
                f.Height=430;
                f.Choice("Применять к","scope",choices,current.SliceKind==ArraySliceKind.Perimeter?"Perimeter":choices.ContainsKey(current.Kind.ToString())?current.Kind.ToString():"Instance");
                f.Choice("Столбец / элемент","column",Roles(),current.Kind==AnnotationScopeKind.Role?current.ColumnRole.ToString():"Cell");
                f.Number("Индекс столбца (с 1)","x",current.Kind==AnnotationScopeKind.Role?current.Column+1:index%columns+1);
                f.Choice("Ряд","row",Roles(),current.Kind==AnnotationScopeKind.Role?current.RowRole.ToString():"Cell");
                f.Number("Индекс ряда (с 1)","y",current.Kind==AnnotationScopeKind.Role?current.Row+1:index/columns+1);
                var selected=current.Cells??new List<ArrayCell>();
                f.TextField(grid?"Ячейки: столбец:ряд; …":"Элементы: 1; 3; …","cells",selected.Count>0?string.Join("; ",selected.Select(c=>grid?(c.Column+1)+":"+(c.Row+1):(c.Column+1).ToString())):grid?(index%columns+1)+":"+(index/columns+1):(index+1).ToString());
                Action enabled=()=>{
                    bool role=f.Get("scope")=="Role";f.EnabledField("column",role);f.EnabledField("x",role&&f.Get("column")=="Cell");
                    f.EnabledField("row",role&&grid);f.EnabledField("y",role&&grid&&f.Get("row")=="Cell");f.EnabledField("cells",f.Get("scope")=="SelectedCells");
                };
                f.Changed("scope",enabled);f.Changed("column",enabled);f.Changed("row",enabled);enabled();
                f.ValidateFields=()=>{
                    if(f.Get("scope")=="SelectedCells"&&ArrayExclusions.Parse(f.Get("cells"),grid).Count==0)throw new InvalidOperationException("Укажите ячейки.");
                    if(f.Get("scope")=="Role")foreach(var key in grid?new[]{"x","y"}:new[]{"x"})
                    {double v=f.Value(key);if(v<1||v>200||v!=Math.Round(v))throw new InvalidOperationException("Индекс должен быть целым числом от 1 до 200.");}
                };
                if(AcApp.ShowModalDialog(f)!=DialogResult.OK)return false;
                string choice=f.Get("scope");
                var cells=choice=="Pick"?pickCells(array):choice=="SelectedCells"?ArrayExclusions.Parse(f.Get("cells"),grid):new List<ArrayCell>();
                if(cells==null)return false;
                var kind=choice=="Pick"?AnnotationScopeKind.SelectedCells:choice=="Perimeter"?AnnotationScopeKind.Array:(AnnotationScopeKind)Enum.Parse(typeof(AnnotationScopeKind),choice);
                rule.Scope=new AnnotationScope{Kind=kind,SliceKind=choice=="Perimeter"?ArraySliceKind.Perimeter:ArraySliceKind.All,InstanceId=rule.SourceInstanceId,
                    ArrayRuleId=array?.Id??Guid.Empty,ColumnRole=(ArrayAnchorRole)Enum.Parse(typeof(ArrayAnchorRole),f.Get("column")),
                    RowRole=grid?(ArrayAnchorRole)Enum.Parse(typeof(ArrayAnchorRole),f.Get("row")):ArrayAnchorRole.First,
                    Column=(int)f.Value("x")-1,Row=grid?(int)f.Value("y")-1:0,
                    Cells=cells};
                return true;
            }
        }
        static AnnotationTemplate RuleTemplate(AssemblyViews.ViewData d,Guid id)
        {
            return new AnnotationTemplate{Dimension=d.Dimensions?.FirstOrDefault(x=>x.Id==id),Leader=d.Leaders?.FirstOrDefault(x=>x.Id==id),
                Axis=d.Axes?.FirstOrDefault(x=>x.Id==id),Break=d.Breaks?.FirstOrDefault(x=>x.Id==id),Callout=d.SectionCallouts?.FirstOrDefault(x=>x.Id==id)};
        }
        static bool CreateOrConfigureRule(AssemblyMark mark,AssemblyViews.ViewData data,AnnotationLink link)
        {
            if(link.Rule!=null)
            {
                if(link.Rule.Template.Weld!=null)throw new InvalidOperationException("Область изображения шва задаётся логическим соединением. Откройте NAANNOLINKS → Соединения.");
                return ConfigureRuleScope(mark,link.Rule);
            }
            var source=ArrayAnchors.Current(mark,link.Anchor);
            if(source==null||source.InstanceId==Guid.Empty)throw new InvalidOperationException("Выберите действующую привязку к детали.");
            var template=KotNode.Core.Json.Copy(RuleTemplate(data,link.OwnerId));template.Validate();
            foreach(var a in template.Anchors())
            {
                if(a.ArrayRuleId==Guid.Empty)continue;
                var effective=ArrayAnchors.Current(mark,a);
                if(effective==null)throw new InvalidOperationException("Сначала восстановите привязки исходного оформления.");
                a.InstanceId=effective.InstanceId;a.ArrayRuleId=Guid.Empty;a.Secondary=effective.Secondary;
            }
            var rule=new AnnotationRule{OwnerViewId=data.Id,SourceInstanceId=source.InstanceId,Template=template,
                Scope=new AnnotationScope{InstanceId=source.InstanceId}};
            if(!ConfigureRuleScope(mark,rule))return false;
            AnnotationRules.Validate(new[]{rule},data.Id);
            link.Remove();if(data.AnnotationRules==null)data.AnnotationRules=new List<AnnotationRule>();data.AnnotationRules.Add(rule);
            mark.Schema=Math.Max(mark.Schema,30);return true;
        }
        static bool EditRuleTemplate(AnnotationRule rule)
        {
            var t=rule.Template;
            using(var f=new Fields("Общие свойства правила оформления"))
            {
                if(t.Dimension!=null){f.TextField("Текст (пусто — размер)","text",t.Dimension.TextOverride);f.Number("Отступ X","x",t.Dimension.OffsetX);f.Number("Отступ Y","y",t.Dimension.OffsetY);}
                else if(t.Leader!=null){f.TextField("Текст (пусто — автоматически)","text",t.Leader.CustomText);f.Number("Отступ полки X","x",t.Leader.LandingOffsetX);f.Number("Отступ полки Y","y",t.Leader.LandingOffsetY);}
                else if(t.Axis!=null){f.Check("Горизонтальная ось","h",t.Axis.Horizontal);f.Check("Вертикальная ось","v",t.Axis.Vertical);f.Number("Выход осей, мм на бумаге","size",t.Axis.OverhangScale);}
                else if(t.Break!=null)f.Number("Амплитуда / ширина (0…0,5)","size",t.Break.AmplitudeRatio);
                else if(t.Callout!=null)f.TextField("Обозначение разреза","text",t.Callout.Label);
                if(t.Line!=null){f.Choice("Отображение","mode",new Dictionary<string,string>{{"Auto","Автоматически"},{"Visible","Видимая"},{"Hidden","Скрытая"},{"Suppressed","Подавлена"}},t.Line.Mode.ToString());f.Number("Начало (0…1)","from",t.Line.From);f.Number("Конец (0…1)","to",t.Line.To);}
                if(t.Weld!=null){f.Number("Отступ изображения шва, мм","offset",t.Weld.OffsetMm);f.Check("Скрытое изображение","hidden",t.Weld.IsHidden);}
                if(AcApp.ShowModalDialog(f)!=DialogResult.OK)return false;
                if(t.Line!=null){t.Line.Mode=(ViewLineMode)Enum.Parse(typeof(ViewLineMode),f.Get("mode"));t.Line.From=f.Value("from");t.Line.To=f.Value("to");}
                if(t.Weld!=null){t.Weld.OffsetMm=f.Value("offset");t.Weld.IsHidden=f.Checked("hidden");}
                if(t.Dimension!=null){t.Dimension.TextOverride=f.Get("text");t.Dimension.OffsetX=f.Value("x");t.Dimension.OffsetY=f.Value("y");}
                if(t.Leader!=null){t.Leader.CustomText=f.Get("text");t.Leader.LandingOffsetX=f.Value("x");t.Leader.LandingOffsetY=f.Value("y");}
                if(t.Axis!=null){t.Axis.Horizontal=f.Checked("h");t.Axis.Vertical=f.Checked("v");t.Axis.OverhangScale=f.Value("size");}
                if(t.Break!=null)t.Break.AmplitudeRatio=f.Value("size");
                if(t.Callout!=null)t.Callout.Label=f.Get("text");
                t.Validate();return true;
            }
        }
    }
}
