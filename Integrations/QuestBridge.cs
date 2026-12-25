using System.Globalization;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel.Sheets;
using NativeUI = FFXIVClientStructs.FFXIV.Client.Game.UI.UIState;
using GearsetFlag = FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureGearsetModule.GearsetFlag;
using GearItemFlag = FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureGearsetModule.GearsetItemFlag;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace SentinelAzure;

// The queue owns the Sentinel activity lease. Only one named quest is delegated
// per request. Questionable owns all quest movement, targeting and combat.
internal sealed unsafe class QuestBridge(Services services)
{
    internal uint QuestId { get; private set; }
    internal bool Active => QuestId != 0;
    private ulong character;
    private string key = "";
    private byte sequence;
    private uint territory;
    private long started, changed, idleSince, lastPoll;
    private bool confirmed;
    private ulong changingJob;
    private long changeDeadline,settleDeadline;
    private AozAction? water;

    // Questionable uses short numeric IDs, while Excel rows include 0x10000.
    // Never truncate another content type into the job quest list.
    internal static uint ShortId(uint id) => QuestRules.ShortId(id);

    private bool Busy => services.Condition.Any(InCombat,BoundByDuty,BoundByDuty56,BoundByDuty95,LoggingOut,
        Casting,Mounted,InFlight,Occupied,OccupiedInEvent,OccupiedInQuestEvent,OccupiedInCutSceneEvent,
        WatchingCutscene,WatchingCutscene78,TradeOpen,BeingMoved,MountOrOrnamentTransition) ||
        services.Gui.GetAddonByName("SelectYesno").IsVisible ||
        services.Gui.GetAddonByName("ContentsFinderConfirm").IsVisible;

    // No writes to saved gearsets. Prefer an intact BLU set with the best
    // saved item level, and wait for the actual class/job change.
    internal HuntResult EnsureBlue(long now)
    {
        if (Active || !services.Framework.IsInFrameworkUpdateThread || !services.Client.IsLoggedIn ||
            !services.Player.IsLoaded || services.Player.ContentId==0 || services.Client.IsPvP || Zoning ||
            services.Objects.LocalPlayer is not {IsDead:false} ||
            changingJob!=0 && changingJob!=services.Player.ContentId)
            return new(Activity.Paused,"Wait for the original character before changing jobs.");
        if (services.Player.ClassJob.RowId==QuestRules.Blue)
        {
            changingJob=0;
            settleDeadline=0;
            return new(Activity.Learned,"Blue Mage equipped.");
        }
        if (changingJob!=0)
        {
            if (now<changeDeadline) return new(Activity.Running,"Waiting for the Blue Mage gearset.");
            changingJob=0;
            return new(Activity.Paused,"Blue Mage switch not confirmed. Check the gearset and any prompts.");
        }
        if (!services.Unlock.IsQuestCompleted(services.Data.GetExcelSheet<Quest>().GetRow(QuestRules.Unlock)))
            return new(Activity.Blocked,"Finish Out of the Blue before changing jobs.");
        // The unlock flag can arrive while the final quest scene is still
        // closing. Give the game time to return control before equipping.
        if (Busy)
        {
            if (settleDeadline==0) settleDeadline=now+30000;
            return now<settleDeadline ? new(Activity.Running,"Waiting for control before equipping Blue Mage.") :
                new(Activity.Paused,"Finish current interactions before changing to Blue Mage.");
        }
        settleDeadline=0;
        if (Available && Read<bool>("IsRunning"))
            return new(Activity.Paused,"Finish the active Questionable route before changing jobs.");
        var module=RaptureGearsetModule.Instance();
        if (module==null) return new(Activity.Paused,"Gearsets are unavailable.");
        var sets=new List<(int,uint,int,bool)>();
        for (int i=0;i<module->Entries.Length;i++)
        {
            if (!module->IsValidGearset(i)) continue;
            var gear=module->GetGearset(i);
            if (gear==null || gear->ClassJob!=QuestRules.Blue || (gear->Flags&GearsetFlag.Exists)==0) continue;
            bool missing=(gear->Flags&GearsetFlag.MainHandMissing)!=0 || gear->Items[0].ItemId==0;
            foreach (var item in gear->Items) missing|=(item.Flags&GearItemFlag.ItemMissing)!=0;
            sets.Add((i,gear->ClassJob,gear->ItemLevel,missing));
        }
        int best=QuestRules.BestSet(sets);
        if (best<0) return sets.Count==0
            ? new(Activity.Unavailable,"No saved Blue Mage gearset. Use the starter quest or equip Blue Mage.")
            : new(Activity.Paused,"Check the items missing from your saved Blue Mage gearset.");
        if (module->EquipGearset(best)<0)
            return new(Activity.Paused,"The game declined the Blue Mage gearset. Check your equipment.");
        changingJob=services.Player.ContentId;
        changeDeadline=now+12000;
        return new(Activity.Running,$"Equipping Blue Mage gearset {best+1}.");
    }

