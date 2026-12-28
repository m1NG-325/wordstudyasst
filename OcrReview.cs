using System.Drawing;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
namespace WordStudyDesktop;

static class OcrReview
{
    static string Key(string value)=>new(value.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
    static Rectangle Bounds(JsonNode row)=>new(row["x"]!.GetValue<int>(),row["y"]!.GetValue<int>(),row["w"]!.GetValue<int>(),row["h"]!.GetValue<int>());
    internal static JsonArray Agree(JsonArray primary,JsonArray secondary){
        var merged=primary.DeepClone().AsArray();
        foreach(var node in merged){
            if(node is not JsonObject row||row["x"]==null||row["w"]==null)continue;
            var box=Bounds(row);if(box.Width<1||box.Height<1)continue;
            var candidates=secondary.Where(item=>{
                if(item?["x"]==null)return false;var other=Bounds(item);var intersection=Rectangle.Intersect(box,other);
                return intersection.Width>0&&intersection.Height>0&&(double)intersection.Width*intersection.Height/Math.Max(1,Math.Min((long)box.Width*box.Height,(long)other.Width*other.Height))>.65;
            }).ToArray();
            if(candidates.Length!=1)continue;
            string original=row["text"]!.ToString(),review=candidates[0]!["text"]!.ToString();double score=candidates[0]!["score"]?.GetValue<double>()??0;
            if(Key(original)==Key(review)&&score>=.9){row["reviewed"]=true;row["score"]=Math.Max(row["score"]?.GetValue<double>()??1,.95);}
            else if(score>=.95&&!string.IsNullOrEmpty(Key(original))&&!string.IsNullOrEmpty(Key(review))){
                // Independent accessibility/OCR disagreement is not an answer.
                row["reviewConflict"]=true;row["score"]=Math.Min(row["score"]?.GetValue<double>()??1,.84);
            }
        }
        return merged;
    }
}
