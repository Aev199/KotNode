using System;
using System.Collections.Generic;
using System.Linq;
namespace KotNode.Core
{
    // One leg/style definition per logical weld; its graphical presentations live
    // in views and sections. Removing a presentation never deletes the definition.
    public sealed class WeldDefinition
    {
        public Guid Id { get; set; }=Guid.NewGuid();
        public string Name { get; set; }="";
        public double LegMm { get; set; }=6;
        public ViewWeldStyle Style { get; set; }=ViewWeldStyle.Site;
        // Distinguish legacy per-presentation settings from an explicit shared
        // choice of null (inherit node), 0 (actual), or positive paper minimum.
        public bool UseSharedSectionDisplay { get; set; }
        public double? MinimumSectionSizePaperMm { get; set; }
        public void Validate()
        {
            Guard.Require(Id!=Guid.Empty&&Guard.Finite(LegMm)&&LegMm>0&&LegMm<=100&&Enum.IsDefined(typeof(ViewWeldStyle),Style),"Неверное определение сварного шва.");
            Guard.Require(!MinimumSectionSizePaperMm.HasValue||(UseSharedSectionDisplay&&Guard.Finite(MinimumSectionSizePaperMm.Value)&&MinimumSectionSizePaperMm.Value>=0&&MinimumSectionSizePaperMm.Value<=20),"Неверный общий размер изображения шва.");
        }
    }
    public static class WeldCatalog
    {
        public static Guid Register(AssemblyMark mark,ViewWeldOverlay w)
        {
            ViewWelds.Validate(w);
            if(w.IsHidden)mark.Schema=Math.Max(mark.Schema,19);
            if(w.SecondSectionAnchor!=null)mark.Schema=Math.Max(mark.Schema,w.TeeAutomaticT1?18:w.EndSectionAnchor!=null?17:w.AllowCornerExtension?16:15);
            if(mark.WeldDefinitions==null)mark.WeldDefinitions=new List<WeldDefinition>();
            if(w.DefinitionId==Guid.Empty)w.DefinitionId=w.GroupId==Guid.Empty?w.Id:w.GroupId;
            if(!mark.WeldDefinitions.Any(d=>d.Id==w.DefinitionId))
            {
                mark.Schema=Math.Max(mark.Schema,2);
                mark.WeldDefinitions.Add(new WeldDefinition{Id=w.DefinitionId,LegMm=w.LegMm,Style=w.Style,UseSharedSectionDisplay=w.MinimumSectionSizePaperMm.HasValue,MinimumSectionSizePaperMm=w.MinimumSectionSizePaperMm});
                if(w.MinimumSectionSizePaperMm.HasValue)mark.Schema=Math.Max(mark.Schema,27);
            }
            return w.DefinitionId;
        }
        public static ViewWeldOverlay Effective(AssemblyMark mark,ViewWeldOverlay w)
        {
            var copy=Json.Copy(w);
            if(w.Style==ViewWeldStyle.Hidden)copy.IsHidden=true;
            if(copy.DefinitionId!=Guid.Empty)
            {
                var definition=mark.WeldDefinitions?.SingleOrDefault(d=>d.Id==copy.DefinitionId);
                Guard.Require(definition!=null,"Отсутствует общее определение сварного шва.");
                definition.Validate();copy.LegMm=definition.LegMm;copy.Style=definition.Style;
                if(definition.UseSharedSectionDisplay)copy.MinimumSectionSizePaperMm=definition.MinimumSectionSizePaperMm;
            }
            if(copy.Style==ViewWeldStyle.Hidden){copy.Style=ViewWeldStyle.Factory;copy.IsHidden=true;}
            return copy;
        }
        public static void SetSectionDisplay(AssemblyMark mark,Guid id,double? minimum)
        {
            var definition=mark.WeldDefinitions?.SingleOrDefault(d=>d.Id==id);
            Guard.Require(definition!=null,"Общее определение сварного шва не найдено.");
            Guard.Require(!minimum.HasValue||(Guard.Finite(minimum.Value)&&minimum.Value>=0&&minimum.Value<=20),"Неверный общий размер изображения шва.");
            definition.UseSharedSectionDisplay=true;definition.MinimumSectionSizePaperMm=minimum;
            mark.Schema=Math.Max(mark.Schema,27);
        }
        public static void Set(AssemblyMark mark,Guid id,double leg,ViewWeldStyle style)
        {
            var definition=mark.WeldDefinitions?.SingleOrDefault(d=>d.Id==id);
            Guard.Require(definition!=null,"Общее определение сварного шва не найдено.");
            var draft=new WeldDefinition{Id=id,LegMm=leg,Style=style};draft.Validate();
            definition.LegMm=leg;definition.Style=style;
        }
    }
}
