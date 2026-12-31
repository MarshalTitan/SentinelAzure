using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace SentinelAzure;

// Stored inside the owning character's journal. These are the game's action
// IDs, including the exact positions of empty slots. Never import hotbars.
public sealed class LoadoutRecovery
{
    public uint[] Original = [];
    public uint[] Applied = [];
    internal bool Pending => Original is { Length: 24 };
    internal void Clear() { Original=[]; Applied=[]; }
    internal bool Matches(uint[] current) => !Pending || current.SequenceEqual(Original) ||
        Applied is { Length: 24 } && current.SequenceEqual(Applied);
}

internal sealed unsafe partial class GameReader
{
    private ulong bound;
    private LoadoutRecovery? backup;
    private System.Action? persist;
    private int pendingTotem;
    private long pendingUntil, nextSwap;

    internal void Bind(LoadoutRecovery journal, System.Action save)
    {
        bound=services.Player.ContentId;
        backup=journal;
        persist=save;
        ClearPending();
        ClearWeekly();
    }

    private void ClearPending()
    {
        pendingTotem=pendingClaim=0;
        pendingUntil=nextSwap=claimUntil=offersUntil=0;
        offers=[];
    }
    private bool CanAct => Ready && owner!=0 && owner==bound && owner==services.Player.ContentId &&
        services.Player.ClassJob.RowId==BlueMage && !services.Client.IsPvP &&
        services.Objects.LocalPlayer is { IsDead:false } && services.Framework.IsInFrameworkUpdateThread;
    private bool Busy => services.Condition.Any(Casting, Mounted, InFlight, InCombat, Occupied, OccupiedInEvent,
        OccupiedInQuestEvent, OccupiedInCutSceneEvent, WatchingCutscene, TradeOpen, BoundByDuty,
        BoundByDuty56, BoundByDuty95, MountOrOrnamentTransition, BeingMoved) ||
        services.Gui.GetAddonByName("SelectYesno").IsVisible ||
        services.Gui.GetAddonByName("ContentsFinderConfirm").IsVisible;

    // The live item must grant exactly the same unlock as the requested
    // spell. ItemAction.Data[0] holds the unlock link for Whalaqee totems.
    private void IndexTotems()
    {
        uint[] known=[23310,23311,23312,23313,23314,25012,28643,28644,32867,32868,32869,40477,40478];
        var items=services.Data.GetExcelSheet<Item>();
        var ids=known.Concat(live.SelectMany(x=>x.Sources).Where(x=>x.Kind=="Totem" && x.ItemId!=0)
            .Select(x=>x.ItemId)).Distinct();
        foreach (var id in ids)
        {
            if (items.GetRowOrDefault(id) is not {} item || item.ItemAction.RowId==0 ||
                item.ItemAction.ValueNullable is not {} reward || reward.Data[3]!=129 || reward.Data[0]==0) continue;
            foreach (var (n,spell) in rows)
                if (spell.Action.Value.UnlockLink.RowId==reward.Data[0])
                    totemIds.TryAdd(n,id);
        }
    }

    internal HuntResult UseTotem(int number)
    {
        if (!CanAct || !rows.TryGetValue(number,out var row))
            return new(Activity.Blocked,"Equip Blue Mage and wait for the spellbook.");
        if (services.Unlock.IsAozActionUnlocked(row))
        {
            if (pendingTotem==number) pendingTotem=0;
            return new(Activity.Learned,$"Spell #{number} verified in the spellbook.");
        }
        var now=Environment.TickCount64;
        if (pendingTotem!=0)
        {
            if (now<pendingUntil) return new(Activity.Running,$"Waiting for spell #{pendingTotem} to unlock.");
            pendingTotem=0;
            return new(Activity.Blocked,"Totem use was not confirmed. Check the spellbook and bags.");
        }
        if (!totemIds.TryGetValue(number,out var id))
            return new(Activity.Unavailable,"No verified totem for this spell.");
        var inv=InventoryManager.Instance();
        if (inv==null || inv->GetInventoryItemCount(id,false,false,false)<1)
            return new(Activity.Unavailable,"Collect this totem from Wayward Gaheel Ja first.");
        if (Busy || services.Gui.GetAddonByName("FreeShop").IsVisible)
            return new(Activity.Paused,"Leave duty, dismount and finish current interactions to use the totem.");
        var am=ActionManager.Instance();
        if (am==null || am->AnimationLock>0 || am->GetActionStatus(ActionType.Item,id)!=0)
            return new(Activity.Paused,"The game cannot use this totem right now.");
        pendingTotem=number;
        pendingUntil=now+12000;
        // Let the game select the verified item in any bag. The native
        // default of zero would request bag 0, slot 0 specifically.
        am->UseAction(ActionType.Item,id,extraParam:0xFFFF);
        return new(Activity.Running,$"Confirming spell #{number} in the spellbook.");
    }

