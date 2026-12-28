namespace WordStudyDesktop;

sealed class LowConfidenceHearingException(string message) : Exception(message);
sealed class SilentListeningUnavailableException() : Exception("暂未确认听力答案，已暂停。可手动作答后继续，或在模型设置里延长免播放等待");

static class ListeningRecovery
{
    internal const int SilentWaitMilliseconds=8_000;
    // WeChat can defer its current-topic write for about a minute (59 s in
    // the reported species question). Stop early on success; allow a small
    // margin past that commit interval instead of pausing at 45 seconds.
    internal const int SilentRecoveryMilliseconds=62_000;

    internal static async Task WaitForSilentCache(Func<CancellationToken,Task<bool>> metadata,Func<bool> canPoll,
        Action waiting,Action onMiss,CancellationToken token,
        Func<int,CancellationToken,Task>? delay=null,Func<long>? elapsed=null,
        Func<bool>? canWaitForUpdate=null,Action? waitingForUpdate=null)
    {
        var clock=System.Diagnostics.Stopwatch.StartNew();
        elapsed??=()=>clock.ElapsedMilliseconds;
        delay??=((ms,ct)=>Task.Delay(ms,ct));
        bool lookupTimedOut=false;
        async Task<bool> Poll(int budget,int initialInterval,int interval,Func<bool> shouldPoll,Action? onFirstMiss){
            long end=elapsed()+budget;
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(budget);
            var waitToken=deadline.Token;
            bool checking=false;
            long lookupStarted=0;
            try{
                bool first=true;
                for(int wait=initialInterval;;wait=interval){
                    waitToken.ThrowIfCancellationRequested();
                    checking=true;
                    lookupStarted=elapsed();
                    bool found=await metadata(waitToken);
                    waitToken.ThrowIfCancellationRequested();
                    checking=false;
                    if(found)return true;
                    if(!shouldPoll())break;
                    if(first)onFirstMiss?.Invoke();
                    first=false;
                    long remaining=end-elapsed();
                    if(remaining<=0)break;
                    await delay((int)Math.Min(remaining,wait),waitToken);
                    if(elapsed()>=end)break;
                }
            }catch(OperationCanceledException) when(deadline.IsCancellationRequested&&!token.IsCancellationRequested){
                lookupTimedOut=checking&&elapsed()-lookupStarted>=1_000;
            }
            return false;
        }
        if(await Poll(SilentWaitMilliseconds,250,500,canPoll,waiting))return;
        token.ThrowIfCancellationRequested();
        if(!lookupTimedOut&&canWaitForUpdate?.Invoke()==true){
            waitingForUpdate?.Invoke();
            if(await Poll(SilentRecoveryMilliseconds,1000,1000,canWaitForUpdate,null))return;
        }
        token.ThrowIfCancellationRequested();
        onMiss();
        throw new SilentListeningUnavailableException();
    }

    internal static bool Reliable(string heard,double confidence)=>
        !string.IsNullOrWhiteSpace(heard)&&!heard.Contains("[unk]")&&double.IsFinite(confidence)&&confidence>=.7;

    internal static bool ReliableQuiet(string heard,double confidence,bool uniqueChoice)=>
        uniqueChoice&&Reliable(heard,confidence)&&confidence is >=.90 and <=1;

    internal static async Task Resolve(Func<Task<bool>> metadata,Func<int,Task>? capture,
        Action retry,CancellationToken token,Func<int,CancellationToken,Task>? delay=null,int maxCaptures=2,
        IReadOnlyList<int>? prePlaybackWaits=null,Func<bool>? canPoll=null,Action? onSilentMiss=null)
    {
        delay??=((ms,ct)=>Task.Delay(ms,ct));
        for(int attempt=1;attempt<=maxCaptures;attempt++){
            token.ThrowIfCancellationRequested();
            if(await metadata())return;
            if(attempt==1&&prePlaybackWaits!=null)foreach(int ms in prePlaybackWaits){
                if(canPoll?.Invoke()==false)break;
                await delay(ms,token);token.ThrowIfCancellationRequested();
                if(await metadata())return;
            }
            token.ThrowIfCancellationRequested();
            if(capture==null){onSilentMiss?.Invoke();throw new SilentListeningUnavailableException();}
            try{await capture(attempt);await metadata();return;}
            catch(LowConfidenceHearingException){
                foreach(int ms in new[]{200,400,800}){
                    await delay(ms,token);token.ThrowIfCancellationRequested();
                    if(await metadata())return;
                }
                if(attempt==maxCaptures)throw;
                retry();
            }
        }
    }
}
