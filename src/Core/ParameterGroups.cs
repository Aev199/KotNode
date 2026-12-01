using System;

namespace KotNode.Core
{

public static class ParameterGroups
{
	public static string Suggest(MarkParameter parameter)
	{
		string text = (parameter.Name ?? "").ToLowerInvariant();
		if (text.Contains("anchor") || text.Contains("bend") || text == "l_head" || text == "l_tail" || text.Contains("mandrel"))
		{
			return "Анкеры";
		}
		if (text.Contains("base"))
		{
			return "Закладная деталь";
		}
		if (text.Contains("support"))
		{
			return "Опорный лист";
		}
		if (text.Contains("pipe"))
		{
			return "Труба";
		}
		if (text.Contains("rib") || text == "h_tail")
		{
			return "Рёбра";
		}
		if (text == "alpha")
		{
			return "Общие";
		}
		if (!string.IsNullOrWhiteSpace(parameter.Formula))
		{
			return "Вычисляемые";
		}
		return "Общие";
	}

	public static bool Matches(MarkParameter parameter, string group, string search, int mode)
	{
		if (!string.IsNullOrEmpty(group) && !string.Equals(parameter.Group ?? "", group, StringComparison.Ordinal))
		{
			return false;
		}
		bool flag = !string.IsNullOrWhiteSpace(parameter.Formula);
		if ((mode == 1 && flag) || (mode == 2 && !flag))
		{
			return false;
		}
		search = (search ?? "").Trim();
		if (search.Length != 0)
		{
			return new string[4] { parameter.Name, parameter.Label, parameter.Formula, parameter.Group }.AnyContains(search);
		}
		return true;
	}

	private static bool AnyContains(this string[] fields, string search)
	{
		for (int i = 0; i < fields.Length; i++)
		{
			if ((fields[i] ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0)
			{
				return true;
			}
		}
		return false;
	}
}

}
