using System.Numerics;
using Dalamud.Game;
using Dalamud.Utility;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;
using NativePlayer = FFXIVClientStructs.FFXIV.Client.Game.UI.PlayerState;
using NativeUI = FFXIVClientStructs.FFXIV.Client.Game.UI.UIState;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace SentinelAzure;

internal sealed partial class Progress
{
    public List<(string Label,uint Level)> UpgradeSlots = [];
    public AzureSpell[] LiveSpells = [];
    public List<string> MissingData = [];
    public List<Objective> Stages = [];
    public HashSet<int> UnlockedStages = [];
    public Dictionary<int,uint> TotemItems = [];
    public Dictionary<uint,int[]> QuestSpells = [];
    public Dictionary<uint,int> QuestLevels = [], QuestStages = [];
    public Dictionary<uint,string> QuestBlocks = [];
    public Dictionary<int,string[]> Weaknesses = [], Resistances = [];
    public Dictionary<int,int[]> WeeklyScores = [];
    public bool StagesAvailable;
    public bool? TotemQuest;
}

// All game access is on the framework thread. Never cache a game pointer or
// substitute one character's last successful read during loading or logout.
internal sealed unsafe partial class GameReader(Services services) : IDisposable
{
    private const uint BlueMage = 36;
    private const uint TotemUnlockQuest = 68729;
    private readonly Dictionary<int,AozAction> rows = [];
    private readonly Dictionary<uint,int> byAction = [];
    private readonly Dictionary<uint,int[]> prerequisites = [];
    private readonly Dictionary<int,uint> totemIds = [];
    private AzureSpell[]? indexed;
    private AzureSpell[] live = [];
    private ulong owner;
    private bool disposed;

    private bool Ready => !disposed && services.Client.IsLoggedIn && services.Player.IsLoaded &&
        services.Player.ContentId != 0 && services.Objects.LocalPlayer != null &&
        !services.Condition.Any(BetweenAreas, BetweenAreas51, LoggingOut);

    private void Index(AzureSpell[] spells)
    {
        if (ReferenceEquals(indexed,spells)) return;
        indexed=null;
        rows.Clear();
        byAction.Clear();
        prerequisites.Clear();
        totemIds.Clear();
        var known=spells.ToDictionary(x=>x.Number);
        var transient=services.Data.GetExcelSheet<AozActionTransient>(ClientLanguage.English);
        var list=new List<AzureSpell>();
        foreach (var row in services.Data.GetExcelSheet<AozAction>())
        {
            if (row.Action.RowId==0) continue;
            if (row.Action.ValueNullable is not {} action || transient.GetRowOrDefault(row.RowId) is not {} t ||
                t.Number==0 || action.UnlockLink.RowId==0 || !rows.TryAdd(t.Number,row) ||
                !byAction.TryAdd(action.RowId,t.Number))
                throw new InvalidDataException("Cannot uniquely identify the game's Blue Magic spells.");
            if (t.RequiredForQuest.RowId is var quest && quest!=0)
                prerequisites[quest]=[..prerequisites.GetValueOrDefault(quest,[]),(int)t.Number];
            if (!known.TryGetValue(t.Number,out var entry))
            {
                var lines=t.Stats.ExtractText().Split('\n',StringSplitOptions.TrimEntries);
                string Field(int i) => i<lines.Length ? lines[i][(lines[i].IndexOf(':')+1)..].Trim() : "";
                entry=new AzureSpell { Number=t.Number, Type=Field(0), Element=Field(1), Sources=GameSource(t) };
            }
            list.Add(entry with { Name=action.Name.ExtractText(), Rank=row.Rank, ActionId=action.RowId, Icon=action.Icon });
        }
        if (rows.Count==0) throw new InvalidDataException("The Blue Magic action sheet is unavailable.");
        live=list.OrderBy(s=>s.Number).ToArray();
        IndexTotems();
        indexed=spells;
    }

