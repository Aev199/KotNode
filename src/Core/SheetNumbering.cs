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
            return Combine(Contributions(drawing,sheet,onlyNode));
        }

        static IEnumerable<SheetSpecItem> Contributions(DrawingNodes drawing,DrawingSheet sheet,Guid? onlyNode)
        {
            Refresh(drawing);
            var numbers=sheet.Positions.ToDictionary(p=>p.Key,p=>p.Number);
            foreach(var node in drawing.Nodes.Where(n=>sheet.NodeIds.Contains(n.Id)&&(!onlyNode.HasValue||n.Id==onlyNode.Value)))
            {
                var excluded=ArrayExclusions.ExcludedIds(node);
                var counts=node.Instances.Where(i=>!excluded.Contains(i.Id)).GroupBy(i=>i.PartId).ToDictionary(g=>g.Key,g=>g.LongCount());
                foreach(var part in node.Parts.Where(p=>p.IncludeInSpec))
                    if(counts.TryGetValue(part.Id,out var count))
                        yield return new SheetSpecItem{Number=numbers[PartIdentity.Key(part)],Part=part,Count=count,Nodes=new List<string>{node.Code}};
            }
        }

        static List<SheetSpecItem> Combine(IEnumerable<SheetSpecItem> items)
            =>items.GroupBy(i=>i.Number).OrderBy(g=>g.Key).Select(g=>new SheetSpecItem{
                Number=g.Key,Part=g.First().Part,Count=g.Sum(i=>i.Count),Nodes=g.SelectMany(i=>i.Nodes).Distinct().ToList()}).ToList();

        static double Mass(IEnumerable<SheetSpecItem> items)=>items.Sum(i=>i.Part.UnitMassKg()*i.Count);
        static string FormatMass(double mass)=>mass.ToString("0.00",CultureInfo.InvariantCulture);
        static string[] Row(SheetSpecItem item)
        {
            double unitMass=item.Part.UnitMassKg();
            return new[]{item.Number.ToString(CultureInfo.InvariantCulture),AssemblyReporting.Designation(item.Part),
                item.Part.Name,item.Count.ToString(CultureInfo.InvariantCulture),FormatMass(unitMass),
                FormatMass(unitMass*item.Count),item.Part.Material};
        }
        static string[] Total(string text,double mass)=>new[]{"","",text,"","",FormatMass(mass),""};

        public static TablePlan Specification(DrawingNodes drawing,DrawingSheet sheet,Guid? onlyNode=null)
        {
            var items=Contributions(drawing,sheet,onlyNode).ToList();
            double mass=Mass(items);
            var rows=new List<string[]>{new[]{onlyNode.HasValue?"Спецификация узла "+drawing.Nodes.Single(n=>n.Id==onlyNode.Value).Code+" — "+sheet.Name:"Спецификация — "+sheet.Name},
                new[]{"Поз.","Обозначение / профиль","Наименование","Кол.","Масса ед., кг","Масса, кг","Материал"}};
            var merged=new List<int>{0};
            if(items.Any(i=>Guard.Text(i.Part.SpecificationSection)))
            {
                var sections=items.GroupBy(i=>Guard.Text(i.Part.SpecificationSection)?i.Part.SpecificationSection.Trim():"Прочие детали",
                    StringComparer.OrdinalIgnoreCase);
                foreach(var section in sections)
                {
                    merged.Add(rows.Count);
                    rows.Add(new[]{section.Key});
                    rows.AddRange(Combine(section).Select(Row));
                    rows.Add(Total("Итого по разделу",Mass(section)));
                }
            }
            else rows.AddRange(Combine(items).Select(Row));
            rows.Add(Total("Итого:",mass));
            return new TablePlan{Title=rows[0][0],Rows=rows,ColumnWidths=new[]{5.0,23.0,19.0,5.5,11.5,9.0,9.5},MergedRows=merged.ToArray(),TotalMassKg=mass};
        }
        public static TablePlan Details(DrawingNodes drawing,DrawingSheet sheet)
        {
            var items=Items(drawing,sheet).Where(i=>PartDetailLayout.IsPlate(i.Part)).ToList();
            string title="Ведомость деталей — "+sheet.Name+(items.Count==0?" (нет учитываемых плоских листов)":"");
            var plan=new TablePlan{Title=title,ColumnWidths=new[]{5.0,22.0,19.0,18.0,9.5,6.0,10.0},
                MergedRows=new[]{0},DetailSketches=new Dictionary<int,PartDefinition>(),TotalMassKg=Mass(items)};
            plan.Rows.Add(new[]{title});
            plan.Rows.Add(new[]{"Поз.","Эскиз","Наименование","Габариты и обработка, мм","Материал","Кол.","Масса, кг"});
            foreach(var item in items)
            {
                plan.DetailSketches.Add(plan.Rows.Count,item.Part);
                plan.Rows.Add(new[]{item.Number.ToString(CultureInfo.InvariantCulture),"",item.Part.Name,PartDetailLayout.Dimensions(item.Part),
                    item.Part.Material,item.Count.ToString(CultureInfo.InvariantCulture),FormatMass(item.Part.UnitMassKg()*item.Count)});
            }
            return plan;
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
