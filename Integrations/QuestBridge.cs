using System.Globalization;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace SentinelAzure;

// The queue owns the Sentinel activity lease. Only one named quest is delegated
// per request. No movement, target selection or combat inputs are sent here.
internal sealed class QuestBridge(Services services)
{
    internal uint QuestId { get; private set; }
    internal bool Active => QuestId != 0;
    private ulong character;
    private string key = "";
    private byte sequence;
    private uint territory;
    private long started, changed, idleSince, lastPoll;
    private bool confirmed;

    // Questionable uses short numeric IDs, while Excel rows include 0x10000.
    // Never truncate another content type into the job quest list.
    internal static uint ShortId(uint id)
    {
        if (id >= 0x10000) id -= 0x10000;
        return id is >=3192 and <=3199 or >=3732 and <=3737 or >=3989 and <=3994 or >=4773 and <=4778 ? id : 0;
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
            if (!services.Client.IsLoggedIn || !services.Player.IsLoaded || services.Player.ContentId==0 ||
                services.Client.IsPvP || Zoning || services.Condition[ConditionFlag.InCombat] ||
                services.Condition[ConditionFlag.BoundByDuty] || services.Condition[ConditionFlag.BoundByDuty56] ||
                services.Condition[ConditionFlag.LoggingOut] || services.Objects.LocalPlayer is not {IsDead:false})
                return new(Activity.Blocked,"Start the quest outside combat and duties.");
            if (services.Data.GetExcelSheet<Quest>().GetRowOrDefault(0x10000u+shortId) is not { } row)
                return new(Activity.Unavailable,"Quest data unavailable.");
            if (services.Unlock.IsQuestCompleted(row)) return new(Activity.Learned,"Quest already complete.");
            if (shortId != 3192 && services.Player.ClassJob.RowId != 36)
                return new(Activity.Blocked,"Switch to Blue Mage for this quest.");
            if (!Available) return new(Activity.Unavailable,"Load a compatible Questionable build for quest automation.");
            if (Read<bool>("IsRunning")) return new(Activity.Blocked,"Questionable is already running.");
            string target = shortId.ToString(CultureInfo.InvariantCulture);
            if (!Request("IsQuestAccepted", target) && !Request("IsReadyToAcceptQuest", target))
                return new(Activity.Blocked,"Quest locked. Check job level, prerequisite spells and previous quests.");
            _ = Read<string?>("GetCurrentQuestId");
            sequence=QuestManager.GetQuestSequence(shortId);
            territory=services.Client.TerritoryType;
            character=services.Player.ContentId;
            if (!Request("StartSingleQuest", target))
                return new(Activity.Unavailable,"Questionable did not accept this quest. Check the installed quest paths.");
            QuestId=id;
            key=target;
            started=changed=Environment.TickCount64;
            idleSince=lastPoll=0;
            confirmed=false;
            return new(Activity.Running,$"Waiting for Questionable to begin quest {key}.");
        }
        catch (Exception) { return new(Activity.Paused,"Cannot verify the quest handoff. Check Questionable before retrying."); }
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
