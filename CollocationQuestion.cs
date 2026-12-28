using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace WordStudyDesktop;

static class CollocationQuestion
{
    static string? Relation(string text)
    {
        text=text.Trim();
        if(Regex.IsMatch(text,@"^(?:synonyms?|近义词|同义词)$|^(?:choose|select|pick|find|which)\b.*\b(?:synonyms?|similar meanings?|similar in meaning|closest in meaning|nearest in meaning)\b|^(?:请)?(?:选|找|从|下列).*?(?:近义词|同义词|意思相近|含义相近|意义相近)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))return "synonym";
        return text.Contains("commonly used",StringComparison.OrdinalIgnoreCase)?"collocation":null;
    }
    // Identity excludes changing counters, selection colors and explanation rows.
    // Coordinate-based execution fences continue to use the full current page.
    internal static string? Identity(JsonArray rows)
    {
        var headings=rows.OfType<JsonObject>().Where(r=>Relation(r["text"]?.ToString()??"")!=null).ToArray();
        if(headings.Length!=1||Accessible.CollocationCounts(rows)==null)return null;
        int Y(JsonObject r)=>r["y"]?.GetValue<int>()??0;
        int X(JsonObject r)=>r["x"]?.GetValue<int>()??0;
        string Text(JsonObject r)=>r["text"]?.ToString().Trim()??"";
        var labels=rows.OfType<JsonObject>().Where(r=>Text(r).Contains("剩余机会")||Text(r).Contains("还需选中")).ToArray();
        if(labels.Length==0)return null;
        int counterY=labels.Min(Y);
        var target=rows.OfType<JsonObject>().Where(r=>Y(r)>=Y(headings[0])&&Y(r)<counterY&&Regex.IsMatch(Text(r),@"^[A-Za-z][A-Za-z'-]*$")).ToArray();
        if(target.Length!=1)return null;
        var words=rows.OfType<JsonObject>().Where(r=>Y(r)>counterY&&Regex.IsMatch(Text(r),@"^[A-Za-z][A-Za-z'-]*$")).OrderBy(Y).ThenBy(X).ToArray();
        var groups=new List<List<JsonObject>>();
        foreach(var row in words){if(groups.Count==0||Math.Abs(Y(row)-Y(groups[^1][0]))>12)groups.Add(new());groups[^1].Add(row);}
        var options=new List<string>();var columns=new List<int>();int? previousY=null;
        foreach(var group in groups){
            group.Sort((a,b)=>X(a).CompareTo(X(b)));
            bool separated=group.Count>=2&&group.Zip(group.Skip(1)).All(pair=>X(pair.Second)-X(pair.First)-(pair.First["w"]?.GetValue<int>()??0)>=16);
            if(group.Count==1&&columns.Count>0)separated=columns.Any(x=>Math.Abs(X(group[0])-x)<=12);
            if(!separated||(previousY.HasValue&&Y(group[0])-previousY.Value>120))break;
            options.AddRange(group.Select(Text));columns.AddRange(group.Select(X));previousY=Y(group[0]);
        }
        if(options.Count<2)return null;
        string Normalize(string value)=>value.ToLowerInvariant();
        return Relation(Text(headings[0]))+"|"+Normalize(Text(target[0]))+"|"+string.Join("|",options.Select(Normalize).OrderBy(v=>v,StringComparer.Ordinal));
    }
}
