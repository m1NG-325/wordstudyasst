using System.Text.Json.Nodes;
namespace WordStudyDesktop;

static class AnswerJournal
{
    internal static JsonObject Entry(string stage,JsonObject answer,JsonArray question,JsonArray? feedback,string? outcome)
    {
        var entry=new JsonObject{["at"]=DateTimeOffset.Now.ToString("O"),["event"]=stage,["outcome"]=outcome};
        if(answer["source"]?.ToString()=="server-bank"){
            entry["source"]="server-bank";entry["kind"]=answer["kind"]?.DeepClone();
        }else{
            entry["plan"]=answer.DeepClone();entry["questionRows"]=question.DeepClone();
            if(outcome!=null)entry["feedbackRows"]=feedback?.DeepClone();
        }
        return entry;
    }
}
