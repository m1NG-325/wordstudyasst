using System.Text.Json.Nodes;

namespace WordStudyDesktop;

static class PendingChoiceRecovery
{
    static string? UnansweredPage(JsonArray rows){
        if(rows.Any(r=>r?["modal"]?.GetValue<bool>()==true||
            (r?["feedback"]?.GetValue<int>()??0)!=0||r?["selectedMeaning"]?.GetValue<bool>()==true||
            r?["text"]?.ToString().Trim() is "继续" or "下一题" or "继续学习" or "回答正确" or "回答错误" or "再试一次"))return null;
        var options=rows.Where(r=>MeaningText.IsOption(r?["text"]?.ToString()??"")).ToArray();
        if(options.Length is <3 or >12||options.Select(r=>r!["text"]!.ToString().Trim()).Distinct().Count()!=options.Length)return null;
        // A newly revealed translation can precede the feedback icon. It is
        // result-page content, not evidence that another question appeared.
        if(rows.Any(r=>{
            string text=r?["text"]?.ToString().Trim()??"";
            return text is not ("返回" or "播放" or "播放按钮")&&!MeaningText.IsOption(text)&&text.Any(c=>c is >= '\u4e00' and <= '\u9fff');
        }))return null;
        var text=rows.Where(r=>r?["text"]?.ToString().Trim() is not ("返回" or "播放" or "播放按钮"))
            .Select(r=>r!["text"]!.ToString().Trim());
        return string.Join("\n",text);
    }
    internal static bool CanRelease(JsonArray original,JsonArray first,JsonArray second,bool verificationInterrupted){
        string? before=UnansweredPage(original),current=UnansweredPage(first),stable=UnansweredPage(second);
        return before!=null&&current!=null&&current==stable&&
            original.Count(r=>MeaningText.IsOption(r?["text"]?.ToString()??""))==first.Count(r=>MeaningText.IsOption(r?["text"]?.ToString()??""))&&
            (current!=before||verificationInterrupted);
    }
}

sealed partial class MainForm
{
    bool verificationInterruptedPending;
    void CompleteCurrentSession(){Sessions.Complete("user_confirmed");ClearPendingState();}
    void ClearPendingState(){
        pending=null;pendingRows=null;pendingShot?.Dispose();pendingShot=null;
        navigationRows=null;fillEntry=null;plan=null;resumeFence=false;
        transcript="";listeningRows=null;listeningAttempt=0;observedCorrect=false;verificationInterruptedPending=false;
    }
    async Task<bool> RecoverInterruptedChoice(){
        if(pending?["kind"]?.ToString()!="choice"||pendingRows==null||rows==null)return false;
        var first=rows.DeepClone().AsArray();
        if(!PendingChoiceRecovery.CanRelease(pendingRows,first,first,verificationInterruptedPending))return false;
        await Task.Delay(150,Token);await Read(false);
        if(!PendingChoiceRecovery.CanRelease(pendingRows,first,rows!,verificationInterruptedPending))return false;
        JournalAnswer("submission-unconfirmed-page-changed",pending,pendingRows);
        Sessions.Diagnostic("submission_interrupted",new(){["verificationInterrupted"]=verificationInterruptedPending,["outcome"]="unconfirmed"});
        Sessions.ResolveCheckpoint();ClearPendingState();
        Say("页面已恢复到待答题状态，已保留上一题未确认记录，重新读取当前题");
        return true;
    }
}
