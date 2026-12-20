using System.Globalization;
using System.Text;

namespace SlideClock;

/// Presentation-only hardware display names. Stable identity never depends on the friendly label.
internal static class DisplayNames
{
    public static string Clean(string? raw)
    {
        if(string.IsNullOrWhiteSpace(raw))return "";
        var printable=new StringBuilder();
        foreach(var rune in raw.EnumerateRunes())
        {
            var category=Rune.GetUnicodeCategory(rune);
            if(category is UnicodeCategory.Format or UnicodeCategory.Surrogate or UnicodeCategory.OtherNotAssigned)continue;
            if(category==UnicodeCategory.Control||Rune.IsWhiteSpace(rune))
            {
                if(printable.Length>0&&printable[^1]!=' ')printable.Append(' ');
            }
            else printable.Append(rune);
        }
        var tidy=printable.ToString().Trim();
        var elements=StringInfo.ParseCombiningCharacters(tidy);
        return elements.Length>32?tidy[..elements[31]]+"…":tidy;
    }

    public static string Describe(IReadOnlyCollection<DisplayOutput> outputs)
    {
        if(outputs.Count==0)return "";
        if(outputs.Count==1)return outputs.First().Name;
        var labels=outputs.Where(x=>x.Name.Length>0).GroupBy(x=>x.Name,StringComparer.OrdinalIgnoreCase)
            .Select(g=>g.Count()==1?g.Key:$"{g.Key} ×{g.Count()}").ToList();
        if(outputs.Any(x=>x.Name.Length==0))labels.Add(labels.Count==0?"设备名称不可用":"部分设备名称不可用");
        return $"复制到 {outputs.Count} 台显示器 · {string.Join("、",labels)}";
    }
}