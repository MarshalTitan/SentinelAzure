using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace SentinelAzure;

// The coordinator owns the run and verifies DutyCompleted. Independently require
// the live stage result here, including for a repeat clear or a weekly challenge.
internal sealed class CarnivaleExit(Services services)
{
    private readonly StageIdentity identity=new(services);
    private readonly Gate gate=new();
    internal void Reset() => gate.Reset();

    private bool Stable => services.Framework.IsInFrameworkUpdateThread && services.Client.IsLoggedIn &&
        !services.Client.IsPvP && services.Player.IsLoaded && services.Player.ContentId!=0 &&
        services.Player.ClassJob.RowId==36 && services.Objects.LocalPlayer is { IsDead:false } &&
        !services.Condition.Any(LoggingOut,BetweenAreas,BetweenAreas51,Unconscious,InCombat);

    internal static bool Complete(uint agentId,uint windowId,uint time,uint score) =>
        agentId!=0 && agentId==windowId && time is >0 and <uint.MaxValue && score is >0 and <uint.MaxValue;

    private unsafe bool Result(out bool blocked)
    {
        blocked=true;
        var window=services.Gui.GetAddonByName<AtkUnitBase>("AOZContentResult");
        if (window==null || !window->IsReady || !window->IsVisible) return false;
        var agent=AgentAozContentResult.Instance();
        if (agent==null || !agent->IsAgentActive()) return false;
        var data=agent->AozContentResultData;
        if (data==null || !Complete(agent->GetAddonId(),window->Id,data->ClearTime,data->Score)) return false;
        blocked=window->ShouldIgnoreInputs() ||
            services.Condition.Any(WatchingCutscene,WatchingCutscene78,OccupiedInCutSceneEvent,Casting) ||
            services.Gui.GetAddonByName("SelectYesno").IsVisible ||
            services.Gui.GetAddonByName("SelectOk").IsVisible ||
            services.Gui.GetAddonByName("ContentsFinderConfirm").IsVisible;
        return true;
    }

    internal bool HasResult(int stage) => Stable && identity.Matches(stage) && Result(out _);

    internal HuntResult Tick(int stage,long now)
    {
        // Only the coordinator observes return to the field. An exit request
        // cannot advance the queue, even if its result window disappears.
        if (gate.Sent) return gate.WaitForReturn(now);
        if (!Stable || !identity.Matches(stage))
            return new(Activity.Paused,"The active Carnivale stage changed. Check the duty before resuming.");
        bool result=Result(out bool blocked);
        bool ready=result && !blocked && EventFramework.CanLeaveCurrentContent();
        return gate.Advance(stage,services.Player.ContentId,now,result,ready,
            static () => EventFramework.LeaveCurrentContent(false));
    }

    // No native pointers or dialog callbacks survive a frame. Require a stable
    // post-clear window and issue at most one non-forced request per owned run.
    internal sealed class Gate
    {
        private ulong owner;
        private int stage;
        private long start,sentAt;
        private long? readyAt;
        internal bool Sent { get; private set; }

        internal void Reset()
        {
            owner=0;
            stage=0;
            start=sentAt=0;
            readyAt=null;
            Sent=false;
        }

        internal HuntResult WaitForReturn(long now) => now-sentAt>=15000
            ? new(Activity.Paused,"Exit was requested once. Leave the completed stage manually and resume.")
            : new(Activity.Running,"Waiting to return from the Masked Carnivale.");

        internal HuntResult Advance(int target,ulong character,long now,bool result,bool ready,System.Action leave)
        {
            if (Sent) return WaitForReturn(now);
            if (character==0 || target is <1 or >32 || owner!=0 && (owner!=character || stage!=target))
                return new(Activity.Paused,"Carnivale character or stage changed. Exit cancelled.");
            if (owner==0) { owner=character; stage=target; start=now; }
            if (now-start>=15000)
                return new(Activity.Paused,"Unable to verify a safe exit. Leave the completed stage manually and resume.");
            if (!result || !ready) readyAt=null;
            else readyAt??=now;
            if (readyAt is not {} since || now-since<500)
                return new(Activity.Running,"Waiting for the Carnivale results and exit to be ready.");
            Sent=true;
            sentAt=now;
            leave();
            return WaitForReturn(now);
        }
    }
}
