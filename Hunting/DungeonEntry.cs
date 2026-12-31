using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using InstanceContent = Lumina.Excel.Sheets.InstanceContent;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;
using QueueState = FFXIVClientStructs.FFXIV.Client.Enums.ContentsFinderQueueState;

namespace SentinelAzure;

// Only the player can withdraw. A reset forgets the request but preserves
// any Duty Finder settings awaiting restoration for this character.
internal sealed unsafe class DungeonEntry(Services s)
{
    internal readonly record struct Options(bool Unrestricted,bool LevelSync,bool Explorer,bool Minimum)
    {
        internal static readonly Options Solo=new(true,false,false,false);
        internal static Options For(bool sync)=>Solo with { LevelSync=sync };
        internal static Options Read(ContentsFinder* f) =>
            new(f->IsUnrestrictedParty,f->IsLevelSync,f->IsExplorerMode,f->IsMinimalIL);
        internal void Apply(ContentsFinder* f)
        {
            f->IsUnrestrictedParty=Unrestricted;
            f->IsLevelSync=LevelSync;
            f->IsExplorerMode=Explorer;
            f->IsMinimalIL=Minimum;
        }
    }

    private readonly Gate gate=new();
    internal bool Accepted=>gate.Accepted;
    private (ulong Owner,Options Before,Options Applied)? restore;
    internal void Reset() => gate.Reset();

    internal bool Restore(ulong owner)
    {
        if (restore is not {} saved) return true;
        try
        {
            if (saved.Owner!=owner || !s.Framework.IsInFrameworkUpdateThread || !s.Client.IsLoggedIn ||
                !s.Player.IsLoaded || owner!=s.Player.ContentId || s.Condition.Any(LoggingOut,BetweenAreas,
                    BetweenAreas51,BoundByDuty,BoundByDuty56,BoundByDuty95,InDutyQueue,WaitingForDutyFinder) ||
                s.Gui.GetAddonByName("ContentsFinderConfirm").IsVisible) return false;
            var finder=ContentsFinder.Instance();
            var queue=finder==null ? null : finder->GetQueueInfo();
            if (queue==null || queue->QueueState!=QueueState.None) return false;
            // Respect changes the player made after the registration.
            if (Options.Read(finder)==saved.Applied) saved.Before.Apply(finder);
            restore=null;
            return true;
        }
        catch (Exception e)
        {
            s.Log.Warning(e,"Could not restore the previous Duty Finder settings.");
            return false;
        }
    }

    private bool Unlocked(AzureSource source)
    {
        if (DungeonTeachers.Find(source) is not { Automatic:true }) return false;
        var c=s.Data.GetExcelSheet<ContentFinderCondition>().GetRow(source.DutyId);
        return c.IsInDutyFinder && c.AllowUndersized && !c.PvP && !c.HighEndDuty &&
            c.ContentType.RowId==(source.Kind switch {"Trial"=>4u,"Raid"=>5u,_=>2u}) &&
            c.ContentLinkType==1 && c.Content.RowId!=0 && c.TerritoryType.RowId==source.TerritoryId &&
            c.ContentMemberType.ValueNullable is { PartyCount:1 } party &&
            party.MembersPerParty==DungeonRun.Capacity(source) &&
            s.Player.GetClassJobLevel(s.Data.GetExcelSheet<ClassJob>().GetRow(36))>=c.ClassJobLevelRequired &&
            s.Unlock.IsInstanceContentUnlocked(s.Data.GetExcelSheet<InstanceContent>().GetRow(c.Content.RowId));
    }

    private static bool Clickable(AtkComponentButton* b) =>
        b!=null && b->IsEnabled && b->OwnerNode!=null && b->OwnerNode->IsVisible() &&
        b->OwnerNode->IsEventRegistered(AtkEventType.ButtonClick);

