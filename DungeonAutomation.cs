using static Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace SentinelAzure;

internal sealed partial class Feature
{
    private readonly DutyNavigation navigation=null!;
    private readonly DungeonEntry entry=null!;
    private DungeonRun? expedition;

    private string? DungeonReason(AzureSource source)
    {
        var prefs=character.Preferences;
        if (!prefs.AllowDungeons || !prefs.UseAutoDuty) return "Automatic dungeon routes are off.";
        if (DungeonTeachers.Find(source) is not {Automatic:true} teacher) return "Guided encounter.";
        if (navigation==null) return "Check AutoDuty connections.";
        if (!navigation.Available(source.TerritoryId)) return navigation.Reason(source.TerritoryId);
        return DungeonRun.Eligibility(progress,source,teacher,character.AutoEquip);
    }

    private void StartExpedition(PlannedSpell plan,long now)
    {
        var site=plan.Pick.Source;
        if ((DungeonReason(site) ?? hunter.ControllerConflict() ?? navigation.Preflight(site.TerritoryId)) is {} error)
        { EndRun(error,false); return; }
        if (services.Condition[Mounted])
        {
            if (services.Condition[InFlight]) { EndRun("Land before preparing the dungeon set.",false); return; }
            var result=hunter.Dismount(now);
            if (result.State==Activity.Paused) EndRun(result.Message,false);
            else { status=result.Message; nextDecision=now+700; }
            return;
        }
        if (character.AutoEquip)
        {
            var set=Loadouts.Dungeon(progress,plan.Spell.Number);
            if (!set.Ready) { EndRun(set.Reason,false); return; }
            if (!reader.TryEquip(set.Numbers,out var message) || !progress.Equipped.SetEquals(set.Numbers))
            {
                if (equipSince==0) equipSince=now;
                if (now-equipSince>130000) EndRun("Dungeon set timed out. "+message,false);
                else { status="Checking dungeon set. "+message; nextDecision=now+900; scanAt=0; }
                return;
            }
        }
        equipSince=scanAt=0;
        expedition=new(services,hunter,navigation,entry,plan,owner,now);
        Record($"#{plan.Spell.Number} · {site.Location} · AutoDuty travel, Azure combat. Waiting for {site.Enemy} to use {plan.Spell.Name}.");
    }

    private void TickExpedition(WorkOrder q,long now)
    {
        var run=expedition!;
        var plan=run.Plan;
        var prefs=character.Preferences;
        if (!prefs.AllowDungeons || !prefs.UseAutoDuty || !lease.IsHeld)
        { EndRun("Dungeon route stopped. Check settings and activity ownership.",false); return; }
        var result=run.Tick(progress,now);
        if (result.State==Activity.Running) { status=result.Message; return; }
        if (result.State is not (Activity.Learned or Activity.Attempt))
        { EndRun(result.Message,false); return; }
        if (!run.Stop()) { EndRun("Check AutoDuty before starting another run.",false); return; }
        expedition=null;
        SaveLesson(plan,result.State==Activity.Learned?"Learned":run.Wiped?"Duty wipe":run.VerifiedKill?"Still missing":"Duty incomplete");
        DungeonRun.Account(q,character,plan,result.State,run.VerifiedKill,run.Wiped);
        Record($"#{plan.Spell.Number} · {plan.Pick.Source.Location} · {result.Message}");
        scanAt=probesAt=0;
        nextDecision=now+(run.Wiped?6500:2200);
    }
}
