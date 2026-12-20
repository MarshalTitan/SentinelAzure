namespace SentinelAzure;

// The client can transfer directly to Ul'dah between two framework ticks.
// An unobserved KO and a delayed clear both look like an empty stage. Wait
// for a stable field return and another actual scan of the stage flags.
internal sealed class ArenaReturn
{
    private Progress? first;
    private long readyAt;

    // Cooldowns on replaced slots can outlast the ordinary recovery timer.
    // Preserve that timer for an unconfirmed or invalid change.
    internal static bool LoadoutTimedOut(bool automatic,bool waiting,long now,ref long since)
    {
        if (automatic && waiting) { since=0; return false; }
        if (since==0) since=now;
        return now-since>150000;
    }

    internal void Reset()
    {
        first=null;
        readyAt=0;
    }

    internal bool Read(Progress scan,int stage,bool repeat,bool returned,bool result,long now)
    {
        if (!returned || !scan.Valid || !scan.OnBlue || !scan.StagesAvailable ||
            scan.Territory!=ApproachRules.Thal || scan.Cleared.Contains(stage)!=repeat ||
            !scan.Stages.Any(s=>s.Id==stage && s.Done==repeat) || repeat && result)
        {
            Reset();
            return false;
        }
        if (first==null)
        {
            first=scan;
            readyAt=now;
            return false;
        }
        // A results signal deserves extra time for a delayed first-clear flag.
        return !ReferenceEquals(first,scan) && now-readyAt>=(result?15000:3500);
    }
}