    internal HuntResult Tick(AzureSource source,ulong owner,long now,bool synced=false)
    {
        try
        {
            if (!s.Framework.IsInFrameworkUpdateThread || !s.Client.IsLoggedIn || !s.Player.IsLoaded ||
                owner==0 || owner!=s.Player.ContentId || s.Player.ClassJob.RowId!=36 || s.Player.IsLevelSynced ||
                s.Client.IsPvP || s.Objects.LocalPlayer is not {IsDead:false} || s.Party.Length is <0 or >1 ||
                s.Party.IsAlliance || s.Condition.Any(ParticipatingInCrossWorldPartyOrAlliance,LoggingOut,DutyRecorderPlayback))
                return gate.Stop("Return to the same Blue Mage, alive, solo and outside level sync.");
            if (s.Condition.Any(BetweenAreas,BetweenAreas51))
                return new(Activity.Running,"Waiting for the zone change.");
            if (s.Condition.Any(InCombat,BoundByDuty,BoundByDuty56,BoundByDuty95,InFlight,Mounted,
                WatchingCutscene,WatchingCutscene78,OccupiedInCutSceneEvent,TradeOpen,Casting,Casting87) ||
                s.Duty.IsDutyStarted || s.Gui.GameUiHidden || s.Gui.GetAddonByName("SelectYesno").IsVisible ||
                s.Gui.GetAddonByName("SelectOk").IsVisible)
                return gate.Stop("Finish other activity and review open dialogs before entering the dungeon.");

            var finder=ContentsFinder.Instance();
            var queue=finder==null ? null : finder->GetQueueInfo();
            if (queue==null) return gate.Stop("Could not verify the Duty Finder queue.");
            var confirm=s.Gui.GetAddonByName<AddonContentsFinderConfirm>("ContentsFinderConfirm");
            bool visible=confirm!=null && confirm->IsVisible;
            if (!gate.Sent)
            {
                if (restore!=null || !Unlocked(source))
                    return gate.Stop("Check dungeon eligibility and restore previous Duty Finder settings.");
                if (s.Condition.Any(InDutyQueue,WaitingForDutyFinder,WaitingForDuty,Occupied,OccupiedInEvent,
                        OccupiedInQuestEvent,WaitingForRaceOrMatch) || s.Gui.GetAddonByName("ContentsFinder").IsVisible ||
                    s.Gui.GetAddonByName("ContentsFinderSetting").IsVisible)
                    return gate.Stop("Finish any other registration and close the Duty Finder before resuming.");
            }

            bool clickable=visible && confirm->IsReady && !confirm->ShouldIgnoreInputs() &&
                Clickable(confirm->CommenceButton);
            var desired=Options.For(synced);
            var result=gate.Advance(source,owner,now,ref *queue,Options.Read(finder),visible,clickable,out var action,synced);
            if (action==Request.Register)
            {
                var before=Options.Read(finder);
                if (before!=desired)
                {
                    restore=(owner,before,desired);
                    desired.Apply(finder);
                }
                if (Options.Read(finder)!=desired || queue->QueueState!=QueueState.None)
                    return gate.Stop("Duty Finder settings changed. No registration sent.");
                uint duty=source.DutyId;
                queue->QueueDuties(&duty,1);
            }
            else if (action==Request.Accept)
            {
                AtkEventDispatcher.Event click=default;
                click.State.EventType=AtkEventType.ButtonClick;
                confirm->CommenceButton->OwnerNode->DispatchEvent(&click);
            }
            return result;
        }
        catch (Exception e)
        {
            s.Log.Warning(e,"Azure could not confirm dungeon registration.");
            return gate.Stop("Check the duty invitation before resuming. Azure did not withdraw.");
        }
    }

    internal enum Request { None,Register,Accept }

    internal sealed class Gate
    {
        private AzureSource? selected;
        private ulong owner;
        private long started;
        private bool seen,accepted,synced;
        private int entered;
        private HuntResult? stopped;
        internal bool Sent=>selected!=null;
        internal bool Accepted=>accepted;

