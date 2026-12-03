using System;
using System.Collections.Generic;
using System.Linq;
namespace KotNode.Core
{
    public static class WeldGroups
    {
        public static Guid Join(AssemblyMark mark,IList<ViewWeldOverlay> all,IEnumerable<Guid> picked,string name,double leg,ViewWeldStyle style)
        {
            var ids=new HashSet<Guid>(picked);
            var selected=all.Where(w=>ids.Contains(w.Id)).ToList();
            Guard.Require(selected.Count>0,"Не выбраны швы.");
            var definitions=new HashSet<Guid>(selected.Select(w=>w.DefinitionId).Where(id=>id!=Guid.Empty));
            var members=all.Where(w=>ids.Contains(w.Id)||definitions.Contains(w.DefinitionId)).ToList();
            Guard.Require(members.All(w=>w.EndSectionAnchor==null),"Профили Т1/e/g не имеют общего катета. Выберите обычные угловые швы.");
            var definition=new WeldDefinition{Name=name??"",LegMm=leg,Style=style,UseSharedSectionDisplay=true,MinimumSectionSizePaperMm=WeldCatalog.Effective(mark,selected[0]).MinimumSectionSizePaperMm};definition.Validate();
            Guard.Require(style!=ViewWeldStyle.Hidden,"Выберите заводской или монтажный тип; видимость задаётся для изображения.");
            // Validate and resolve all existing definitions before mutating anything.
            var visibility=members.ToDictionary(w=>w.Id,w=>WeldCatalog.Effective(mark,w).IsHidden);
            mark.Schema=Math.Max(mark.Schema,27);mark.WeldDefinitions.Add(definition);
            foreach(var w in members){w.IsHidden=visibility[w.Id];w.DefinitionId=definition.Id;w.LegMm=leg;w.Style=style;}
            foreach(var rule in mark.WeldConnectionRules??new List<WeldConnectionRule>())
                if(definitions.Contains(rule.DefinitionId))rule.DefinitionId=definition.Id;
            return definition.Id;
        }
        public static HashSet<Guid> RemovalIds(IList<ViewWeldOverlay> all,Guid selected,bool wholeGroup)
        {
            var w=all.SingleOrDefault(x=>x.Id==selected);Guard.Require(w!=null,"Шов не найден.");
            if(wholeGroup&&w.DefinitionId!=Guid.Empty)
                return new HashSet<Guid>(all.Where(x=>x.DefinitionId==w.DefinitionId).Select(x=>x.Id));
            Guid group=w.GroupId==Guid.Empty?w.Id:w.GroupId;
            return new HashSet<Guid>(all.Where(x=>x.Id==group||x.GroupId==group||x.Id==selected).Select(x=>x.Id));
        }
    }
}
