using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using Lumina.Text.ReadOnly;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace SentinelAzure;

// The coordinator owns the run and verifies DutyCompleted. Independently require
// the live stage result here, including for a repeat clear or a weekly challenge.
internal sealed unsafe class CarnivaleExit(Services services)
{
    // AddonParam[40] AOZContentResult uses ui/uld/aozcontentsresult.uld.
    // The exit is widget 32, component 1004, localized with Addon[12499].
    private const uint ExitNode=32, ExitLabel=12499;
    internal enum Control { NoResult, Blocked, MissingButton, ReadyButton }
    internal enum Route { None, Button, Native }
    private readonly StageIdentity identity=new(services);
    private readonly Gate gate=new();
    private long? defeatedAt;
    private bool leaveRequested;
    internal void Reset() { gate.Reset(); defeatedAt=null; leaveRequested=false; }

    // A defeat normally returns the character to Ul'dah automatically.
    // Never accept a generic Return/Raise dialog or call the victory button.
    // Only ask for a normal exit if the exact duty has ended and remains loaded.
    internal HuntResult AfterDefeat(int stage,ulong owner,long now)
    {
        defeatedAt??=now;
        long elapsed=now-defeatedAt.Value;
        if (elapsed>90000)
            return new(Activity.Paused,"Return from the defeated stage was not confirmed. Check the duty and resume.");
        if (!gate.Sent && !leaveRequested && elapsed>=12000 && owner!=0 &&
            services.Framework.IsInFrameworkUpdateThread && services.Client.IsLoggedIn &&
            services.Player.IsLoaded && services.Player.ContentId==owner && services.Player.ClassJob.RowId==36 &&
            !services.Client.IsPvP && services.Party.Length<=1 && !services.Party.IsAlliance &&
            identity.Matches(stage) && !services.Duty.IsDutyStarted &&
            !services.Condition.Any(LoggingOut,InCombat,Occupied,WatchingCutscene,WatchingCutscene78,OccupiedInCutSceneEvent,Casting) &&
            !services.Gui.GetAddonByName("AOZContentResult").IsVisible &&
            !services.Gui.GetAddonByName("SelectYesno").IsVisible && !services.Gui.GetAddonByName("SelectOk").IsVisible &&
            !services.Gui.GetAddonByName("ContentsFinderConfirm").IsVisible && EventFramework.CanLeaveCurrentContent())
        {
            leaveRequested=true;
            EventFramework.LeaveCurrentContent(false);
        }
        return new(Activity.Running,$"Stage {stage} defeat. Waiting to revive at the Celestium before retrying.");
    }

    private bool Stable => services.Framework.IsInFrameworkUpdateThread && services.Client.IsLoggedIn &&
        !services.Client.IsPvP && services.Player.IsLoaded && services.Player.ContentId!=0 &&
        services.Player.ClassJob.RowId==36 && services.Objects.LocalPlayer is { IsDead:false } &&
        !services.Condition.Any(LoggingOut,BetweenAreas,BetweenAreas51,Unconscious);

    internal static bool Complete(uint agentId,uint windowId,uint time,uint score) =>
        agentId!=0 && agentId==windowId && time is >0 and <uint.MaxValue && score is >0 and <uint.MaxValue;

    internal static bool MatchButton(uint node,string expected,string actual) =>
        node==ExitNode && !string.IsNullOrWhiteSpace(expected) &&
        string.Equals(expected.Trim(),actual.Trim(),StringComparison.Ordinal);

    // Combat can remain set throughout the results screen. It rules out
    // leaving through EventFramework, but does not disable a verified Exit.
    internal static Route Choose(Control control,bool combat,bool canLeave) => control switch
    {
        Control.ReadyButton => Route.Button,
        Control.MissingButton when !combat && canLeave => Route.Native,
        _ => Route.None
    };

    private bool Result(out AtkUnitBase* window,out string reason)
    {
        reason="Waiting for the Carnivale results window.";
        window=services.Gui.GetAddonByName<AtkUnitBase>("AOZContentResult");
        if (window==null || !window->IsReady || !window->IsVisible) return false;
        reason="Waiting for the active Carnivale result agent.";
        var agent=AgentAozContentResult.Instance();
        if (agent==null || !agent->IsAgentActive()) return false;
        reason="Waiting for matching results with a clear time and score.";
        var data=agent->AozContentResultData;
        if (data==null || !Complete(agent->GetAddonId(),window->Id,data->ClearTime,data->Score)) return false;
        reason="";
        return true;
    }

    internal bool HasResult(int stage) => Stable && identity.Matches(stage) && Result(out _,out _);

