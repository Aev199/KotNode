using System;
using System.Collections.Generic;
using System.Linq;
namespace KotNode.Core
{
    public sealed class ArrayCell
    {
        public int Column { get; set; }
        public int Row { get; set; }
    }
    public static class ArrayExclusions
    {
        public static void Validate(AssemblyMark mark)
        {
            foreach(var rule in mark.PlacementRules??new List<PlacementRule>())
            {
                var cells=rule.ExcludedCells??new List<ArrayCell>();if(cells.Count==0)continue;
                Guard.Require(mark.Schema>=21&&PlacementArrays.IsArray(rule.Kind),"Исключения элементов требуют массива и версии модели 21.");
                Guard.Require(cells.Count<=200&&cells.All(c=>c!=null&&c.Column>=0&&c.Column<200&&c.Row>=0&&c.Row<200&&
                    (rule.Kind==PlacementRuleKind.RectangularArray||c.Row==0)),"Неверные ячейки исключений массива.");
                Guard.Require(cells.Select(c=>c.Column+":"+c.Row).Distinct().Count()==cells.Count,"Ячейка исключена дважды.");
            }
        }
        public static HashSet<Guid> ExcludedIds(AssemblyMark mark)
        {
            var result=new HashSet<Guid>();if(mark==null)return result;
            if(mark.Schema>=53)result.UnionWith(mark.Instances.Where(i=>i.Inactive).Select(i=>i.Id));
            foreach(var rule in mark.PlacementRules??new List<PlacementRule>())
            {
                if(!PlacementArrays.IsArray(rule.Kind))continue;
                var slots=ArrayAnchors.Cells(rule);int columns=ArrayAnchors.Columns(rule);
                foreach(var cell in rule.ExcludedCells??new List<ArrayCell>())
                {
                    if(cell.Column>=columns)continue;
                    int index=cell.Row*columns+cell.Column;
                    if(index>=0&&index<slots.Count)result.Add(slots[index]);
                }
            }
            return result;
        }
        // Empty instance IDs belong to non-part anchors (for example weld leaders).
        public static bool IsActive(AssemblyMark mark,Guid instance)=>instance==Guid.Empty||!ExcludedIds(mark).Contains(instance);
        public static void Set(AssemblyMark mark,Guid instance,bool excluded)
        {
            var owner=ArrayAnchors.Owner(mark,instance);Guard.Require(owner!=null,"Выбранная деталь не входит в массив.");
            int slot=ArrayAnchors.Cells(owner).IndexOf(instance),columns=ArrayAnchors.Columns(owner);
            var cell=new ArrayCell{Column=slot%columns,Row=slot/columns};
            if(owner.ExcludedCells==null)owner.ExcludedCells=new List<ArrayCell>();
            owner.ExcludedCells.RemoveAll(c=>c.Column==cell.Column&&c.Row==cell.Row);
            if(excluded)owner.ExcludedCells.Add(cell);
            mark.Schema=Math.Max(mark.Schema,21);
        }
        public static List<ArrayCell> Parse(string text,bool grid)
        {
            var result=new List<ArrayCell>();
            foreach(var token in (text??"").Split(new[]{';',',',' ','\r','\n'},StringSplitOptions.RemoveEmptyEntries))
            {
                var pair=token.Split(':');int x,y=1;
                Guard.Require(pair.Length==(grid?2:1)&&int.TryParse(pair[0],out x)&&x>=1&&x<=200,"Номер места должен быть от 1 до 200; для сетки: столбец:ряд.");
                if(grid)Guard.Require(int.TryParse(pair[1],out y)&&y>=1&&y<=200,"Неверный ряд исключённой ячейки.");
                x=int.Parse(pair[0]);
                Guard.Require(!result.Any(c=>c.Column==x-1&&c.Row==y-1),"Ячейка указана дважды.");
                result.Add(new ArrayCell{Column=x-1,Row=y-1});
            }
            return result;
        }
        public static string Format(PlacementRule rule)=>string.Join("; ",(rule.ExcludedCells??new List<ArrayCell>()).OrderBy(c=>c.Row).ThenBy(c=>c.Column)
            .Select(c=>rule.Kind==PlacementRuleKind.RectangularArray?(c.Column+1)+":"+(c.Row+1):(c.Column+1).ToString()));
    }
}
