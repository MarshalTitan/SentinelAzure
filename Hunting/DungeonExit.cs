using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.InstanceContent;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace SentinelAzure;

// The driver owns the lesson outcome, AutoDuty shutdown and return-to-field
// confirmation. A leave request never means that an attempt completed.
internal sealed class DungeonExit(Services s)
{
    private readonly Gate gate=new();
    internal bool Sent=>gate.Sent;
    internal void Reset() => gate.Reset();

    internal static bool Approved(AzureSource source) =>
        source.Unrestricted && source.TerritoryId!=0 && source.DutyId!=0 &&
        !string.IsNullOrEmpty(source.Id) &&
        (DutyLesson.Supports(source) || DungeonTeachers.Find(source) is { Automatic:true });

    internal static bool Matches(AzureSource source,uint territory,uint duty,uint directorDuty) =>
        source.TerritoryId!=0 && source.DutyId!=0 && source.TerritoryId==territory &&
        source.DutyId==duty && source.DutyId==directorDuty;

    internal HuntResult Tick(AzureSource source,ulong owner,long now,bool synced=false)
    {
        try
        {
            if (!Approved(source) || !s.Framework.IsInFrameworkUpdateThread ||
                owner==0 || !s.Client.IsLoggedIn || s.Client.IsPvP || s.Condition.Any(LoggingOut,DutyRecorderPlayback) ||
                s.Player.IsLoaded && s.Player.ContentId!=owner)
                return gate.Stop("Cannot verify the dungeon or character. Automatic exit cancelled.");

            var state=Inspect(source,synced,out var reason);
            var result=gate.Advance(source,owner,now,state,reason,out bool request);
            if (request)
            {
                // CanLeaveCurrentContent was just verified for this exact
                // instance. Never force, abandon by vote or accept a dialog.
                EventFramework.LeaveCurrentContent(forced:false);
            }
            return result;
        }
        catch (Exception error)
        {
            s.Log.Warning(error,"Azure could not confirm the dungeon exit.");
            return gate.Stop("Unable to verify the exit. Check the duty before resuming.");
        }
    }

    internal enum State { Invalid, Busy, Ready, Zoning }

    internal static unsafe bool Solo(Services s,bool synced=false)
    {
        var finder=ContentsFinder.Instance();
        var queue=finder==null ? null : finder->GetQueueInfo();
        return queue!=null && !queue->PoppedContentIsMinimalIL && !queue->PoppedContentIsExplorerMode &&
            queue->PoppedContentIsUnrestrictedParty && queue->PoppedContentIsLevelSync==synced &&
            (synced || !s.Player.IsLevelSynced) && s.Party.Length is >=0 and <=1 &&
            !s.Party.IsAlliance && !s.Condition[ParticipatingInCrossWorldPartyOrAlliance];
    }

    internal static unsafe bool ExactDirector(AzureSource source,uint territory,uint duty)
    {
        var framework=EventFramework.Instance();
        var director=framework==null ? null : framework->GetInstanceContentDirector();
        return director!=null && director->ContentId!=0 &&
            director->InstanceContentType==(source.Kind switch
            {
                "Trial"=>InstanceContentType.Trial, "Raid"=>InstanceContentType.Raid,
                _=>InstanceContentType.Dungeon
            }) &&
            Matches(source,territory,duty,EventFramework.GetContentFinderCondition(ContentType.Instance,director->ContentId));
    }

    private unsafe State Inspect(AzureSource source,bool synced,out string reason)
    {
        reason="Waiting for the dungeon transition.";
        if (s.Condition.Any(BetweenAreas,BetweenAreas51)) return State.Zoning;
        reason="Dungeon, character or party changed. Automatic exit cancelled.";
        if (!s.Player.IsLoaded || s.Player.ClassJob.RowId!=36 || s.Objects.LocalPlayer is not {IsDead:false} ||
            s.Party.Length>1 || s.Party.IsAlliance || s.Condition[ParticipatingInCrossWorldPartyOrAlliance])
            return State.Invalid;
        uint territory=s.Client.TerritoryType,duty=s.Duty.ContentFinderCondition.RowId;
        if (territory!=source.TerritoryId || duty!=source.DutyId ||
            !s.Condition.Any(BoundByDuty,BoundByDuty56,BoundByDuty95))
            return gate.Sent && duty==0 ? State.Zoning : State.Invalid;

        reason="Cannot confirm the registered solo duty and sync settings.";
        if (!Solo(s,synced)) return State.Invalid;

        reason="Waiting for combat, casting and cutscenes to finish.";
        if (s.Condition.Any(InCombat,Casting,Casting87,WatchingCutscene,WatchingCutscene78,
            OccupiedInCutSceneEvent,Occupied,OccupiedInEvent,OccupiedInQuestEvent)) return State.Busy;
        reason="Review the open confirmation before leaving the dungeon.";
        if (s.Gui.GetAddonByName("SelectYesno").IsVisible || s.Gui.GetAddonByName("SelectOk").IsVisible ||
            s.Gui.GetAddonByName("ContentsFinderConfirm").IsVisible) return State.Busy;

        var framework=EventFramework.Instance();
        var director=framework==null ? null : framework->GetInstanceContentDirector();
        reason="Waiting for the current dungeon instance.";
        if (director==null || director->ContentId==0) return State.Busy;
        reason="The instance does not match the selected dungeon. Automatic exit cancelled.";
        if (!ExactDirector(source,territory,duty)) return State.Invalid;
        reason="Waiting for the game to allow a normal dungeon exit.";
        return EventFramework.CanLeaveCurrentContent() ? State.Ready : State.Busy;
    }

    internal sealed class Gate
    {
        private AzureSource? selected;
        private ulong owner;
        private long start,lastRequest;
        private long? ready;
        private int attempts;
        private bool zoning;
        private HuntResult? stopped;
        internal bool Sent => attempts!=0;

        internal void Reset()
        {
            selected=null;
            start=lastRequest=attempts=0;
            owner=0;
            ready=null;
            zoning=false;
            stopped=null;
        }

        internal HuntResult Stop(string message) => stopped??=new(Activity.Paused,message);

        internal HuntResult Advance(AzureSource source,ulong character,long now,State state,string reason,out bool request)
        {
            request=false;
            if (stopped!=null) return stopped;
            if (character==0 || selected!=null && (character!=owner || source.Id!=selected.Id ||
                source.DutyId!=selected.DutyId || source.TerritoryId!=selected.TerritoryId || source.EnemyId!=selected.EnemyId))
                return Stop("Dungeon exit ownership changed. Check the active lesson before resuming.");
            if (selected==null) { selected=source; owner=character; start=now; }
            if (now<start || now-start>=45000 || attempts>=2 && now-lastRequest>=15000)
                return Stop("Dungeon exit timed out. Check the duty and leave manually before resuming.");
            if (state==State.Invalid) return Stop(reason);
            // Never issue another leave after loading begins, even if the
            // player returns to the same dungeon before the driver catches up.
            zoning|=state==State.Zoning;
            if (zoning) return new(Activity.Running,"Waiting for the return to the field.");
            if (state!=State.Ready)
            {
                ready=null;
                return new(Activity.Running,reason);
            }
            ready??=now;
            if (now-ready.Value<500) return new(Activity.Running,"Confirming the dungeon is safe to leave.");
            if (!Sent || attempts==1 && now-lastRequest>=10000)
            {
                attempts++;
                lastRequest=now;
                request=true;
            }
            return new(Activity.Running,"Requested a normal dungeon exit. Waiting for the return to the field.");
        }
    }
}
