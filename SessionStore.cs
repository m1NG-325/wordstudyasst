using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace WordStudyDesktop;

sealed class SessionStore
{
    readonly string folder;
    internal JsonObject? Active {get;private set;}
    long timingStarted;
    static long Now=>DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    internal SessionStore(string accountDirectory){
        folder=Path.Combine(accountDirectory,"sessions");Directory.CreateDirectory(folder);
        string pointer=Path.Combine(folder,"active.txt");
        if(File.Exists(pointer)){
            string id=File.ReadAllText(pointer).Trim();
            if(Guid.TryParseExact(id,"D",out _)&&File.Exists(Meta(id))){try{var value=Read(id);if(value["completion"]?.ToString()=="")Active=value;}catch{}}
        }
    }
    static string Id(string id)=>Guid.TryParseExact(id,"D",out _)?id:throw new IOException("无效记录编号");
    string Meta(string id)=>Path.Combine(folder,Id(id)+".json");
    string Events(string id)=>Path.Combine(folder,Id(id)+".jsonl");
    static void Atomic(string path,string text){string temp=path+".tmp";File.WriteAllText(temp,text,Encoding.UTF8);File.Move(temp,path,true);}
    void Save(){if(Active!=null)Atomic(Meta(Active["id"]!.ToString()),Active.ToJsonString());}
    internal void BeginOrResume(){
        if(Active!=null){ResumeTiming();return;}
        string id=Guid.NewGuid().ToString();long now=Now;
        Active=new JsonObject{["id"]=id,["startedAt"]=now,["endedAt"]=0L,["completion"]="",["receipt"]="",["submitted"]=0,["activeDurationMs"]=0L,["awaitingFeedback"]=false};
        ResumeTiming();
        Atomic(Path.Combine(folder,"active.txt"),id);Save();Append("session_started",null,now);
    }
    internal void Append(string type,JsonObject? details=null,long? at=null,string? questionId=null){
        if(Active==null)return;
        var entry=new JsonObject{["type"]=type,["at"]=at??Now};
        if(questionId!=null)entry["questionId"]=questionId;
        if(details!=null)entry["details"]=details.DeepClone();
        string path=Events(Active["id"]!.ToString());
        if(File.Exists(path)){using var existing=File.OpenRead(path);if(existing.Length>0){existing.Seek(-1,SeekOrigin.End);if(existing.ReadByte()!='\n'){existing.Dispose();File.AppendAllText(path,"\n",Encoding.UTF8);}}}
        File.AppendAllText(path,entry.ToJsonString()+"\n",Encoding.UTF8);
    }
    static string Hash(string value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
    internal static string PageHash(JsonArray rows)=>Hash(string.Join("\n",rows.Select(r=>r?["text"]?.ToString()??"")));
    internal static string QuestionHash(JsonArray rows)=>CollocationQuestion.Identity(rows) is string identity?Hash(identity):Hash(string.Join("\n",rows.Select(r=>r?["text"]?.ToString()??"").Where(t=>t.Trim() is not ("回答正确" or "回答错误" or "答对了" or "再试一次" or "继续" or "下一题" or "继续学习"))));
    internal void BeginAttempt(JsonArray rows){
        if(Active==null)return;
        string fingerprint=QuestionHash(rows);
        bool changed=Active["diagnosticFingerprint"]?.ToString()!=fingerprint||Active["questionClosed"]?.GetValue<bool>()==true;
        if(changed){
            Active["diagnosticFingerprint"]=fingerprint;Active["diagnosticQuestionId"]=Guid.NewGuid().ToString();
            Active["questionNumber"]=(Active["questionNumber"]?.GetValue<int>()??0)+1;Active["questionClosed"]=false;
        }
        Active["attemptId"]=Guid.NewGuid().ToString();
        Active["attemptPrepared"]=true;
        Active["multipleAnswers"]=Accessible.CollocationCounts(rows)!=null;
        Save();
        if(changed)Diagnostic("question_started",new(){["question"]=DiagnosticText(rows),["multipleAnswers"]=Active["multipleAnswers"]!.DeepClone()});
    }
    internal static string DiagnosticText(JsonArray rows)=>CollocationQuestion.Identity(rows)??string.Join("\n",rows.Select(r=>r?["text"]?.ToString()??""));
    internal void BeginPage(JsonArray rows){
        // Result cards and continuation controls belong to the preceding attempt.
        // They must not allocate a question or an answer attempt of their own.
        bool continuation=rows.Any(r=>r?["text"]?.ToString().Trim() is "继续" or "下一题" or "继续学习");
        var counts=Accessible.CollocationCounts(rows);
        if(continuation&&(counts==null||counts.Value.Needed==0||counts.Value.Attempts==0))return;
        BeginAttempt(rows);
    }
    internal void Diagnostic(string type,JsonObject? fields=null){
        if(Active==null)return;
        try{
            var e=fields?.DeepClone().AsObject()??new JsonObject();e["type"]=type;e["at"]??=Now;
            if(Active["diagnosticQuestionId"]!=null)e["questionId"]=Active["diagnosticQuestionId"]!.DeepClone();
            if(Active["attemptId"]!=null)e["attemptId"]=Active["attemptId"]!.DeepClone();
            e["questionNumber"]=Active["questionNumber"]?.DeepClone();
            File.AppendAllText(Events(Active["id"]!.ToString()),e.ToJsonString()+"\n",Encoding.UTF8);
        }catch(Exception error) when(error is IOException or UnauthorizedAccessException){/* Diagnostics never drive practice. */}
    }
    internal void ModelEvents(JsonArray? events){
        if(events==null)return;
        foreach(var e in events.OfType<JsonObject>())Diagnostic(e["type"]!.ToString(),e);
    }
    internal void Decision(JsonObject plan,double elapsed){
        var fields=new JsonObject{["source"]=plan["source"]?.DeepClone(),["kind"]=plan["kind"]?.DeepClone(),["durationMs"]=elapsed,
            ["batchReused"]=plan["batchReused"]?.DeepClone(),["batchSize"]=plan["batchSize"]?.DeepClone(),
            ["solverDurationMs"]=plan["solverDurationMs"]?.DeepClone(),["remoteRequests"]=plan["remoteRequests"]?.DeepClone(),["remoteDurationMs"]=plan["remoteDurationMs"]?.DeepClone()};
        if(plan["source"]?.ToString()!="server-bank")fields["parsedAction"]=DiagnosticAction(plan);
        Diagnostic("action_planned",fields);
        if(Active!=null)Active["answerSource"]=plan["source"]?.DeepClone();
    }
    internal static JsonObject DiagnosticAction(JsonObject plan)=>new(){["action"]=plan["kind"]?.DeepClone(),["ids"]=plan["ids"]?.DeepClone(),["text"]=plan["text"]?.DeepClone()};
    internal void MarkNavigation(){if(Active!=null){Active["questionClosed"]=true;Save();}}
    internal void Submitted(JsonArray rows){
        if(Active==null)return;
        if(Active["attemptPrepared"]?.GetValue<bool>()!=true||Active["diagnosticFingerprint"]?.ToString()!=QuestionHash(rows))BeginAttempt(rows);
        Active["attemptPrepared"]=false;
        if(timingStarted!=0){UpdateDuration();ResumeTiming();}
        Active["submitted"]=(Active["submitted"]?.GetValue<int>()??0)+1;Active["awaitingFeedback"]=true;Active["questionHash"]=QuestionHash(rows);Active["pageHash"]=PageHash(rows);Save();
        Diagnostic("answer_intent");
    }
    internal void Feedback(string outcome,string? answer=null){
        if(Active==null)return;Active["awaitingFeedback"]=false;Save();
        var fields=new JsonObject{["confirmed"]=true,["source"]=Active["answerSource"]?.DeepClone(),["multipleAnswers"]=Active["multipleAnswers"]?.DeepClone(),
            ["trainingEligible"]=Active["multipleAnswers"]?.GetValue<bool>()!=true&&Active["answerSource"]?.ToString()!="server-bank"};
        if(Active["answerSource"]?.ToString()!="server-bank"&&answer!=null){fields["answer"]=answer;if(outcome=="correct")fields["correctAnswer"]=answer;}
        Diagnostic(outcome=="correct"?"answer_correct":"answer_wrong",fields);
    }
    internal void ResolveCheckpoint(){if(Active==null)return;Active["awaitingFeedback"]=false;Save();Append("resume_page_changed");}
    internal void ResumeTiming(){if(timingStarted==0)timingStarted=Environment.TickCount64;}
    void UpdateDuration(){if(Active!=null&&timingStarted!=0){Active["activeDurationMs"]=(Active["activeDurationMs"]?.GetValue<long>()??0)+Math.Max(0,Environment.TickCount64-timingStarted);timingStarted=0;}}
    internal void Pause(){if(Active==null||timingStarted==0)return;UpdateDuration();Append("session_paused");Save();}
    internal void Complete(string completion){
        if(Active==null)return;
        if(completion is not ("page_confirmed" or "user_confirmed"))throw new IOException("无效结束方式");
        string id=Active["id"]!.ToString();
        UpdateDuration();
        long end=Math.Max(Now,Active["startedAt"]!.GetValue<long>());Append("session_completed",null,end);Active["completion"]=completion;Active["endedAt"]=end;Active["awaitingFeedback"]=false;Save();Active=null;
        string completed=Path.Combine(folder,"completed");Directory.CreateDirectory(completed);
        Atomic(Path.Combine(completed,id+".json"),Report(id).ToJsonString());
        File.Delete(Path.Combine(folder,"active.txt"));
    }
    internal JsonObject Read(string id)=>JsonNode.Parse(File.ReadAllText(Meta(id)))!.AsObject();
    internal void Activate(string id){
        var record=Read(id);if(record["completion"]?.ToString()!="")throw new IOException("已完成记录不能继续");
        Active=record;Atomic(Path.Combine(folder,"active.txt"),id);
    }
    internal List<JsonObject> Records()=>Directory.EnumerateFiles(folder,"*.json").Select(path=>{
        try{return JsonNode.Parse(File.ReadAllText(path))?.AsObject();}catch{return null;}
    }).Where(value=>value!=null&&Guid.TryParse(value["id"]?.ToString(),out _)).Select(value=>value!).OrderByDescending(value=>value["startedAt"]!.GetValue<long>()).ToList();
    internal void MarkUploaded(string id,string receipt,bool snapshot){
        if(!Regex.IsMatch(receipt,"^[a-f0-9]{32}$"))throw new IOException("服务器未确认接收");
        var record=Read(id);record[snapshot?"snapshotReceipt":"receipt"]=receipt;Atomic(Meta(id),record.ToJsonString());
        if(snapshot){record.Remove("snapshotId");Atomic(Meta(id),record.ToJsonString());File.Delete(Path.Combine(folder,id+".snapshot"));}
        if(Active?["id"]?.ToString()==id)Active=record;
    }
    internal void Delete(string id){
        if(Active?["id"]?.ToString()==id){Active=null;File.Delete(Path.Combine(folder,"active.txt"));}
        File.Delete(Events(id));File.Delete(Meta(id));File.Delete(Path.Combine(folder,id+".snapshot"));
        File.Delete(Path.Combine(folder,"completed",id+".json"));
    }
    internal JsonObject Report(string id){
        var record=Read(id);var events=new JsonArray();
        foreach(string line in File.ReadLines(Events(id))){try{if(JsonNode.Parse(line) is JsonObject entry)events.Add(entry);}catch(System.Text.Json.JsonException){continue;}}
        if(events.Count==0||events[0]?["type"]?.ToString()!="session_started")throw new IOException("记录开始事件缺失，请导出诊断文件");
        bool completed=record["completion"]!.ToString().Length>0;
        var session=new JsonObject{["id"]=id,["startedAt"]=record["startedAt"]!.DeepClone(),["endedAt"]=record["endedAt"]!.DeepClone(),["completion"]=record["completion"]!.DeepClone()};
        if(!completed){
            string snapshot=record["snapshotId"]?.ToString()??Guid.NewGuid().ToString();record["snapshotId"]=snapshot;Atomic(Meta(id),record.ToJsonString());
            if(Active?["id"]?.ToString()==id)Active=record;
            session["snapshotId"]=snapshot;
            // Persist one immutable envelope per snapshot, so retry payloads match.
            string snapshotPath=Path.Combine(folder,id+".snapshot");
            if(File.Exists(snapshotPath))return JsonNode.Parse(File.ReadAllText(snapshotPath))!.AsObject();
        }
        var version=System.Reflection.Assembly.GetExecutingAssembly().GetName().Version!;
        var report=new JsonObject{["schema"]=3,["app"]=new JsonObject{["platform"]="windows",["versionName"]=version.ToString(3),["versionCode"]=version.Major*1000000+version.Minor*10000+version.Build},["device"]=new JsonObject{["system"]=Environment.OSVersion.VersionString,["architecture"]=System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString()},["session"]=session,["summary"]=new JsonObject(),["events"]=events};
        if(!completed)Atomic(Path.Combine(folder,id+".snapshot"),report.ToJsonString());
        return report;
    }
}
