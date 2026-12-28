using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace WordStudyDesktop;

sealed class FillNeedsInputException(string message) : Exception(message);

// Keep an answer tied to its original question until the page accepts a submit.
sealed class FillEntry(JsonArray original,JsonObject action)
{
    internal JsonArray Original {get;}=original;
    internal JsonObject Action {get;}=action;
    internal string Word=>Action["text"]!.ToString();
    JsonNode Field=>Original[Action["ids"]![0]!.GetValue<int>()]!;
    static string Label(JsonNode? r)=>r?["text"]?.ToString().Trim()??"";
    internal static bool HasFeedback(JsonArray rows)=>rows.Any(r=>Label(r) is "回答正确" or "答对了" or "回答错误" or "再试一次" or "下一题" or "继续" or "继续学习");
    internal static int[] Fields(JsonArray rows){
        var ids=Enumerable.Range(0,rows.Count).Where(i=>rows[i]?["editable"]?.GetValue<bool>()==true).ToArray();
        return ids.Length!=0?ids:Enumerable.Range(0,rows.Count).Where(i=>rows[i]?["inputHint"]?.GetValue<bool>()==true).ToArray();
    }
    internal static bool IsWord(string? value)=>value!=null&&Regex.IsMatch(value.Trim(),@"\A[A-Za-z][A-Za-z'-]{0,39}\z");
    internal static bool HasExistingText(JsonNode field){
        var value=field["inputValue"]?.ToString().Trim();
        if(!IsWord(value))return false;
        var prefix=Regex.Match(Label(field),@"\A([A-Za-z]+)\s*[-_－—﹣]");
        return !prefix.Success||!string.Equals(prefix.Groups[1].Value,value,StringComparison.OrdinalIgnoreCase);
    }
    internal static bool FocusMatches(JsonNode field,Rectangle bounds,Point origin)=>
        Math.Abs(bounds.Left-origin.X-(int)field["x"]!)<=6&&Math.Abs(bounds.Top-origin.Y-(int)field["y"]!)<=6;
    internal bool HasSamePrompt(JsonArray rows){
        // Compare the original clues, ignoring the edit box and extra input suggestions.
        var clues=Original.Where(row=>row!=Field&&Label(row) is not ("" or "返回" or "提交" or "跳过")).Select(Label).ToArray();
        var labels=rows.Select(Label).ToList();
        foreach(var clue in clues){
            if(!labels.Remove(clue))return false;
        }
        return clues.Length>0;
    }
    internal JsonNode? FindSubmit(JsonArray rows){
        if(HasFeedback(rows)||!HasSamePrompt(rows))return null;
        var buttons=rows.Where(row=>Label(row)=="提交"&&(row?["control"]?.ToString() is null or "ControlType.Button")
            &&(row?["score"]?.GetValue<double>()??1)>=.85).Take(2).ToArray();
        return buttons.Length==1?buttons[0]:null;
    }
}