    private T Read<T>(string name) => services.Pi.GetIpcSubscriber<T>("Questionable."+name).InvokeFunc();
    private bool Request(string name, string value) =>
        services.Pi.GetIpcSubscriber<string,bool>("Questionable."+name).InvokeFunc(value);
    private bool Available => services.Pi.InstalledPlugins.Count(p =>
        p.InternalName=="Questionable" && p.IsLoaded && !p.IsOutdated)==1;
    private bool Zoning => services.Condition[ConditionFlag.BetweenAreas] || services.Condition[ConditionFlag.BetweenAreas51];

    internal HuntResult Start(uint id)
    {
        if (Active) return new(Activity.Blocked, "Finish or stop the current quest first.");
        uint shortId = ShortId(id);
        if (shortId == 0) return new(Activity.Unavailable,"No reviewed Blue Mage quest route for this ID.");
        try
        {
            if (!services.Framework.IsInFrameworkUpdateThread || !services.Client.IsLoggedIn ||
                !services.Player.IsLoaded || services.Player.ContentId==0 ||
                services.Client.IsPvP || Zoning || services.Condition[ConditionFlag.InCombat] ||
                services.Condition[ConditionFlag.BoundByDuty] || services.Condition[ConditionFlag.BoundByDuty56] ||
                services.Condition[ConditionFlag.BoundByDuty95] || services.Condition[ConditionFlag.LoggingOut] ||
                services.Objects.LocalPlayer is not {IsDead:false})
                return new(Activity.Blocked,"Start the quest outside combat and duties.");
            if (services.Data.GetExcelSheet<Quest>().GetRowOrDefault(0x10000u+shortId) is not { } row)
                return new(Activity.Unavailable,"Quest data unavailable.");
            if (services.Unlock.IsQuestCompleted(row)) return new(Activity.Learned,"Quest already complete.");
            if (!Available) return new(Activity.Unavailable,"Load a compatible Questionable build for quest automation.");
            if (services.Nav.Busy || services.Nav.Blocked || !services.Nav.Reserve("Questionable quest"))
                return new(Activity.Blocked,"Another route is active. Check navigation before starting a quest.");
            if (Read<bool>("IsRunning")) return new(Activity.Blocked,"Questionable is already running.");
            string target = shortId.ToString(CultureInfo.InvariantCulture);
            bool accepted=Request("IsQuestAccepted",target);
            if (CheckStart(row,accepted) is {} blocker) return new(Activity.Blocked,blocker);
            if (!accepted && !Request("IsReadyToAcceptQuest", target))
            {
                var (_,reason)=services.Pi.GetIpcSubscriber<string,(bool,string)>("Questionable.IsQuestLockedReason")
                    .InvokeFunc(target);
                return new(Activity.Blocked,string.IsNullOrWhiteSpace(reason)
                    ? "Questionable cannot start this quest. Check the quest path and requirements." : reason);
            }
            _ = Read<string?>("GetCurrentQuestId");
            sequence=QuestManager.GetQuestSequence(shortId);
            territory=services.Client.TerritoryType;
            character=services.Player.ContentId;
            if (!Request("StartSingleQuest", target))
                return new(Activity.Unavailable,"Questionable did not accept this quest. Check the installed quest paths.");
            QuestId=row.RowId;
            key=target;
            started=changed=Environment.TickCount64;
            idleSince=lastPoll=0;
            confirmed=false;
            return new(Activity.Running,$"Waiting for Questionable to begin quest {key}.");
        }
        catch (Exception) { return new(Activity.Paused,"Cannot verify the quest handoff. Check Questionable before retrying."); }
    }

