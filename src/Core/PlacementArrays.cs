using System;
using System.Collections.Generic;
using System.Linq;

namespace KotNode.Core
{

public sealed class ArraySlotIdentity
{
    public int Column { get; set; }
    public int Row { get; set; }
    public Guid InstanceId { get; set; }
}

public static class PlacementArrays
{
    public static void ValidateDormant(AssemblyMark mark)
    {
        var ids=new HashSet<Guid>();var active=new HashSet<Guid>(mark.Instances.Select(i=>i.Id));
        foreach(var rule in mark.PlacementRules??new List<PlacementRule>())
        {
            var cells=rule.DormantCells;if(cells==null||cells.Count==0)continue;
            Guard.Require(mark.Schema>=23&&IsArray(rule.Kind)&&cells.Count<=39999,"История мест массива требует версии модели 23.");
            var slots=new HashSet<string>();
            foreach(var cell in cells)
            {
                Guard.Require(cell!=null&&cell.Column>=0&&cell.Column<200&&cell.Row>=0&&cell.Row<200&&
                    (cell.Column!=0||cell.Row!=0)&&cell.InstanceId!=Guid.Empty&&
                    ids.Add(cell.InstanceId)&&!active.Contains(cell.InstanceId)&&slots.Add(cell.Column+":"+cell.Row),"Повреждена история идентификаторов массива.");
            }
        }
    }

	public static bool IsArray(PlacementRuleKind kind)
	{
		if (kind != PlacementRuleKind.LinearArray && kind != PlacementRuleKind.CircularArray)
		{
			return kind == PlacementRuleKind.RectangularArray;
		}
		return true;
	}

	public static int Count(string expression, IDictionary<string, double> values)
	{
		double num = FormulaEngine.Evaluate(expression, values);
		Guard.Require(num >= 1.0 && num <= 200.0 && Math.Abs(num - Math.Round(num)) < 1E-09, "Количество элементов массива должно быть целым числом от 1 до 200.");
		return (int)Math.Round(num);
	}

	internal static void Resize(AssemblyMark mark, PlacementRule rule, PartInstance source, int columns, int rows, SolveReport report)
	{
		List<Guid> list = rule.GeneratedInstanceIds ?? new List<Guid>();
		int num = ((rule.GridColumns > 0) ? rule.GridColumns : columns);
		Dictionary<string, Guid> dictionary = new Dictionary<string, Guid>();
		for (int i = 0; i < list.Count; i++)
		{
			dictionary[(i + 1) % num + "," + (i + 1) / num] = list[i];
		}
        var dormant=rule.DormantCells??new List<ArraySlotIdentity>();
		List<Guid> list2 = new List<Guid>();
		for (int j = 0; j < rows; j++)
		{
			for (int k = 0; k < columns; k++)
			{
				if (k == 0 && j == 0)
				{
					continue;
				}
				Guid id = Guid.Empty;
				bool flag;
				if (rule.Kind == PlacementRuleKind.RectangularArray)
				{
					flag = dictionary.TryGetValue(k + "," + j, out id);
				}
				else
				{
					flag = list2.Count < list.Count;
					if (flag)
					{
						id = list[list2.Count];
					}
				}
				if (!flag || !mark.Instances.Any((PartInstance partInstance) => partInstance.Id == id))
				{
                    if(!flag)
                    {
                        var old=dormant.SingleOrDefault(c=>c.Column==k&&c.Row==j);
                        id=old?.InstanceId??Guid.NewGuid();
                        if(old!=null)dormant.Remove(old);
                    }
					mark.Instances.Add(new PartInstance
					{
						Id = id,
						PartId = source.PartId,
						Placement = Json.Copy(source.Placement)
					});
					report.AddedInstances.Add(id);
				}
				list2.Add(id);
			}
		}
		List<Guid> removed = list.Except(list2).ToList();
		Guard.Require(!mark.PlacementRules.Any((PlacementRule r) => r.Id != rule.Id && (removed.Contains(r.TargetInstanceId) || removed.Contains(r.ReferenceInstanceId))), "Удаляемые элементы используются другими правилами. Сначала измените зависимые правила.");
		Guard.Require(!(mark.EndPlaneLinks ?? new List<EndPlaneLink>()).Any((EndPlaneLink l) => removed.Contains(l.MemberInstanceId) || removed.Contains(l.PlateInstanceId)), "Удаляемые элементы используются связями торцов. Сначала измените эти связи.");
        foreach(var id in removed)
        {
            int slot=list.IndexOf(id)+1;
            int x=rule.Kind==PlacementRuleKind.RectangularArray?slot%num:slot;
            int y=rule.Kind==PlacementRuleKind.RectangularArray?slot/num:0;
            dormant.RemoveAll(c=>c.Column==x&&c.Row==y);
            dormant.Add(new ArraySlotIdentity{Column=x,Row=y,InstanceId=id});
        }
        rule.DormantCells=dormant.Count==0?null:dormant;
        if(dormant.Count>0)mark.Schema=Math.Max(mark.Schema,23);
		mark.Instances.RemoveAll((PartInstance partInstance) => removed.Contains(partInstance.Id));
		report.RemovedInstances.AddRange(removed);
		rule.GeneratedInstanceIds = list2;
		rule.GridColumns = ((rule.Kind == PlacementRuleKind.RectangularArray) ? columns : 0);
	}

