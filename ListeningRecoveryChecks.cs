using System.Text.Json.Nodes;

namespace WordStudyDesktop;

static class ListeningRecoveryChecks
{
    internal static async Task<JsonObject> Run()
    {
        int checks=0;
        void Check(bool value){if(!value)throw new Exception("Listening recovery regression failed");checks++;}
        Func<int,CancellationToken,Task> noDelay=(_,token)=>{token.ThrowIfCancellationRequested();return Task.CompletedTask;};
        int metadata=0,captures=0,retries=0;
        var waits=new List<int>();
        Task TrackWait(int ms,CancellationToken token){token.ThrowIfCancellationRequested();waits.Add(ms);return Task.CompletedTask;}
        long elapsed=0;int waiting=0,misses=0;
        Task Advance(int ms,CancellationToken token){token.ThrowIfCancellationRequested();elapsed+=ms;return Task.CompletedTask;}
        await ListeningRecovery.WaitForSilentCache(_=>Task.FromResult(elapsed>=5_500),()=>true,
            ()=>waiting++,()=>misses++,CancellationToken.None,Advance,()=>elapsed);
        Check(waiting==1&&misses==0&&elapsed>=5_500&&elapsed<6_000);
        elapsed=0;
        try{
            await ListeningRecovery.WaitForSilentCache(_=>Task.FromResult(false),()=>true,
                ()=>waiting++,()=>misses++,CancellationToken.None,Advance,()=>elapsed);
            throw new Exception("Expected bounded silent cache wait");
        }catch(SilentListeningUnavailableException){Check(elapsed==ListeningRecovery.SilentWaitMilliseconds&&misses==1);}
        elapsed=0;
        int recoveryStarted=0;
        await ListeningRecovery.WaitForSilentCache(_=>Task.FromResult(elapsed>=39_500),()=>true,
            ()=>{},()=>misses++,CancellationToken.None,Advance,()=>elapsed,()=>true,()=>recoveryStarted++);
        Check(recoveryStarted==1&&elapsed==40_000&&misses==1);
        foreach(long readyAt in new long[]{59_000,69_000}){
            elapsed=0;int lateMisses=0;
            await ListeningRecovery.WaitForSilentCache(_=>Task.FromResult(elapsed>=readyAt),()=>true,
                ()=>{},()=>lateMisses++,CancellationToken.None,Advance,()=>elapsed,()=>true);
            Check(elapsed==readyAt&&lateMisses==0);
        }
        elapsed=0;
        try{
            await ListeningRecovery.WaitForSilentCache(_=>Task.FromResult(false),()=>true,
                ()=>{},()=>misses++,CancellationToken.None,Advance,()=>elapsed,()=>true,()=>recoveryStarted++);
            throw new Exception("Expected recovery deadline");
        }catch(SilentListeningUnavailableException){
            Check(recoveryStarted==2&&elapsed==ListeningRecovery.SilentWaitMilliseconds+ListeningRecovery.SilentRecoveryMilliseconds&&misses==2);
        }
        elapsed=0;
        try{
            await ListeningRecovery.WaitForSilentCache(_=>elapsed>=9_000?throw new TargetWindowInactiveException():Task.FromResult(false),()=>true,
                ()=>{},()=>misses++,CancellationToken.None,Advance,()=>elapsed,()=>true);
            throw new Exception("Expected focus-loss pause");
        }catch(TargetWindowInactiveException){Check(elapsed==9_000&&misses==2);}
        elapsed=0;
        try{
            await ListeningRecovery.WaitForSilentCache(_=>elapsed==0?Task.FromResult(false):throw new PageChangedException("changed"),()=>true,
                ()=>waiting++,()=>misses++,CancellationToken.None,Advance,()=>elapsed);
            throw new Exception("Expected page-change stop");
        }catch(PageChangedException){Check(elapsed==250&&misses==2);}
        using(var waitCancellation=new CancellationTokenSource()){
            try{
                await ListeningRecovery.WaitForSilentCache(_=>Task.FromResult(false),()=>true,()=>waiting++,()=>misses++,waitCancellation.Token,
                    (_,_)=>{waitCancellation.Cancel();return Task.CompletedTask;},()=>0);
                throw new Exception("Expected silent wait cancellation");
            }catch(OperationCanceledException){Check(misses==2);}
        }
        int silentMisses=0;
        try{
            await ListeningRecovery.Resolve(()=>{metadata++;return Task.FromResult(false);},null,()=>retries++,CancellationToken.None,TrackWait,
                prePlaybackWaits:[120,240,500],onSilentMiss:()=>silentMisses++);
            throw new Exception("Expected an explicit silent-only stop");
        }catch(SilentListeningUnavailableException){Check(metadata==4&&silentMisses==1&&retries==0);}
        metadata=0;waits.Clear();
        await ListeningRecovery.Resolve(()=>Task.FromResult(++metadata==3),null,()=>retries++,CancellationToken.None,TrackWait,
            prePlaybackWaits:[120,240,500],onSilentMiss:()=>silentMisses++);
        Check(metadata==3&&silentMisses==1&&waits.SequenceEqual(new[]{120,240}));
        metadata=0;waits.Clear();
        await ListeningRecovery.Resolve(()=>Task.FromResult(++metadata==3),_=>{captures++;return Task.CompletedTask;},()=>{},CancellationToken.None,TrackWait,maxCaptures:1,prePlaybackWaits:[120,240]);
        Check(metadata==3&&captures==0&&waits.SequenceEqual(new[]{120,240}));
        metadata=0;waits.Clear();
        await ListeningRecovery.Resolve(()=>Task.FromResult(false),_=>{Check(waits.SequenceEqual(new[]{120,240}));captures++;return Task.CompletedTask;},()=>{},CancellationToken.None,TrackWait,maxCaptures:1,prePlaybackWaits:[120,240]);
        Check(captures==1);
        captures=0;waits.Clear();
        await ListeningRecovery.Resolve(()=>Task.FromResult(false),_=>{captures++;return Task.CompletedTask;},()=>{},CancellationToken.None,TrackWait,maxCaptures:1,prePlaybackWaits:[120,240],canPoll:()=>false);
        Check(captures==1&&waits.Count==0);
        metadata=0;captures=0;
        try{
            await ListeningRecovery.Resolve(()=>{if(++metadata==2)throw new PageChangedException("changed");return Task.FromResult(false);},_=>{captures++;return Task.CompletedTask;},()=>{},CancellationToken.None,noDelay,maxCaptures:1,prePlaybackWaits:[120,240]);
            throw new Exception("Expected stale-page rejection before playback");
        }catch(PageChangedException){Check(captures==0);}
        metadata=0;
        await ListeningRecovery.Resolve(()=>Task.FromResult(++metadata>=2),_=>{captures++;throw new LowConfidenceHearingException("low");},()=>retries++,CancellationToken.None,noDelay);
        Check(captures==1&&retries==0); // Late current-topic data avoids another click/playback.
        captures=0;retries=0;
        await ListeningRecovery.Resolve(()=>Task.FromResult(false),attempt=>{captures++;if(attempt==1)throw new LowConfidenceHearingException("low");return Task.CompletedTask;},()=>retries++,CancellationToken.None,noDelay);
        Check(captures==2&&retries==1);
        metadata=0;string heard="";
        await ListeningRecovery.Resolve(()=>{if(++metadata>1){heard="insure";return Task.FromResult(true);}return Task.FromResult(false);},_=>{heard="ensure";return Task.CompletedTask;},()=>{},CancellationToken.None,noDelay);
        Check(heard=="insure"); // Verified current-topic data also overrides a confident homophone.
        captures=0;
        try{
            await ListeningRecovery.Resolve(()=>Task.FromResult(false),_=>{captures++;throw new LowConfidenceHearingException("low");},()=>{},CancellationToken.None,noDelay);
            throw new Exception("Expected low-confidence stop");
        }catch(LowConfidenceHearingException){Check(captures==2);}
        metadata=0;captures=0;
        try{
            await ListeningRecovery.Resolve(()=>{if(++metadata>1)throw new PageChangedException("changed");return Task.FromResult(false);},_=>{captures++;throw new LowConfidenceHearingException("low");},()=>{},CancellationToken.None,noDelay);
            throw new Exception("Expected page-change stop");
        }catch(PageChangedException){Check(captures==1);}
        using var cancel=new CancellationTokenSource();captures=0;
        try{
            await ListeningRecovery.Resolve(()=>Task.FromResult(false),_=>{captures++;cancel.Cancel();throw new LowConfidenceHearingException("low");},()=>{},cancel.Token,noDelay);
            throw new Exception("Expected cancellation");
        }catch(OperationCanceledException){Check(captures==1);}
        Check(!ListeningRecovery.Reliable("ensure",.554832));
        Check(!ListeningRecovery.Reliable("",1));
        Check(!ListeningRecovery.Reliable("[unk]",1));
        Check(!ListeningRecovery.Reliable("insure",double.NaN));
        Check(ListeningRecovery.Reliable("insure",.8));
        Check(!ListeningRecovery.ReliableQuiet("insure",.89,true));
        Check(!ListeningRecovery.ReliableQuiet("insure",1,false));
        Check(!ListeningRecovery.ReliableQuiet("[unk]",1,true));
        Check(ListeningRecovery.ReliableQuiet("insure",.90,true));
        var inFlight=System.Diagnostics.Stopwatch.StartNew();
        try{
            await Task.Run(()=>ListeningRecovery.WaitForSilentCache(async token=>{
                await Task.Delay(Timeout.Infinite,token);
                return true;
            },()=>true,()=>waiting++,()=>misses++,CancellationToken.None,
                canWaitForUpdate:()=>true,waitingForUpdate:()=>recoveryStarted++)).ConfigureAwait(false);
            throw new Exception("Expected cancellation of a stalled lookup");
        }catch(SilentListeningUnavailableException){
            Check(inFlight.ElapsedMilliseconds>=7_500&&inFlight.ElapsedMilliseconds<12_000&&misses==3&&recoveryStarted==2);
        }
        return new JsonObject{["ok"]=true,["checks"]=checks,["liveAudioTested"]=false};
    }
}