    private string? CheckStart(Quest quest,bool accepted)
    {
        var data=services.Data;
        bool starter=quest.RowId==QuestRules.Starter && !accepted;
        if (quest.RowId!=QuestRules.Unlock && !starter && services.Player.ClassJob.RowId!=QuestRules.Blue)
            return "Switch to Blue Mage for this quest.";
        if (QuestRules.MissingPredecessor(quest,services.Unlock.IsQuestCompleted,false) is {} missing)
            return missing;
        int level=quest.RowId==QuestRules.Unlock ? services.Player.Level :
            Math.Max(starter ? 1 : 0,(int)services.Player.GetClassJobLevel(data.GetExcelSheet<ClassJob>().GetRow(36)));
        if (QuestRules.CheckLevel(quest.RowId,level,quest.ClassJobLevel[0],
            services.Player.ClassJob.ValueNullable is {Role:>0}) is {} low) return low;
        foreach (var required in quest.InstanceContent)
            if (required.RowId!=0 && !NativeUI.IsInstanceContentCompleted(required.RowId))
                return $"Clear Masked Carnivale stage {QuestRules.Stage(quest)} first.";
        var actions=data.GetExcelSheet<AozAction>();
        foreach (var info in data.GetExcelSheet<AozActionTransient>())
        {
            if (info.Number==1) water=actions.GetRow(info.RowId);
            if (info.RequiredForQuest.RowId==quest.RowId && !services.Unlock.IsAozActionUnlocked(actions.GetRow(info.RowId)))
                return $"Learn spell #{info.Number} before starting this quest.";
        }
        if (!starter) return null;

        // Questionable's 3193 path equips the unlock rewards, creates a new
        // set, then updates it. Never start without a free slot or weapon.
        var module=RaptureGearsetModule.Instance();
        var inv=InventoryManager.Instance();
        if (module==null || !QuestRules.HasFreeSlot(module->FirstEmptyGearsetSlot(),module->Entries.Length))
            return "Free a gearset slot before starting Blue Leading the Blue.";
        if (inv==null || services.Player.ClassJob.RowId!=QuestRules.Blue &&
            inv->GetInventoryItemCount(22746,false,false,true)==0)
            return "Equip your Rainmaker or return it to your inventory for Blue Leading the Blue.";
        if (inv->GetInventoryItemCount(24587,false,false,false)>0 && inv->GetEmptySlotsInBag()<5)
            return "Make five inventory slots available for the True Blue Attire Coffer.";
        return null;
    }

    // Quest 3193 asks Questionable to cast Water Cannon. On first unlock the
    // spell is learned but may not yet occupy one of the 24 active slots.
    private HuntResult? PrepareWaterCannon()
    {
        if (QuestId!=QuestRules.Starter || sequence!=1 || services.Player.ClassJob.RowId!=QuestRules.Blue ||
            Busy || water is not {} spell || !services.Unlock.IsAozActionUnlocked(spell)) return null;
        var manager=ActionManager.Instance();
        if (manager==null || manager->AnimationLock>0 || manager->BlueMageActions.Contains(spell.Action.RowId)) return null;
        var target=QuestRules.WithWaterCannon(manager->BlueMageActions.ToArray(),spell.Action.RowId);
        if (target.Length==24)
        {
            fixed (uint* ids=target) manager->SetBlueMageActions(ids);
            if (manager->BlueMageActions.SequenceEqual(target)) return null;
        }
        return End(Activity.Paused,"Equip Water Cannon in a free Blue Magic slot and resume.",true);
    }