        internal void Reset()
        {
            selected=null;
            owner=0;
            started=entered=0;
            seen=accepted=false;
            stopped=null;
        }

        internal HuntResult Stop(string reason)=>stopped??=new(Activity.Paused,reason);

        internal HuntResult Advance(AzureSource source,ulong character,long now,ref ContentsFinderQueueInfo queue,
            Options settings,bool visible,bool clickable,out Request request,bool sync=false)
        {
            request=Request.None;
            if (stopped!=null) return stopped;
            if (character==0 || source.DutyId==0 || source.TerritoryId==0 || !source.Unrestricted ||
                DungeonTeachers.Find(source) is not {Automatic:true} || sync && !DungeonRun.SyncSupported(source))
                return Stop("Cannot verify the requested dungeon.");
            var state=queue.QueueState;
            if (selected==null)
            {
                if (state!=QueueState.None || visible)
                    return Stop("An existing duty queue or invitation was left unchanged.");
                selected=source;
                synced=sync;
                owner=character;
                started=now;
                request=Request.Register;
                return new(Activity.Running,$"Registering solo for {source.Location}.");
            }
            if (owner!=character || selected.Id!=source.Id || selected.DutyId!=source.DutyId ||
                selected.TerritoryId!=source.TerritoryId || synced!=sync || settings!=Options.For(synced))
                return Stop("The character, dungeon or unrestricted settings changed.");
            if (now<started || now-started>90000)
                return Stop("The duty invitation timed out. Check the queue before resuming.");
            if (state==QueueState.None)
            {
                if (seen || visible || now-started>12000) return Stop("Registration was not confirmed. Check the duty queue.");
                return new(Activity.Running,"Waiting for registration.");
            }
            if (state is QueueState.Accepted or QueueState.InContent)
                return accepted ? new(Activity.Running,"Entering the selected dungeon.") :
                    Stop("The invitation was accepted outside Azure.");
            if (state is not (QueueState.Pending or QueueState.Queued or QueueState.Ready) ||
                queue.QueuedContentRouletteId!=0 || queue.QueuedClassJobId is not (0 or 36))
                return Stop("Another duty or job is queued. Azure left it unchanged.");
            if (entered!=0 && queue.EnteredQueueTimestamp!=0 && entered!=queue.EnteredQueueTimestamp)
                return Stop("The duty registration changed. Check the queue before resuming.");
            if (queue.EnteredQueueTimestamp!=0) entered=queue.EnteredQueueTimestamp;
            seen=true;
            int entries=0;
            foreach (var entry in queue.QueuedEntries)
                if (entry.Id!=0 && (++entries!=1 || entry.ContentType!=ContentsType.Regular || entry.Id!=source.DutyId))
                    return Stop("A different or multiple duty selection was left unchanged.");
            if (state!=QueueState.Ready)
                return visible || accepted ? Stop("Invitation and queue status disagree.") :
                    new(Activity.Running,$"Waiting for {source.Location}.");
            var pop=queue.PoppedQueueEntry;
            var flags=new Options(queue.PoppedContentIsUnrestrictedParty,queue.PoppedContentIsLevelSync,
                queue.PoppedContentIsExplorerMode,queue.PoppedContentIsMinimalIL);
            if (pop.ContentType!=ContentsType.Regular || pop.Id!=source.DutyId || flags!=Options.For(synced) ||
                queue.PoppedContentIsInProgress || queue.PoppedContentIsLimitedLeveling)
                return Stop("This invitation does not match the requested solo unrestricted dungeon.");
            if (accepted) return new(Activity.Running,"Waiting for the dungeon to load.");
            if (!visible || !clickable) return new(Activity.Running,"Waiting for the matching Commence button.");
            accepted=true;
            request=Request.Accept;
            return new(Activity.Running,$"Accepting the invitation for {source.Location}.");
        }
    }
}