	public static List<Guid> Remove(AssemblyMark mark, Guid ruleId)
	{
		PlacementRule placementRule = mark.PlacementRules.Single((PlacementRule r) => r.Id == ruleId);
		HashSet<Guid> rules = new HashSet<Guid> { ruleId };
		HashSet<Guid> removed = new HashSet<Guid>(placementRule.GeneratedInstanceIds ?? new List<Guid>());
		bool flag;
		do
		{
			flag = false;
			foreach (PlacementRule item in mark.PlacementRules.Where((PlacementRule r) => !rules.Contains(r.Id) && IsArray(r.Kind) && removed.Contains(r.TargetInstanceId)))
			{
				rules.Add(item.Id);
				removed.UnionWith(item.GeneratedInstanceIds ?? new List<Guid>());
				flag = true;
			}
		}
		while (flag);
		Guard.Require(!mark.PlacementRules.Any((PlacementRule r) => !rules.Contains(r.Id) && (removed.Contains(r.TargetInstanceId) || removed.Contains(r.ReferenceInstanceId))), "Элементы массива используются другими правилами. Сначала измените зависимые правила.");
		Guard.Require(!(mark.EndPlaneLinks ?? new List<EndPlaneLink>()).Any((EndPlaneLink l) => removed.Contains(l.MemberInstanceId) || removed.Contains(l.PlateInstanceId)), "Элементы массива используются связями торцов. Сначала измените эти связи.");
		mark.PlacementRules.RemoveAll((PlacementRule r) => rules.Contains(r.Id));
		mark.Instances.RemoveAll((PartInstance i) => removed.Contains(i.Id));
		return removed.ToList();
	}

	public static void ConvertToGrid(AssemblyMark mark, Guid ruleId)
	{
		AssemblyMark assemblyMark = Json.Copy(mark);
		SolveReport report = ParametricEngine.Solve(assemblyMark);
		PlacementRule root = assemblyMark.PlacementRules.Single((PlacementRule r) => r.Id == ruleId);
		Guard.Require(root.Kind == PlacementRuleKind.LinearArray, "Выберите исходный линейный массив по X.");
		Func<string, double> func = (string e) => FormulaEngine.Evaluate(string.IsNullOrWhiteSpace(e) ? "0" : e, report.Values);
		Guard.Require(Math.Abs(func(root.ExprY)) + Math.Abs(func(root.ExprZ)) < 1E-09 && Math.Abs(func(root.ExprX)) > 1E-09, "Исходный массив должен идти только по X опоры.");
		List<Guid> list = new Guid[1] { root.TargetInstanceId }.Concat(root.GeneratedInstanceIds).ToList();
		List<PlacementRule> list2 = new List<PlacementRule>();
		foreach (Guid id in list)
		{
			List<PlacementRule> list3 = assemblyMark.PlacementRules.Where((PlacementRule r) => r.Id != root.Id && r.Kind == PlacementRuleKind.LinearArray && r.TargetInstanceId == id && r.ReferenceInstanceId == root.ReferenceInstanceId).ToList();
			Guard.Require(list3.Count == 1, "Для каждого элемента ряда X нужен один линейный массив по Y с той же опорой.");
			PlacementRule placementRule = list3[0];
			Guard.Require(Math.Abs(func(placementRule.ExprX)) + Math.Abs(func(placementRule.ExprZ)) < 1E-09 && Math.Abs(func(placementRule.ExprY)) > 1E-09, "Поперечные массивы должны идти только по Y опоры.");
			if (list2.Count > 0)
			{
				Guard.Require(placementRule.ExprCount == list2[0].ExprCount && placementRule.ExprY == list2[0].ExprY, "Количество и формулы шага Y должны совпадать во всех поперечных массивах.");
			}
			list2.Add(placementRule);
		}
		List<Guid> list4 = new List<Guid>();
		for (int num = 0; num <= list2[0].GeneratedInstanceIds.Count; num++)
		{
			for (int num2 = 0; num2 < list.Count; num2++)
			{
				if (num2 != 0 || num != 0)
				{
					list4.Add((num == 0) ? list[num2] : list2[num2].GeneratedInstanceIds[num - 1]);
				}
			}
		}
		Guard.Require(list4.Count + 1 <= 200, "В сетке допускается не более 200 элементов.");
		Guard.Require(list4.All((Guid guid) => mark.Instances.Any((PartInstance i) => i.Id == guid)), "Сначала примените существующие массивы, затем объедините их в сетку.");
		PlacementRule placementRule2 = mark.PlacementRules.Single((PlacementRule r) => r.Id == ruleId);
        placementRule2.DormantCells=null;
		placementRule2.Kind = PlacementRuleKind.RectangularArray;
		placementRule2.ExprCountY = list2[0].ExprCount;
		placementRule2.ExprY = list2[0].ExprY;
		placementRule2.GridColumns = list.Count;
		placementRule2.GeneratedInstanceIds = list4;
		HashSet<Guid> obsolete = new HashSet<Guid>(list2.Select((PlacementRule r) => r.Id));
		mark.PlacementRules.RemoveAll((PlacementRule r) => obsolete.Contains(r.Id));
		mark.Schema = Math.Max(mark.Schema, 14);
	}
}

}
