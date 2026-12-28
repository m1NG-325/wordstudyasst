using System.IO;
using System.Text.Json.Nodes;
namespace WordStudyDesktop;

static class CollocationQuestionChecks
{
    internal static JsonObject Run(string fixture){
        var states=JsonNode.Parse(File.ReadAllText(fixture))!["states"]!.AsArray().Select(s=>s!.AsArray()).ToArray();
        var identity=SessionStore.QuestionHash(states[0]);
        if(states.Any(s=>CollocationQuestion.Identity(s)==null||SessionStore.QuestionHash(s)!=identity))throw new Exception("Selections/counters/examples split one collocation question");
        if(SessionStore.PageHash(states[0])==SessionStore.PageHash(states[^1]))throw new Exception("Execution checkpoint lost page-state changes");
        var different=states[0].DeepClone().AsArray();different.First(r=>r!["text"]!.ToString()=="construct")!["text"]="design";
        if(SessionStore.QuestionHash(different)==identity)throw new Exception("Different headwords merged");
        different=states[0].DeepClone().AsArray();different.First(r=>r!["text"]!.ToString()=="sky")!["text"]="bridge";
        if(SessionStore.QuestionHash(different)==identity)throw new Exception("Different option grids merged");
        var synonyms=states.Select(s=>s.DeepClone().AsArray()).ToArray();
        foreach(var state in synonyms)state.First(r=>r!["text"]!.ToString().Contains("commonly used",StringComparison.OrdinalIgnoreCase))!["text"]="Choose the synonyms of";
        var synonymId=SessionStore.QuestionHash(synonyms[0]);
        if(synonymId==identity||synonyms.Any(s=>CollocationQuestion.Identity(s)?.StartsWith("synonym|")!=true||SessionStore.QuestionHash(s)!=synonymId))throw new Exception("Synonym progress mixed with collocation progress");
        string folder=Path.Combine(Path.GetTempPath(),"wsa-collocation-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        try{
            var store=new SessionStore(folder);store.BeginOrResume();
            foreach(var state in states){store.Submitted(state);store.Feedback("correct");}
            var reopened=new SessionStore(folder);
            if(reopened.Active?["questionHash"]?.ToString()!=identity||reopened.Active?["pageHash"]?.ToString()!=SessionStore.PageHash(states[^1]))throw new Exception("Persisted logical identity or execution checkpoint changed");
            var report=reopened.Report(reopened.Active!["id"]!.ToString());
            var questions=report["events"]!.AsArray().Where(e=>e?["questionId"]!=null).Select(e=>e!["questionId"]!.ToString()).Distinct().Count();
            if(questions!=1)throw new Exception("One multi-answer question produced multiple question IDs");
            return new JsonObject{["states"]=states.Length,["logicalQuestions"]=questions,["differentTargetsSeparated"]=true,["differentGridsSeparated"]=true,["pageCheckpointPreserved"]=true,["livePracticeUsed"]=false};
        }finally{Directory.Delete(folder,true);}
    }
}
