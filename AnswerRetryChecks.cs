using System.Text.Json.Nodes;

namespace WordStudyDesktop;

static class AnswerRetryChecks
{
    internal static async Task<JsonObject> Run(){
        int checks=0,calls=0;var retries=new List<int>();var stamp=DateTime.UtcNow;
        void Check(bool value){if(!value)throw new Exception($"Answer retry regression failed at check {checks+1}");checks++;}
        Task Recover(Exception e,int retry){retries.Add(retry);return Task.CompletedTask;}
        await AnswerRetry.Run(()=>{calls++;return Task.CompletedTask;},Recover,new(stamp),CancellationToken.None);
        Check(calls==1&&retries.Count==0);
        calls=0;retries.Clear();
        await AnswerRetry.Run(()=>{if(++calls<3)throw new TimeoutException();return Task.CompletedTask;},Recover,new(stamp),CancellationToken.None);
        Check(calls==3&&retries.SequenceEqual(new[]{1,2}));
        calls=0;retries.Clear();
        try{await AnswerRetry.Run(()=>{calls++;throw new TimeoutException("last error");},Recover,new(stamp),CancellationToken.None);throw new Exception("Expected stop");}
        catch(RetryExhaustedException e){Check(calls==3&&retries.SequenceEqual(new[]{1,2})&&e.InnerException?.Message=="last error");}
        calls=0;retries.Clear();
        try{await AnswerRetry.Run(()=>{calls++;throw new TimeoutException();},(e,n)=>{retries.Add(n);throw new Exception("re-read failed");},new(stamp),CancellationToken.None);throw new Exception("Expected stop");}
        catch(RetryExhaustedException){Check(calls==1&&retries.SequenceEqual(new[]{1,2}));}
        calls=0;retries.Clear();
        try{await AnswerRetry.Run(()=>{calls++;throw new OperationCanceledException();},Recover,new(stamp),CancellationToken.None);throw new Exception("Expected cancellation");}
        catch(OperationCanceledException){Check(calls==1&&retries.Count==0);}
        calls=0;
        try{await AnswerRetry.Run(()=>{calls++;throw new PracticeCompletedException();},Recover,new(stamp),CancellationToken.None);throw new Exception("Expected completed practice to stop");}
        catch(PracticeCompletedException){Check(calls==1&&retries.Count==0);}
        calls=0;
        try{await AnswerRetry.Run(()=>{calls++;throw new VerificationRequiredException();},Recover,new(stamp),CancellationToken.None);throw new Exception("Expected verification");}
        catch(VerificationRequiredException){Check(calls==1&&retries.Count==0);}
        calls=0;
        try{await AnswerRetry.Run(()=>{calls++;throw new SilentListeningUnavailableException();},Recover,new(stamp),CancellationToken.None);throw new Exception("Expected silent wait to stop without OCR retries");}
        catch(SilentListeningUnavailableException){Check(calls==1&&retries.Count==0);}
        calls=0;
        try{await AnswerRetry.Run(()=>{calls++;throw new TargetWindowInactiveException();},Recover,new(stamp),CancellationToken.None);throw new Exception("Expected window pause");}
        catch(TargetWindowInactiveException){Check(calls==1&&retries.Count==0);}
        var state=new RetryState(stamp);calls=0;
        await AnswerRetry.Run(()=>{if(++calls==1)throw new Exception();return Task.CompletedTask;},Recover,state,CancellationToken.None);
        state.ObserveProgress(stamp);calls=0;retries.Clear();
        try{await AnswerRetry.Run(()=>{calls++;throw new Exception();},Recover,state,CancellationToken.None);throw new Exception("Expected stop without progress");}
        catch(RetryExhaustedException){Check(calls==2&&retries.SequenceEqual(new[]{2}));}
        state.ObserveProgress(stamp.AddSeconds(1));calls=0;retries.Clear();
        try{await AnswerRetry.Run(()=>{calls++;throw new Exception();},Recover,state,CancellationToken.None);throw new Exception("Expected stop");}
        catch(RetryExhaustedException){Check(calls==3&&retries.SequenceEqual(new[]{1,2}));}
        int clicks=0;bool pending=false;retries.Clear();
        try{await AnswerRetry.Run(()=>{if(!pending){clicks++;pending=true;}throw new Exception("wait for feedback");},Recover,new(stamp),CancellationToken.None);throw new Exception("Expected stop");}
        catch(RetryExhaustedException){Check(clicks==1&&retries.Count==2);}
        int captures=0;retries.Clear();
        try{
            await AnswerRetry.Run(()=>ListeningRecovery.Resolve(()=>Task.FromResult(false),_=>{captures++;throw new LowConfidenceHearingException("low");},()=>{},CancellationToken.None,(_,_)=>Task.CompletedTask,maxCaptures:1),Recover,new(stamp),CancellationToken.None);
            throw new Exception("Expected stop");
        }catch(RetryExhaustedException){Check(captures==3&&retries.Count==2);}
        var original=new JsonObject{["text"]="the",["x"]=100,["y"]=400,["w"]=40,["h"]=28};
        var top=original.DeepClone().AsObject();top["y"]=170;
        var other=original.DeepClone().AsObject();other["x"]=350;
        var grid=original.DeepClone().AsObject();
        Check(ReferenceEquals(Accessible.AnswerChunk(new JsonArray(top,other,grid),original),grid));
        try{Accessible.AnswerChunk(new JsonArray(top.DeepClone(),other.DeepClone()),original);throw new Exception("Expected moved chunk stop");}
        catch(PageChangedException){checks++;}
        {
            var page=JsonNode.Parse("""
                [{"text":"返回","x":53,"y":67,"w":49,"h":28},
                 {"text":"Choose the words commonly used together with","x":30,"y":159,"w":500,"h":28},
                 {"text":"shield","x":197,"y":202,"w":70,"h":33},
                 {"text":"提示：本题有6个答案，选中4个即可通过。","x":30,"y":269,"w":500,"h":28},
                 {"text":"剩余机会：","x":30,"y":306,"w":100,"h":28},
                 {"text":"5","x":135,"y":306,"w":14,"h":28},
                 {"text":"还需选中：","x":173,"y":306,"w":100,"h":28},
                 {"text":"3","x":278,"y":306,"w":14,"h":28},
                 {"text":"effect","x":400,"y":388,"w":60,"h":33}]
                """)!.AsArray();
            var moving=page.DeepClone().AsArray();
            foreach(var item in moving.Where(r=>r!["text"]!.ToString() is "5" or "3")) {
                item!["y"]=(int)item["y"]!-4;item["w"]=(int)item["w"]!+4;item["h"]=(int)item["h"]!+8;
            }
            moving=new JsonArray(moving.OrderBy(r=>(int)r!["y"]!).ThenBy(r=>(int)r!["x"]!).Select(r=>r!.DeepClone()).ToArray());
            Check(Accessible.SameRows(page,moving));Check(Accessible.SameRows(moving,page));
            Check(Accessible.CollocationCountersSettled(page));Check(!Accessible.CollocationCountersSettled(moving));
            var changed=moving.DeepClone().AsArray();changed.First(r=>r!["text"]!.ToString()=="5")!["text"]="4";
            Check(!Accessible.SameRows(page,changed));
            changed=page.DeepClone().AsArray();changed[2]!["text"]="different";Check(!Accessible.SameRows(page,changed));
            changed=page.DeepClone().AsArray();changed[8]!["x"]=(int)changed[8]!["x"]!+10;Check(!Accessible.SameRows(page,changed));
            changed=page.DeepClone().AsArray();changed.RemoveAt(changed.Count-1);Check(!Accessible.SameRows(page,changed));
            var duplicate=page.DeepClone().AsArray();duplicate.Add(page[8]!.DeepClone());
            Check(Accessible.SameRows(duplicate,duplicate.DeepClone().AsArray()));
        }
        {
            JsonObject Row(string text,int x,int y,int w,int h)=>new(){["text"]=text,["x"]=x,["y"]=y,["w"]=w,["h"]=h};
            var page=new JsonArray(Row("返回",58,68,55,33),Row("pal - - - -",126,165,106,47),
                Row("a",33,170,17,36),Row("color",56,170,65,36),
                Row("调色板",33,241,82,33),Row(" 提交",179,403,269,61),Row(" 跳过",25,1053,268,64));
            page[1]!["editable"]=true;
            page[5]!["control"]="ControlType.Button";
            var entry=new FillEntry(page,new(){["kind"]="fill",["ids"]=new JsonArray(1),["text"]="palette"});
            var typed=page.DeepClone().AsArray();
            foreach(var (piece,index) in "palette".Select((piece,index)=>(piece,index)))
                typed.Add(Row(piece.ToString(),135+14*index,231,17,36));
            typed[1]!["inputValue"]="palette";
            typed[5]!["y"]=410;
            Check(ReferenceEquals(entry.FindSubmit(typed),typed[5])&&FillEntry.HasExistingText(typed[1]!));
            typed[1]!.AsObject().Remove("inputValue");
            Check(ReferenceEquals(entry.FindSubmit(typed),typed[5]));
            var changed=typed.DeepClone().AsArray();changed[4]!["text"]="另一道题";
            Check(entry.FindSubmit(changed)==null&&!entry.HasSamePrompt(changed));
            changed=typed.DeepClone().AsArray();changed.Add(Row("回答正确",57,280,65,19));
            Check(FillEntry.HasFeedback(changed)&&entry.FindSubmit(changed)==null);
            changed=typed.DeepClone().AsArray();changed.Add(Row("提交",180,350,270,60));
            Check(entry.FindSubmit(changed)==null);
            changed=typed.DeepClone().AsArray();changed.RemoveAt(5);
            Check(entry.HasSamePrompt(changed)&&entry.FindSubmit(changed)==null);
        }
        foreach(string option in new[]{"a. 频繁的；经常的","A. 频繁的","a.频繁的","adj. 频繁的","adjective 频繁的","n. 许可；允许","vi. 允许；同意"}){
            Check(MeaningText.IsOption(option));
            Check(MeaningText.ReadFeedback(option,new[]{"\ue69b"})==(1,false));
            Check(MeaningText.ReadFeedback(option,new[]{"\ue605"})==(-1,false));
            Check(MeaningText.ReadFeedback(option,new[]{"\ue6bd"})==(0,true));
            Check(MeaningText.ReadFeedback(option,Array.Empty<string>())==(0,false));
        }
        foreach(string body in new[]{"a","Mary","frequent","a frequent quarrel","由…主宰"}){
            Check(!MeaningText.IsOption(body));
            Check(MeaningText.ReadFeedback(body,new[]{"\ue69b"})==(0,false));
        }
        {
            JsonArray Page(params string[] options)=>new(new[]{"返回","播放按钮","播放"}.Concat(options)
                .Select(text=>(JsonNode)new JsonObject{["text"]=text,["feedback"]=0,["modal"]=false}).ToArray());
            var old=Page("n. 种，物种","n. 持续时间，期间","n. 要素；因素","n. 液体；流质");
            var current=Page("n. 流质；液体","n. 种，物种","n. 狭长区域","n. 怠慢；忽视，忽略");
            Check(PendingChoiceRecovery.CanRelease(old,current,current,false));
            Check(!PendingChoiceRecovery.CanRelease(old,old,old,false));
            Check(PendingChoiceRecovery.CanRelease(old,old,old,true));
            Check(!PendingChoiceRecovery.CanRelease(old,current,old,true));
            var marked=current.DeepClone().AsArray();marked[4]!["feedback"]=1;
            Check(!PendingChoiceRecovery.CanRelease(old,marked,marked,true));
            marked[4]!["feedback"]=-1;
            Check(!PendingChoiceRecovery.CanRelease(old,marked,marked,true));
            marked[4]!["feedback"]=0;marked[4]!["selectedMeaning"]=true;
            Check(!PendingChoiceRecovery.CanRelease(old,marked,marked,true));
            var continued=current.DeepClone().AsArray();continued.Add(new JsonObject{["text"]="继续"});
            Check(!PendingChoiceRecovery.CanRelease(old,continued,continued,true));
            var incomplete=Page("n. 种，物种","n. 狭长区域");
            Check(!PendingChoiceRecovery.CanRelease(old,incomplete,incomplete,true));
            var modal=current.DeepClone().AsArray();modal[3]!["modal"]=true;
            Check(!PendingChoiceRecovery.CanRelease(old,modal,modal,true));
            var translating=current.DeepClone().AsArray();translating.Add(new JsonObject{["text"]="当前答案的中文翻译"});
            Check(!PendingChoiceRecovery.CanRelease(old,translating,translating,true));
            var partial=Page("n. 流质；液体","n. 种，物种","n. 狭长区域");
            Check(!PendingChoiceRecovery.CanRelease(old,partial,partial,true));
        }
        var feedback=new CollocationFeedback();
        Check(feedback.Observe((2,2),(1,2),false,200)==0);
        Check(feedback.Observe((2,2),(1,2),true,300)==0);
        Check(feedback.Observe((2,2),(1,1),false,450)==0);
        Check(feedback.Observe((2,2),(1,1),true,600)==0);
        Check(feedback.Observe((2,2),(1,1),true,800)==1);
        feedback=new CollocationFeedback();
        Check(feedback.Observe((2,2),(1,2),true,500)==0);
        Check(feedback.Observe((2,2),(1,2),true,700)==-1);
        feedback=new CollocationFeedback();
        Check(feedback.Observe((1,1),(0,1),false,300)==0);
        Check(feedback.Observe((1,1),(0,0),true,600)==0);
        Check(feedback.Observe((1,1),(0,0),true,800)==1);
        JsonArray ResumePage(params string[] labels)=>new(labels.Select(text=>(JsonNode)new JsonObject{["text"]=text}).ToArray());
        Check(!PracticeCompletion.CanResume(ResumePage("加载中","返回")));
        Check(!PracticeCompletion.CanResume(ResumePage("继续任务","自学任务","班级任务","继续")));
        Check(!PracticeCompletion.CanResume(ResumePage("选择单词","开始练习","继续")));
        Check(!PracticeCompletion.CanResume(ResumePage("安全验证","请点击下方按钮进行安全验证")));
        Check(PracticeCompletion.CanResume(ResumePage("返回","advertise","词义","继续")));
        Check(PracticeCompletion.CanResume(ResumePage("返回","播放按钮","跳过")));
        Check(PracticeCompletion.CanResume(ResumePage("返回","还需选中： 2","campaign")));
        return new JsonObject{["ok"]=true,["checks"]=checks,["additionalRetries"]=2,["maximumAttempts"]=3,["liveClicks"]=false};
    }
}
