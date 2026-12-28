namespace WordStudyDesktop;

sealed class RetryExhaustedException(Exception cause) : Exception("首次尝试及两次重试均失败，已暂停："+cause.Message,cause);

sealed class RetryState(DateTime initialProgress)
{
    int failures;
    DateTime progress=initialProgress;
    internal int Failure(Exception error){if(++failures>2)throw new RetryExhaustedException(error);return failures;}
    internal void ObserveProgress(DateTime value){if(value>progress){progress=value;failures=0;}}
}

static class AnswerRetry
{
    internal static async Task Run(Func<Task> action,Func<Exception,int,Task> recover,RetryState state,CancellationToken token)
    {
        Exception? previous=null;int retry=0;
        while(true){
            token.ThrowIfCancellationRequested();
            try{
                if(previous!=null){await recover(previous,retry);previous=null;}
                await action();return;
            }catch(Exception error) when(error is not (OperationCanceledException or VerificationRequiredException or RetryExhaustedException or LocalStateException or SilentListeningUnavailableException or FillNeedsInputException or TargetWindowInactiveException)&&!token.IsCancellationRequested){
                retry=state.Failure(error);previous=error;
            }
        }
    }
}
