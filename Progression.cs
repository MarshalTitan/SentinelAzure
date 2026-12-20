using static Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace SentinelAzure;

internal static class Progression
{
    internal static bool IncludesJob(RunMode mode)=>mode is RunMode.Complete or RunMode.Leveling or RunMode.Quests;
    internal static int Gate(Progress p,Objective quest)
    {
        int stage=p.QuestStages.GetValueOrDefault(quest.Id);
        return stage!=0 && !p.Cleared.Contains(stage) ? stage : 0;
    }
    internal static int LevelForQuest(Progress p,Objective quest)
    {
        int target=p.QuestLevels.GetValueOrDefault(quest.Id);
        foreach (int n in Objectives.QuestNeeds(p,quest))
        {
            var spell=p.LiveSpells.FirstOrDefault(s=>s.Number==n);
            if (spell==null) continue;
            int level=spell.Sources.Where(s=>HuntRules.CanHunt(s) && s.Level>0 && s.Level<=p.MaxLevel)
                .Select(s=>s.Level).DefaultIfEmpty(0).Min();
            target=Math.Max(target,level);
        }
        return target;
    }
    internal static bool NeedsLevels(Progress p,Objective? quest,RunMode mode)=>
        p.Level>0 && p.OnBlue && p.MaxLevel>p.Level &&
        (mode!=RunMode.Quests || quest!=null && p.Level<LevelForQuest(p,quest));

    internal static bool Ready(Progress p,Objective quest,int[] missing)=>
        !p.QuestBlocks.ContainsKey(quest.Id) && Gate(p,quest)==0 &&
        (quest.Id==68728 || p.Level>=p.QuestLevels.GetValueOrDefault(quest.Id)) &&
        (missing.Length==0 || quest.Id is 68728 or 68729 && missing.All(n=>n==1));
}

internal sealed partial class Feature
{
    private bool leveling;
    private int levelAtStart;

    private void ActivateJob(WorkOrder q,long now)
    {
        if (!Progression.IncludesJob(q.Mode) || !character.UseQuests) { EndRun("Equip Blue Mage and resume.",false); return; }
        var change=bridge.EnsureBlue(now);
        if (change.State is Activity.Running or Activity.Learned)
        {
            status=change.Message;
            scanAt=0;
            nextDecision=now+800;
            return;
        }
        const uint starter=68729;
        if (change.State==Activity.Unavailable && character.UseQuests &&
            progress.Quests.FirstOrDefault(x=>x.Done==false)?.Id==starter && !q.SkippedQuests.Contains(starter))
        {
            HandleQuest(q,starter,bridge.Start(starter),now);
            return;
        }
        EndRun(change.Message,false);
    }

    private bool TryQuest(WorkOrder q,Objective? quest,int[] missing,long now)
    {
        if (!character.UseQuests || quest==null || q.SkippedQuests.Contains(quest.Id) ||
            !Progression.Ready(progress,quest,missing)) return false;
        HandleQuest(q,quest.Id,bridge.Start(quest.Id),now);
        return true;
    }

    private bool TryGate(WorkOrder q,Objective quest,long now,out int[] required)
    {
        required=[];
        int stage=Progression.Gate(progress,quest);
        if (stage==0 || !AutomaticStage(stage,LoadoutMode.Carnivale) ||
            !StageRoute.Eligible(progress,stage)) return false;
        var set=StageSet(LoadoutMode.Carnivale,stage).Set;
        if (!set.Ready) { required=set.Missing; return false; }
        StartChallenge(new(LoadoutMode.Carnivale,stage,(uint)stage),now);
        return true;
    }

    private void StartLeveling(long now)
    {
        if (services.Condition[Mounted] && character.AutoEquip)
        {
            if (services.Condition[InFlight]) { EndRun("Land and resume before preparing the leveling set.",false); return; }
            var result=hunter.Dismount(now);
            if (result.State==Activity.Paused) EndRun(result.Message,false);
            else { status=result.Message; nextDecision=now+700; }
            return;
        }
        if (character.AutoEquip)
        {
            var set=Set(LoadoutMode.Leveling,0);
            if (!set.Ready) { EndRun(set.Reason,false); return; }
            if (!reader.TryEquip(set.Numbers,out var message))
            {
                if (equipSince==0) equipSince=now;
                if (now-equipSince>45000) EndRun("Leveling set unavailable. "+message,false);
                else { status=message; nextDecision=now+1000; }
                return;
            }
        }
        else if (!progress.Equipped.Contains(1))
        { EndRun("Equip Water Cannon or enable automatic field sets.",false); return; }
        equipSince=scanAt=0;
        leveling=true;
        levelAtStart=progress.Level;
        status=$"Level {levelAtStart} · checking solo hunting grounds.";
    }

    private void LevelTick(WorkOrder queue,long now)
    {
        if (!lease.IsHeld) { EndRun("Leveling lost activity control. Resume when ready.",false); return; }
        var result=hunter.LevelTick(progress,character.Teleport,character.FareLimit,now);
        if (result.State==Activity.Running) { status=result.Message; return; }
        leveling=false;
        if (result.State is not (Activity.Attempt or Activity.Learned))
        { EndRun(result.Message,false); return; }
        queue.LevelKills++;
        character.Kills++;
        if (result.State==Activity.Learned)
        {
            int gain=Math.Max(1,progress.Level-levelAtStart);
            queue.LevelsGained+=gain;
            queue.Completed+=gain;
            queue.SkippedQuests.Clear();
            Record(result.Message);
        }
        else { status=result.Message; Changed(); }
        nextDecision=now+950;
        scanAt=0;
    }

    private bool JoinStage(WorkOrder q,long now)
    {
        if (services.Client.TerritoryType!=StageIdentity.Territory || !character.AutomateStages ||
            !character.PrepareStages || q.Mode is not (RunMode.Complete or RunMode.Stages or RunMode.Quests or RunMode.Leveling)) return false;
        int stage=arena.CurrentStage();
        if (stage==0) { status="Verifying the active Masked Carnivale stage."; return true; }
        bool gate=q.Mode is RunMode.Quests or RunMode.Leveling && progress.Quests.FirstOrDefault(o=>o.Done==false) is {} quest &&
            Progression.Gate(progress,quest)==stage;
        if (stage<1 || !gate && !ArenaFlow.Requested(q,character,progress,stage))
        { EndRun("This duty does not match an uncleared stage in this queue.",false); return true; }
        if (!StageRoute.Compatible(progress,character,stage))
        { EndRun($"Stage {stage} needs a different spell set. Leave the duty and resume for automatic setup.",false); return true; }
        if (!lease.TryAcquire()) { EndRun("Another Sentinel activity is running. Resume when ready.",false); return true; }
        StartArena(new(LoadoutMode.Carnivale,stage,(uint)stage),now);
        return true;
    }
}