    private Control Inspect(out AtkComponentButton* button,out string reason)
    {
        button=null;
        if (!Result(out var window,out reason)) return Control.NoResult;
        if (services.Gui.GameUiHidden || window->ShouldIgnoreInputs() ||
            services.Condition.Any(WatchingCutscene,WatchingCutscene78,OccupiedInCutSceneEvent,Casting))
        {
            reason="The results window is not accepting input yet.";
            return Control.Blocked;
        }
        if (services.Gui.GetAddonByName("SelectYesno").IsVisible ||
            services.Gui.GetAddonByName("SelectOk").IsVisible ||
            services.Gui.GetAddonByName("ContentsFinderConfirm").IsVisible)
        {
            reason="Another confirmation is open. Review it before leaving.";
            return Control.Blocked;
        }

        button=window->GetComponentButtonById(ExitNode);
        if (button==null)
        {
            reason="The results window has no Exit button at node 32.";
            return Control.MissingButton;
        }
        var owner=button->OwnerNode;
        reason="Waiting for the results Exit button to become enabled.";
        if (owner==null || !owner->IsVisible() || !button->IsEnabled) return Control.Blocked;
        reason="Waiting for the Exit button label and click handler.";
        if (!owner->IsEventRegistered(AtkEventType.ButtonClick) || button->ButtonTextNode==null)
            return Control.Blocked;
        string expected=services.Data.GetExcelSheet<Addon>().GetRowOrDefault(ExitLabel)?.Text.ExtractText()??"";
        string actual=new ReadOnlySeStringSpan(button->ButtonTextNode->NodeText.AsSpan()).ExtractText();
        bool match=MatchButton(owner->NodeId,expected,actual);
        reason=match ? "" : "Button 32 does not match the localized Exit label.";
        return match ? Control.ReadyButton : Control.Blocked;
    }

    internal HuntResult Tick(int stage,long now)
    {
        // Only the coordinator observes return to the field. An exit request
        // cannot advance the queue, even if its result window disappears.
        if (gate.Sent) return gate.WaitForReturn(now);
        if (!Stable || !identity.Matches(stage))
            return new(Activity.Paused,"The active Carnivale stage changed. Check the duty before resuming.");
        var control=Inspect(out var button,out var reason);
        bool combat=services.Condition[InCombat];
        var route=Choose(control,combat,control==Control.MissingButton && !combat && EventFramework.CanLeaveCurrentContent());
        var response=gate.Advance(stage,services.Player.ContentId,now,route,reason,out var request);
        // Advance sets Sent before dispatch. Any exception or uncertain native
        // return still counts as this run's single attempt.
        if (request==Route.Button)
        {
            AtkEventDispatcher.Event click=default;
            click.State.EventType=AtkEventType.ButtonClick;
            bool handled=button->OwnerNode->DispatchEvent(&click);
            services.Log.Debug("Stage {Stage} results Exit dispatched. Combat={Combat}, handled={Handled}",stage,combat,handled);
        }
        else if (request==Route.Native)
        {
            services.Log.Debug("Stage {Stage} has no results button. Requesting the allowed duty exit.",stage);
            EventFramework.LeaveCurrentContent(false);
        }
        return response;
    }

    // No native pointers or dialog callbacks survive a frame. Require a stable
    // post-clear window and issue at most one non-forced request per owned run.
    internal sealed class Gate
    {
        private ulong owner;
        private int stage;
        private long start,sentAt;
        private long? readyAt;
        private Route pending;
        internal bool Sent { get; private set; }

        internal void Reset()
        {
            owner=0;
            stage=0;
            start=sentAt=0;
            readyAt=null;
            pending=Route.None;
            Sent=false;
        }

        internal HuntResult WaitForReturn(long now) => now-sentAt>=15000
            ? new(Activity.Paused,"Exit was requested once. Leave the completed stage manually and resume.")
            : new(Activity.Running,pending==Route.Button ? "Clicked Exit. Waiting for the duty to close."
                : "Requested duty exit. Waiting for the duty to close.");

        internal HuntResult Advance(int target,ulong character,long now,Route route,string reason,out Route request)
        {
            request=Route.None;
            if (Sent) return WaitForReturn(now);
            if (character==0 || target is <1 or >32 || owner!=0 && (owner!=character || stage!=target))
                return new(Activity.Paused,"Carnivale character or stage changed. Exit cancelled.");
            if (owner==0) { owner=character; stage=target; start=now; }
            if (now-start>=15000)
                return new(Activity.Paused,$"Stage {stage} exit timed out. {reason} Leave the completed stage manually and resume.");
            if (route!=pending) { pending=route; readyAt=null; }
            if (route==Route.None) readyAt=null;
            else readyAt??=now;
            if (readyAt is not {} since || now-since<500)
                return new(Activity.Running,route==Route.None ? reason : "Confirming the completed stage's exit.");
            Sent=true;
            sentAt=now;
            request=route;
            return WaitForReturn(now);
        }
    }
}
