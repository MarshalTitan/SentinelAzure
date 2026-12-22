using static Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace SentinelAzure;

internal sealed partial class Feature
{
    private DutyLesson? dungeon;
    private bool dungeonEntered;

    private void StopDungeon()
    {
        var previous=dungeon;
        dungeon=null;
        dungeonEntered=false;
        previous?.Dispose();
    }

    // This is a guided fallback only. Keep ordinary automatic planning separate
    // so a dungeon can never be sent to the open-world hunter. The shared ranker
    // still checks the manual pin, attempt cap, solo suitability and duty unlock.
    private PlannedSpell? DungeonPlan(WorkOrder q,IEnumerable<int> needs,uint duty=0)
    {
        if (!progress.Valid || !progress.OnBlue || progress.PartySize>1 ||
            !character.Preferences.AllowDungeons) return null;
        var targets=needs.Where(n=>n is 10 or 41).Except(progress.Learned).ToArray();
        if (targets.Length==0) return null;
        var context=Context with {GuidedDungeonLesson=true,CanAutomate=s=>DutyLesson.Supports(s) && (duty==0 || s.DutyId==duty)};
        return Objectives.Plan(context,character,q,Goal.Prerequisites,targets).FirstOrDefault();
    }

    private bool TryQuestDungeon(WorkOrder q,int[] needs,long now) =>
        DungeonPlan(q,needs) is {} plan && TryDungeonGuide([plan],now);

    // Starting or resuming in a dungeon never changes an equipped spell.
    // Require the exact selected spell or the active job quest's prerequisite.
    private bool JoinDungeon(WorkOrder q,long now)
    {
        uint duty=services.Duty.ContentFinderCondition.RowId;
        if (duty is not (2 or 5) || services.Client.IsPvP ||
            services.Objects.LocalPlayer is not {IsDead:false}) return false;
        int[] needs;
        if (q.Mode==RunMode.Selected) needs=q.Targets;
        else if (q.Mode==RunMode.All) needs=[41,10];
        else
        {
            if (!character.UseQuests || !Progression.IncludesJob(q.Mode)) return false;
            var quest=progress.Quests.FirstOrDefault(x=>x.Done==false);
            if (quest==null || progress.QuestBlocks.ContainsKey(quest.Id) ||
                progress.QuestLevels.GetValueOrDefault(quest.Id)>progress.Level) return false;
            needs=Objectives.QuestNeeds(progress,quest);
        }
        var plan=DungeonPlan(q,needs,duty);
        if (plan==null || services.Client.TerritoryType!=plan.Pick.Source.TerritoryId) return false;
        BeginDungeon(plan,[plan],now);
        return true;
    }

    private bool TryDungeonGuide(PlannedSpell[] route,long now)
    {
        var plan=route.FirstOrDefault();
        if (plan==null || !plan.Pick.Available || !DutyLesson.Supports(plan.Pick.Source) ||
            progress.PartySize>1 || !character.Preferences.AllowDungeons) return false;
        if (character.AutoEquip)
        {
            if (services.Condition[Mounted])
            {
                if (services.Condition[InFlight]) { EndRun("Land to prepare the dungeon set and resume.",false); return true; }
                var result=hunter.Dismount(now);
                if (result.State==Activity.Paused) EndRun(result.Message,false);
                else { status=result.Message; nextDecision=now+700; }
                return true;
            }
            var loadout=Loadouts.Dungeon(progress,plan.Spell.Number);
            if (!loadout.Ready) { EndRun(loadout.Reason,false); return true; }
            if (!reader.TryEquip(loadout.Numbers,out var message))
            {
                if (equipSince==0) equipSince=now;
                if (now-equipSince>30000) EndRun("Dungeon loadout timed out. "+message,false);
                else { status=message; nextDecision=now+1000; }
                return true;
            }
        }
        BeginDungeon(plan,route,now);
        return true;
    }

    private void BeginDungeon(PlannedSpell plan,PlannedSpell[] route,long now)
    {
        StopDungeon();
        dungeon=new(services);
        manualPlan=plan;
        sameStop=route.Where(x=>x.Pick.Stop==plan.Pick.Stop).Select(x=>x.Spell.Number).ToArray();
        guideAt=now;
        guideDoneAt=equipSince=scanAt=0;
        lease.Release();
        var site=plan.Pick.Source;
        string equip=!character.AutoEquip && !progress.Equipped.Contains(1) ? "Equip Water Cannon first. " : "";
        Record($"{equip}Enter {site.Location} solo, unrestricted with level sync off. Clear the route to {site.Enemy}. Azure assists within 22 yalms for #{plan.Spell.Number}.");
    }

    // GuideTick owns all spellbook accounting, including any other spells
    // learned during the same visit. It resumes the queue after the player exits.
    private bool DungeonTick(WorkOrder q,long now)
    {
        if (dungeon==null || manualPlan is not {} plan) return false;
        var site=plan.Pick.Source;
        if (progress.Learned.Contains(plan.Spell.Number))
        {
            StopDungeon();
            lease.Release();
            status=$"{plan.Spell.Name} verified. Leave the dungeon to continue.";
            return false;
        }
        if (!character.Preferences.AllowDungeons)
        { EndRun("Dungeon farming disabled. Check your preferences and resume.",false); return true; }
        if (services.Client.TerritoryType!=site.TerritoryId || services.Duty.ContentFinderCondition.RowId!=site.DutyId)
        {
            if (!dungeonEntered) return true;
            bool attempted=dungeon.Active;
            StopDungeon();
            lease.Release();
            if (attempted)
            {
                q.Reject(site.Id,"Left the encounter before the spell was verified.",DateTimeOffset.UtcNow.ToUnixTimeSeconds(),true);
                character.Deferrals++;
            }
            manualPlan=null;
            scanAt=0;
            nextDecision=now+2000;
            Record($"Left {site.Location} without verifying {plan.Spell.Name}. Rechecking available sources.");
            return true;
        }
        dungeonEntered=true;
        if (!lease.TryAcquire())
        {
            if (dungeon.Active) EndRun("Another Sentinel activity took control. Check the encounter and resume.",false);
            else status="Waiting for other Sentinel activity to finish.";
            return true;
        }
        var result=dungeon.Tick(plan,progress,now);
        if (!dungeon.Active) lease.Release();
        if (result.State==Activity.Running) status=result.Message;
        else if (result.State==Activity.Attempt)
        {
            SaveLesson(plan,"Encounter · still missing");
            q.Count(site.Id);
            character.Kills++;
            StopDungeon();
            Record(result.Message+" Leave the dungeon to recheck the queue.");
        }
        else if (result.State==Activity.Unavailable)
        {
            StopDungeon();
            Record(result.Message+" Continue manually. Azure will check your spellbook.");
        }
        else if (result.State==Activity.Paused) EndRun(result.Message,false);
        return true;
    }
}
