using SentinelCore.Ipc;

namespace SentinelAzure;

internal sealed partial class Feature
{
    private bool workflowInterrupted;
    internal static (RunMode Mode,string Label) HubStart(AzurePreferences preferences) =>
        preferences.HubStartsSolo ? (RunMode.Solo,"Complete All Solo Spells") : (RunMode.Complete,"Complete Blue Mage");

    internal WorkflowState Workflow()
    {
        var q=character.Queue;
        bool ready=owner!=0 && fresh && !disposed && claim==0 && services!=null &&
            services.Player.IsLoaded && services.Player.ContentId==owner;
        if (q==null)
        {
            var start=HubStart(character.Preferences);
            bool eligible=start.Mode!=RunMode.Solo ||
                ready && progress.OnBlue && !SoloPlan.InParty(progress.PartySize,services!.Party.Length);
            return new("Idle",start.Label, CanStart:ready && eligible && !running && manualSet==null && restoreUntil==0);
        }
        var phase=running ? lease.IsHeld ? "Running" : "Waiting" : workflowInterrupted ? "Error" : "Paused";
        var title=Current;
        if (title.Length>100) title=title[..100];
        var seconds=(int)Math.Clamp(q.Seconds,0,int.MaxValue);
        int eta=q.Completed>0 && seconds>0 && q.Initial>q.Completed
            ? (int)Math.Min(int.MaxValue,(long)seconds*(q.Initial-q.Completed)/q.Completed) : -1;
        return new(phase,title,$"{q.Mode} · {q.Misses.Values.Sum(a=>(long)a)} missed rolls · {q.Failures.Values.Sum(a=>(long)a)} route failures",
            Math.Max(0,q.Completed), Math.Max(0,q.Initial),seconds,eta,
            running && !lease.IsHeld ? "Waiting for readiness or exclusive control" : expedition!=null ? "AutoDuty" : "",
            workflowInterrupted ? "Interrupted. Open Azure history for the last verified step." : "",
            CanPause:running, CanResume:!running && ready, CanStop:running || ready);
    }

    internal bool Control(string action)
    {
        if (services==null || disposed || !services.Framework.IsInFrameworkUpdateThread ||
            !Workflow().Allows(action,"SentinelAzure",SentinelCore.SentinelActivityLease.CurrentOwner)) return false;
        switch (action)
        {
            case "Start":
                var mode=HubStart(character.Preferences).Mode;
                Start(mode,[],solo:mode==RunMode.Solo);
                return running;
            case "Resume": Resume(); return running;
            case "Pause": EndRun("Paused.",false); return !running;
            case "Stop": EndRun("Stopped.",true); return !running;
            default: return false;
        }
    }
}