    internal HuntResult Tick()
    {
        if (!Active) return new(Activity.Unavailable,"No quest is delegated.");
        try
        {
            long now=Environment.TickCount64;
            if (now-started >= 30*60_000 || now-changed >= 5*60_000)
                return End(Activity.Paused,"Quest timed out. Check the next quest step, spell or duty.",true);
            if (!services.Client.IsLoggedIn || services.Condition[ConditionFlag.LoggingOut] ||
                services.Player.ContentId != 0 && services.Player.ContentId != character)
                return End(Activity.Paused,"Character changed. Check Questionable before continuing.",false);
            if (Zoning || !services.Player.IsLoaded || services.Objects.LocalPlayer == null)
                return new(Activity.Running,"Waiting for the quest area to load.");
            if (services.Player.ContentId!=character || services.Client.IsPvP || services.Objects.LocalPlayer.IsDead)
                return End(Activity.Paused,"Quest interrupted. Check the character and resume when ready.",true);
            if (now-lastPoll<500) return Running();
            lastPoll=now;
            uint shortId=ShortId(QuestId);
            if (services.Data.GetExcelSheet<Quest>().GetRowOrDefault(0x10000u+shortId) is not { } row)
                return End(Activity.Paused,"Quest data unavailable.",true);
            if (services.Unlock.IsQuestCompleted(row))
                return End(Activity.Learned,$"Quest {key} confirmed complete.",true);
            if (!Available) return End(Activity.Paused,"Questionable disconnected. Inspect the active quest.",false);
            string? current=Read<string?>("GetCurrentQuestId");
            bool running=Read<bool>("IsRunning");
            if (running && current==key)
            {
                confirmed=true;
                idleSince=0;
                var next=QuestManager.GetQuestSequence(shortId);
                if (sequence!=next || territory!=services.Client.TerritoryType)
                {
                    changed=now;
                    sequence=next;
                    territory=services.Client.TerritoryType;
                }
                if (PrepareWaterCannon() is {} result) return result;
            }
            else if (confirmed && running && !string.IsNullOrEmpty(current))
                return End(Activity.Paused,"Questionable switched quests. Azure released control.",false);
            else
            {
                if (idleSince==0) idleSince=now;
                if (now-idleSince >= (confirmed ? 5_000 : 15_000))
                    return End(Activity.Paused,"Quest progress unconfirmed. Check Questionable for a manual requirement.",true);
            }
            return Running();
        }
        catch (Exception) { return End(Activity.Paused,"Quest verification failed. Check Questionable before restarting.",true); }
    }

    private HuntResult Running() => new(Activity.Running,
        confirmed ? $"Questionable · quest {key} · sequence {sequence}" : $"Waiting for quest {key}.");
    private HuntResult End(Activity state,string message,bool stop)
    {
        if (stop) Stop();
        else Reset();
        return new(state,message);
    }
    private void Reset()
    {
        key="";
        QuestId=0;
        character=0;
        confirmed=false;
    }

    internal void Stop()
    {
        changingJob=0;
        settleDeadline=0;
        if (!Active) return;
        // Questionable.Stop is global. Never interrupt a different quest.
        try
        {
            if (services.Player.ContentId==character && Available && Read<bool>("IsRunning") &&
                Read<string?>("GetCurrentQuestId")==key)
                Request("Stop","SentinelAzure");
        }
        catch (Exception) { services.Log.Warning("Could not confirm the Questionable stop request."); }
        finally { Reset(); }
    }
}