    // Retain a native location hint for a newly added spell until its full
    // route is known. A hint alone never constitutes an executable route.
    private static AzureSource[] GameSource(AozActionTransient t)
    {
        string location=t.LocationKey switch
        {
            1 when t.Location.TryGetValue<PlaceName>(out var zone) => zone.Name.ExtractText(),
            4 when t.Location.TryGetValue<ContentFinderCondition>(out var duty) => duty.Name.ExtractText(),
            2 => "Wayward Gaheel Ja",
            3 => "Blue Mage unlock",
            _ => "Blue Magic Spellbook"
        };
        return [new AzureSource { Id=$"native-{t.Number}",Kind="Other",Location=location,
            Condition="Check the spellbook for this new spell. Its route has not been verified." }];
    }

    internal Progress Read(AzureSpell[] spells)
    {
        var p=new Progress();
        if (!Ready) return p;
        var native=NativePlayer.Instance();
        var ui=NativeUI.Instance();
        var character=services.Player.ContentId;
        if (native==null || !native->IsLoaded || native->ContentId!=character || ui==null) return p;
        if (owner!=character)
        {
            owner=character;
            ClearPending();
            ClearWeekly();
        }
        try
        {
            Index(spells);
            p.LiveSpells=live;
            var job=services.Data.GetExcelSheet<ClassJob>().GetRow(BlueMage);
            // The unlock quest can complete before the new job is equipped
            // for the first time. The starter route must still be reachable.
            bool unlocked=services.Unlock.IsQuestCompleted(job.UnlockQuest.Value);
            p.Level=unlocked ? Math.Max((int)job.StartingLevel,services.Player.GetClassJobLevel(job)) : 0;
            p.OnBlue=services.Player.ClassJob.RowId==BlueMage;
            p.Territory=services.Client.TerritoryType;
            p.MaxLevel=p.OnBlue ? native->GetCurrentClassJobMaxLevel() : 0;
            p.ItemLevel=p.OnBlue ? ui->CurrentItemLevel : 0;
            foreach (var spell in live)
            {
                var row=rows[spell.Number];
                p.Names[spell.Number]=spell.Name;
                p.Icons[spell.Number]=row.Action.Value.Icon;
                p.ActionIds[spell.Number]=row.Action.RowId;
                if (services.Unlock.IsAozActionUnlocked(row)) p.Learned.Add(spell.Number);
            }
            if (!QuestRules.CanReadSpells(p.Level,p.OnBlue,p.Learned.Contains(1),
                services.Unlock.IsQuestCompleted(services.Data.GetExcelSheet<Quest>().GetRow(QuestRules.Starter))))
            {
                p.MissingData.Add("Waiting for Water Cannon and the character's spell unlocks.");
                return p;
            }
            if (p.Learned.Contains(pendingTotem)) pendingTotem=0;
            if (p.OnBlue)
            {
                var am=ActionManager.Instance();
                if (am==null || am->BlueMageActions.Length!=24) return p;
                foreach (var action in am->BlueMageActions)
                {
                    if (action==0) continue;
                    if (!byAction.TryGetValue(action,out int n) || !p.Learned.Contains(n)) return p;
                    p.Equipped.Add(n);
                }
            }
            p.Valid=true;
        }
        catch (Exception e)
        {
            p.MissingData.Add("Blue Magic spell data unavailable. Wait for the character to load.");
            services.Log.Debug(e,"Azure could not validate the spellbook.");
            return p;
        }

        void ReadSection(string name,System.Action read)
        {
            try { read(); }
            catch (Exception e)
            {
                p.MissingData.Add(name+" unavailable.");
                services.Log.Debug(e,"Azure could not refresh "+name);
            }
        }
        ReadSection("Map",()=>
        {
            var position=services.Objects.LocalPlayer!.Position;
            var map=services.Data.GetExcelSheet<TerritoryType>().GetRow(p.Territory).Map.ValueNullable;
            if (map is {} row && row.SizeFactor!=0)
                p.MapPosition=MapUtil.WorldToMap(new Vector2(position.X,position.Z),row);
        });
        ReadSection("Masked Carnivale",()=>ReadStages(p));
        ReadSection("Job quests",()=>ReadQuests(p));
        ReadSection("Equipment and totems",()=>ReadInventory(p));
        ReadSection("Free totem offers",()=>ScanClaims(p));
        ReadSection("Weekly challenges",()=>ReadWeekly(p));
        ReadSection("Achievements",()=>ReadAchievements(p));
        ReadSection("Blue Mage Log",()=>ReadLog(p));
        if (!Ready || services.Player.ContentId!=character) return new Progress();
        return p;
    }

