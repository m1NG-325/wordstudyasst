using System.IO;
using System.Text.Json.Nodes;
namespace WordStudyDesktop;

static class DiagnosticChecks
{
    internal static JsonObject Run(string fixture,string output){
        Directory.CreateDirectory(output);
        JsonArray Rows()=>new(new JsonObject{["text"]="fixture word"},new JsonObject{["text"]="noun 甲"},new JsonObject{["text"]="noun 乙"},new JsonObject{["text"]="noun 丙"});
        void Start(SessionStore s,JsonArray rows){s.BeginAttempt(rows);s.Diagnostic("page_detected",new(){["page"]=SessionStore.DiagnosticText(rows),["fixture"]=true});}
        void Model(SessionStore s,string answer){string call=Guid.NewGuid().ToString();s.ModelEvents(new(new JsonObject{["type"]="model_started",["callId"]=call,["modelInput"]="Fixture: choose the meaning of word",["fixture"]=true},new JsonObject{["type"]="model_completed",["callId"]=call,["rawOutput"]=answer,["fixture"]=true}));}
        void Save(SessionStore s,string filename){string id=s.Active!["id"]!.ToString();s.Complete("user_confirmed");var report=s.Report(id);report["app"]!["fixture"]=true;File.WriteAllText(Path.Combine(output,filename),report.ToJsonString());}
        var single=new SessionStore(Path.Combine(output,"single"));single.BeginOrResume();var rows=Rows();
        foreach(bool correct in new[]{false,true}){
            Start(single,rows);Model(single,correct?"2":"1");var plan=new JsonObject{["kind"]="choice",["ids"]=new JsonArray(correct?2:1),["source"]="model-unverified"};single.Decision(plan,12);single.Submitted(rows);single.Diagnostic("action_executed",new(){["parsedAction"]=SessionStore.DiagnosticAction(plan),["fixture"]=true});single.Feedback(correct?"correct":"wrong",correct?"noun 乙":"noun 甲");
        }
        if(single.Active!["questionNumber"]!.GetValue<int>()!=1)throw new Exception("Retry became another question");
        string priorAttempt=single.Active["attemptId"]!.ToString();
        var resultCard=Rows();resultCard.Add(new JsonObject{["text"]="继续"});single.BeginPage(resultCard);
        if(single.Active["questionNumber"]!.GetValue<int>()!=1||single.Active["attemptId"]!.ToString()!=priorAttempt)throw new Exception("Result continuation allocated another question or attempt");
        Save(single,"single-report.json");
        var states=JsonNode.Parse(File.ReadAllText(fixture))!["states"]!.AsArray();
        var multi=new SessionStore(Path.Combine(output,"multi"));multi.BeginOrResume();
        foreach(var state in states.Take(states.Count-1)){
            var page=state!.AsArray();Start(multi,page);var plan=new JsonObject{["kind"]="collocation",["ids"]=new JsonArray(5),["source"]="model-unverified"};multi.Decision(plan,10);multi.Submitted(page);multi.Feedback("correct","fixture chip");
        }
        if(multi.Active!["questionNumber"]!.GetValue<int>()!=1||multi.Active["submitted"]!.GetValue<int>()!=4)throw new Exception("Multi-answer numbering uses attempt count");
        Save(multi,"multi-report.json");
        var remote=new SessionStore(Path.Combine(output,"server"));remote.BeginOrResume();Start(remote,Rows());remote.Decision(new(){["kind"]="choice",["ids"]=new JsonArray(1),["source"]="server-bank"},4);remote.Submitted(Rows());remote.Feedback("correct","SERVER_PRIVATE_ANSWER");Save(remote,"server-report.json");
        if(File.ReadAllText(Path.Combine(output,"server-report.json")).Contains("SERVER_PRIVATE_ANSWER"))throw new Exception("Server answer leaked into diagnostic report");
        var pendingPath=Path.Combine(output,"pending");var pending=new SessionStore(pendingPath);pending.BeginOrResume();Start(pending,Rows());Model(pending,"1");pending.Submitted(Rows());string attempt=pending.Active!["attemptId"]!.ToString();var reopened=new SessionStore(pendingPath);
        if(reopened.Active?["attemptId"]?.ToString()!=attempt)throw new Exception("Attempt correlation lost across restart");
        var snapshot=reopened.Report(reopened.Active!["id"]!.ToString());snapshot["app"]!["fixture"]=true;File.WriteAllText(Path.Combine(output,"pending-report.json"),snapshot.ToJsonString());
        reopened.Feedback("correct","noun 甲");reopened.MarkNavigation();Start(reopened,Rows());
        if(reopened.Active!["questionNumber"]!.GetValue<int>()!=2)throw new Exception("Identical following question was merged after navigation");
        return new(){["singleRetryQuestionCount"]=1,["multiQuestionCount"]=1,["multiAttempts"]=4,["restartPreservesAttempt"]=true,["serverAnswerRedacted"]=true,["livePracticeUsed"]=false};
    }
}
