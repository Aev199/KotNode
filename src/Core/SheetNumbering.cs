using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace KotNode.Core
{
    public sealed class SheetPosition
    {
        public string Key { get; set; }
        public int Number { get; set; }
    }
    public sealed class DrawingSheet
    {
        public Guid Id { get; set; }=Guid.NewGuid();
        public string Name { get; set; }="Лист 1";
        public List<Guid> NodeIds { get; set; }=new List<Guid>();
        public List<SheetPosition> Positions { get; set; }=new List<SheetPosition>();
        public int NextNumber { get; set; }=1;
    }
    public sealed class SheetSpecItem
    {
        public int Number { get; set; }
        public PartDefinition Part { get; set; }
        public long Count { get; set; }
        public List<string> Nodes { get; set; }=new List<string>();
    }
    public static class SheetNumbering
    {
        public static void Validate(DrawingNodes drawing)
        {
            var sheets=drawing.Sheets??new List<DrawingSheet>();
            Guard.Require(sheets.All(s=>s!=null)&&sheets.Select(s=>s.Id).Distinct().Count()==sheets.Count,"Повторный идентификатор листа.");
            var assigned=new HashSet<Guid>();var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var sheet in sheets)
            {
                Guard.Require(sheet.Id!=Guid.Empty&&Guard.Text(sheet.Name)&&names.Add(sheet.Name.Trim())&&sheet.NodeIds!=null&&sheet.Positions!=null&&sheet.NextNumber>0,"Неверные данные листа.");
                foreach(var node in sheet.NodeIds)Guard.Require(drawing.Nodes.Any(n=>n.Id==node)&&assigned.Add(node),"Узел отсутствует или уже включён в другой лист.");
                Guard.Require(sheet.Positions.All(p=>p!=null&&p.Number>0&&Guard.Text(p.Key))&&
                    sheet.Positions.Select(p=>p.Number).Distinct().Count()==sheet.Positions.Count&&
                    sheet.Positions.Select(p=>p.Key).Distinct().Count()==sheet.Positions.Count,"Неверный реестр позиций листа.");
                Guard.Require(sheet.Positions.All(p=>p.Number<sheet.NextNumber),"Следующий номер пересекается с реестром позиций.");
            }
        }
        public static DrawingSheet ForNode(DrawingNodes drawing,Guid nodeId)
            =>(drawing.Sheets??new List<DrawingSheet>()).SingleOrDefault(s=>s.NodeIds.Contains(nodeId));
        static IEnumerable<PartDefinition> Parts(DrawingNodes drawing,DrawingSheet sheet)
            =>sheet.NodeIds.Select(id=>drawing.Nodes.Single(n=>n.Id==id)).SelectMany(n=>n.Parts
                .Where(p=>p.IncludeInSpec&&n.Instances.Any(i=>i.PartId==p.Id&&ArrayExclusions.IsActive(n,i.Id))));
        public static void Refresh(DrawingNodes drawing)
        {
            Validate(drawing);
            foreach(var sheet in drawing.Sheets??new List<DrawingSheet>())
            {
                bool initial=sheet.Positions.Count==0;
                foreach(var part in Parts(drawing,sheet))
                {
                    string key=PartIdentity.Key(part);
                    if(sheet.Positions.Any(p=>p.Key==key))continue;
                    int number=sheet.NextNumber;
                    if(initial&&int.TryParse(part.Position,NumberStyles.None,CultureInfo.InvariantCulture,out var preferred)&&preferred>0&&preferred<int.MaxValue&&!sheet.Positions.Any(p=>p.Number==preferred))number=preferred;
                    while(sheet.Positions.Any(p=>p.Number==number))number++;
                    Guard.Require(number<int.MaxValue,"Исчерпан диапазон номеров позиций.");
                    sheet.Positions.Add(new SheetPosition{Key=key,Number=number});sheet.NextNumber=Math.Max(sheet.NextNumber,number+1);
                }
            }
        }
        public static Dictionary<Guid,string> Positions(DrawingNodes drawing,AssemblyMark node)
        {
            Refresh(drawing);var sheet=ForNode(drawing,node.Id);var result=new Dictionary<Guid,string>();
            if(sheet==null)return result;
            foreach(var part in node.Parts.Where(p=>p.IncludeInSpec&&node.Instances.Any(i=>i.PartId==p.Id&&ArrayExclusions.IsActive(node,i.Id))))
                result.Add(part.Id,sheet.Positions.Single(p=>p.Key==PartIdentity.Key(part)).Number.ToString(CultureInfo.InvariantCulture));
            return result;
        }
        public static List<SheetSpecItem> Items(DrawingNodes drawing,DrawingSheet sheet,Guid? onlyNode=null)
        {
            Refresh(drawing);var rows=new Dictionary<int,SheetSpecItem>();
            foreach(var node in drawing.Nodes.Where(n=>sheet.NodeIds.Contains(n.Id)&&(!onlyNode.HasValue||n.Id==onlyNode.Value)))
                foreach(var part in node.Parts.Where(p=>p.IncludeInSpec))
                {
                    int count=node.Instances.Count(i=>i.PartId==part.Id&&ArrayExclusions.IsActive(node,i.Id));if(count==0)continue;
                    int number=sheet.Positions.Single(p=>p.Key==PartIdentity.Key(part)).Number;
                    if(!rows.TryGetValue(number,out var row))rows.Add(number,row=new SheetSpecItem{Number=number,Part=part});
                    row.Count+=count;if(!row.Nodes.Contains(node.Code))row.Nodes.Add(node.Code);
                }
            return rows.Values.OrderBy(r=>r.Number).ToList();
        }
        public static TablePlan Specification(DrawingNodes drawing,DrawingSheet sheet,Guid? onlyNode=null)
        {
            var items=Items(drawing,sheet,onlyNode);double mass=items.Sum(i=>i.Part.UnitMassKg()*i.Count);
            var rows=new List<string[]>{new[]{onlyNode.HasValue?"Спецификация узла "+drawing.Nodes.Single(n=>n.Id==onlyNode.Value).Code+" — "+sheet.Name:"Спецификация — "+sheet.Name},
                new[]{"Поз.","Обозначение / профиль","Наименование","Кол.","Масса ед., кг","Масса, кг","Материал"}};
            foreach(var item in items)rows.Add(new[]{item.Number.ToString(CultureInfo.InvariantCulture),AssemblyReporting.Designation(item.Part),item.Part.Name,
                item.Count.ToString(CultureInfo.InvariantCulture),item.Part.UnitMassKg().ToString("0.00",CultureInfo.InvariantCulture),
                (item.Part.UnitMassKg()*item.Count).ToString("0.00",CultureInfo.InvariantCulture),item.Part.Material});
            rows.Add(new[]{"","","Итого:","","",mass.ToString("0.00",CultureInfo.InvariantCulture),""});
            return new TablePlan{Title=rows[0][0],Rows=rows,ColumnWidths=new[]{5.0,23.0,19.0,5.5,11.5,9.0,9.5},MergedRows=new[]{0},TotalMassKg=mass};
        }
        public static TablePlan SteelConsumption(DrawingNodes drawing,DrawingSheet sheet)
        {
            var summary=Items(drawing,sheet).Select(item=>new VrsSummaryRow
                {
                    Profile=AssemblyReporting.VrsProfile(item.Part),
                    Material=(item.Part.Material??"").Trim(),
                    DetailCount=item.Count,
                    MassKg=item.Part.UnitMassKg()*item.Count
                })
                .GroupBy(s=>s.Profile+"|"+s.Material,StringComparer.OrdinalIgnoreCase)
                .Select(g=>new VrsSummaryRow{Profile=g.First().Profile,Material=g.First().Material,
                    DetailCount=g.Sum(s=>s.DetailCount),MassKg=g.Sum(s=>s.MassKg)});
            return AssemblyReporting.BuildVrs("Ведомость расхода стали — "+sheet.Name,summary);
        }
        public static Dictionary<int,int> Renumber(DrawingNodes drawing,DrawingSheet sheet)
        {
            var active=Items(drawing,sheet).Select(i=>i.Number).ToList();var mapping=active.Select((n,i)=>new{Old=n,New=i+1}).ToDictionary(p=>p.Old,p=>p.New);
            sheet.Positions=sheet.Positions.Where(p=>mapping.ContainsKey(p.Number)).Select(p=>new SheetPosition{Key=p.Key,Number=mapping[p.Number]}).ToList();
            sheet.NextNumber=sheet.Positions.Count+1;return mapping;
        }
    }
}