    private Quest[]? quests;
    private void ReadQuests(Progress p)
    {
        if (quests==null)
        {
            var unlock=services.Data.GetExcelSheet<ClassJob>().GetRow(BlueMage).UnlockQuest.Value;
            uint genre=unlock.JournalGenre.RowId;
            if (genre==0) throw new InvalidDataException();
            quests=services.Data.GetExcelSheet<Quest>().Where(q=>q.JournalGenre.RowId==genre && q.RowId!=0)
                .OrderBy(q=>q.RowId).ToArray();
        }
        p.QuestSpells=prerequisites;
        var objectives=new List<Objective>(quests.Length);
        foreach (var quest in quests)
        {
            bool done=services.Unlock.IsQuestCompleted(quest);
            if (quest.RowId==TotemUnlockQuest) p.TotemQuest=done;
            int level=quest.ClassJobLevel[0];
            p.QuestLevels[quest.RowId]=level;
            string hint=quest.RowId==QuestRules.Unlock ? $"Combat job Lv. {level}" : $"BLU Lv. {level}";
            int stage=QuestRules.Stage(quest);
            if (stage!=0)
            {
                p.QuestStages[quest.RowId]=stage;
                string status=!p.StagesAvailable ? "unverified" : p.Cleared.Contains(stage) ? "cleared" : "needed";
                hint+=$" · Masked Carnivale stage {stage} ({status})";
            }
            if (!done && QuestRules.MissingPredecessor(quest,services.Unlock.IsQuestCompleted,true) is {} missing)
            {
                p.QuestBlocks[quest.RowId]=missing;
                hint+=" · "+missing;
            }
            if (prerequisites.TryGetValue(quest.RowId,out var needed))
                hint+=" · "+string.Join(", ",needed.Select(n=>$"#{n} {p.Names[n]}"+(p.Learned.Contains(n)?" (learned)":" (needed)")));
            objectives.Add(new(quest.Name.ExtractText(),done,hint,quest.RowId));
        }
        // A failed row must never leave a shorter all-complete quest list.
        p.Quests=objectives;
        // Native cap follows the equipped job. Off-job the latest BLU job
        // quest is a lower bound; never use the main battle job's level cap.
        if (p.MaxLevel==0 && quests.Length!=0)
        {
            p.MaxLevel=Math.Max(p.Level,quests.Max(q=>(int)q.ClassJobLevel[0]));
            p.MissingData.Add("Equip Blue Mage for live level cap, item level and spell slots.");
        }
    }

    private void ReadInventory(Progress p)
    {
        var inv=InventoryManager.Instance();
        if (inv==null) throw new InvalidDataException();
        foreach (var (number,id) in totemIds)
            if (!p.Learned.Contains(number) && inv->GetInventoryItemCount(id,false,false,false)>0)
            {
                p.Totems.Add(number);
                p.TotemItems[number]=id;
            }
        if (!p.OnBlue) return;
        var items=services.Data.GetExcelSheet<Item>();
        var gear=inv->GetInventoryContainer(InventoryType.EquippedItems);
        if (gear==null || !gear->IsLoaded || gear->Items==null || gear->Size!=14) throw new InvalidDataException();
        int worst=100;
        for (int i=0;i<gear->Size;i++)
        {
            var slot=gear->Items[i];
            if (slot.IsSymbolic) throw new InvalidDataException();
            if (slot.ItemId==0) continue;
            var item=items.GetRow(slot.ItemId);
            string label=item.Name.ExtractText();
            if (i!=13)
            {
                int condition=Math.Clamp(slot.Condition/300,0,100);
                worst=Math.Min(worst,condition);
                label+=$" · i{item.LevelItem.RowId} · {condition}%";
            }
            if (i is >=2 and <=12 && i!=5 && item.LevelItem.RowId>0 && item.LevelItem.RowId<p.ItemLevel)
                p.UpgradeSlots.Add((label,item.LevelItem.RowId));
            p.Equipment.Add(label);
        }
        if (gear->Items[0].ItemId!=0) p.Durability=worst;
    }
}
