namespace WordStudyDesktop;

// Counters animate separately: an early decrease of attempts alone is not a
// wrong answer. Require settled digits and repeated, stable observations.
sealed class CollocationFeedback
{
    (int Attempts,int Needed)? previous;
    double stableSince;
    internal int Observe((int Attempts,int Needed) before,(int Attempts,int Needed)? after,bool settled,double elapsedMs)
    {
        if(!settled||after==null){previous=null;return 0;}
        if(previous!=after){previous=after;stableSince=elapsedMs;return 0;}
        if(elapsedMs<450||elapsedMs-stableSince<180)return 0;
        if(after.Value.Needed==before.Needed-1&&after.Value.Attempts>=before.Attempts-1&&after.Value.Attempts<=before.Attempts)return 1;
        if(after.Value.Needed==before.Needed&&after.Value.Attempts==before.Attempts-1)return -1;
        return 0;
    }
}