    // Stable placement preserves existing spells in their slots. Unrequested
    // spells are removed, which is important for restricted challenge sets.
    internal static uint[] Layout(uint[] current, uint[] wanted)
    {
        var need=wanted.ToHashSet();
        if (current.Length!=24 || wanted.Length is 0 or >24 || need.Count!=wanted.Length || need.Contains(0))
            return [];
        var result=new uint[24];
        for (int i=0;i<result.Length;i++)
            if (need.Remove(current[i])) result[i]=current[i];
        int pos=0;
        foreach (var id in wanted)
        {
            if (!need.Contains(id)) continue;
            while (result[pos]!=0) pos++;
            result[pos++]=id;
        }
        return result;
    }

    internal bool SpellSwapWaiting {get;private set;}
    internal bool TryEquip(int[] numbers,out string message) => Change(numbers,false,out message);
    internal bool TryRestore(out string message) => Change([],true,out message);

    private bool Change(int[] numbers,bool restore,out string message)
    {
        SpellSwapWaiting=false;
        if (restore && backup?.Pending!=true) { message="No spell set to restore."; return true; }
        if (!CanAct || backup==null || persist==null)
        { message="Return to the original Blue Mage character to change spells."; return false; }
        var am=ActionManager.Instance();
        if (am==null || am->BlueMageActions.Length!=24)
        { message="Waiting for the Blue Magic action slots."; return false; }
        var current=am->BlueMageActions.ToArray();
        if (!backup.Matches(current))
        { message="Active spells changed outside Azure. The manual set and original backup were preserved."; return false; }
        var target=restore ? backup.Original :
            Layout(current,numbers.Select(n=>rows.TryGetValue(n,out var row) ? row.Action.RowId : 0u).ToArray());
        if (target.Length!=24 || target.Where(id=>id!=0).GroupBy(id=>id).Any(g=>g.Count()>1) ||
            target.Any(id=>id!=0 && (!byAction.TryGetValue(id,out var n) || !services.Unlock.IsAozActionUnlocked(rows[n]))))
        { message="Check the spell count and missing spells before changing the set."; return false; }
        if (!current.SequenceEqual(target))
        {
            if (Busy || am->AnimationLock>0 || Environment.TickCount64<nextSwap)
            { SpellSwapWaiting=true; message="Wait to change spells until idle outside combat and duties."; return false; }
            for (int i=0;i<24;i++)
            {
                uint id=current[i];
                if (id==0 || id==target[i]) continue;
                if (!byAction.ContainsKey(id))
                { message=$"Cannot verify the spell in slot {i+1}. Check your spellbook."; return false; }
                if (am->IsRecastTimerActive(ActionType.Action,id))
                { SpellSwapWaiting=true; message=$"Wait for the spell in slot {i+1} to become available."; return false; }
            }
            var priorApplied=backup.Applied;
            var priorOriginal=backup.Original;
            if (!restore)
            {
                if (!backup.Pending) backup.Original=current;
                backup.Applied=target;
                // Recovery must survive plugin reload or a game crash.
                try { persist(); }
                catch
                {
                    backup.Original=priorOriginal;
                    backup.Applied=priorApplied;
                    message="Unable to save the original spell set. No change sent.";
                    return false;
                }
            }
            nextSwap=Environment.TickCount64+2000;
            bool accepted;
            fixed (uint* ids=target) accepted=am->SetBlueMageActions(ids);
            if (!am->BlueMageActions.SequenceEqual(target))
            {
                // Preserve the journal when an accepted change has not
                // appeared in the slot array yet.
                if (!accepted && !restore && am->BlueMageActions.SequenceEqual(current))
                {
                    backup.Original=priorOriginal;
                    backup.Applied=priorApplied;
                    persist();
                }
                message="Spell change unconfirmed. Check active buffs and cooldowns before retrying.";
                return false;
            }
        }
        if (restore && backup.Pending)
        {
            backup.Clear();
            persist();
        }
        message=restore?"Original spell slots restored.":"Active spell slots verified.";
        return true;
    }

    internal bool RestoreOnDispose { get; set; } = true;
    public void Dispose()
    {
        if (disposed) return;
        try { if (RestoreOnDispose && backup?.Pending==true && CanAct) TryRestore(out _); }
        catch (Exception e) { services.Log.Debug(e,"Azure could not restore the original spell slots at unload."); }
        disposed=true;
        ClearPending();
        ClearWeekly();
    }
}
