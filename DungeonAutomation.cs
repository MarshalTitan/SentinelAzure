using static Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace SentinelAzure;

internal sealed partial class Feature
{
    private readonly DutyNavigation navigation=null!;
    private readonly DungeonEntry entry=null!;
    private DungeonRun? expedition;

    internal static bool DutyEnabled(AzureSource source,AzurePreferences prefs) =>
        prefs.AutomaticEntry && (source.Kind switch
        {
            "Dungeon"=>prefs.AllowDungeons && prefs.UseAutoDuty,
            "Trial"=>prefs.AllowTrials,
            "Raid"=>prefs.AllowRaids,
            _=>false
        });

    private string? DungeonReason(AzureSource source)
    {
        var prefs=character.Preferences;
        if (!DutyEnabled(source,prefs)) return "Automatic duty entry or this source type is off.";
        if (DungeonTeachers.Find(source) is not {Automatic:true} teacher) return "Guided encounter.";
        if (DungeonTeachers.Arena(source))
        {
            if (services==null || !services.Nav.Compatible) return "Enable MappingTheRealm for the opening encounter.";
        }
        else
        {
            if (navigation==null) return "Check AutoDuty connections.";
            if (!navigation.Available(source.TerritoryId)) return navigation.Reason(source.TerritoryId);
        }
        return DungeonRun.Eligibility(progress,source,teacher,character.AutoEquip);
    }

    private void StartExpedition(PlannedSpell plan,long now,IEnumerable<PlannedSpell> route)
    {
        var site=plan.Pick.Source;
        bool arena=DungeonTeachers.Arena(site);
        if ((DungeonReason(site) ?? hunter.ControllerConflict() ?? (arena ?
            (services.Nav.Blocked || services.Nav.Busy ? "Another movement owner is active." : null)
            : navigation.Preflight(site.TerritoryId))) is {} error)
        { EndRun(error,false); return; }
        if (services.Condition[Mounted])
        {
            if (services.Condition[InFlight]) { EndRun("Land before preparing the dungeon set.",false); return; }
            var result=hunter.Dismount(now);
            if (result.State==Activity.Paused) EndRun(result.Message,false);
            else { status=result.Message; nextDecision=now+700; }
            return;
        }
        var prefs=character.Preferences;
        bool synced=DungeonRun.SyncFor(site,prefs,progress);
        var itinerary=DungeonRun.Group(plan,route.Where(x=>
            x.Pick.Source.DutyId==site.DutyId && !progress.Learned.Contains(x.Spell.Number) &&
            DungeonReason(x.Pick.Source)==null && DungeonRun.SyncFor(x.Pick.Source,prefs,progress)==synced));
        if (itinerary.Length==0) { EndRun("No verified teachers remain for this duty.",false); return; }
        if (character.AutoEquip)
        {
            int setFor=itinerary.FirstOrDefault(x=>x.Spell.Number is 5 or 41)?.Spell.Number??plan.Spell.Number;
            var set=Loadouts.Dungeon(progress,setFor);
            if (!set.Ready) { EndRun(set.Reason,false); return; }
            if (!reader.TryEquip(set.Numbers,out var message) || !progress.Equipped.SetEquals(set.Numbers))
            {
                if (equipSince==0) equipSince=now;
                if (now-equipSince>130000) EndRun("Dungeon set timed out. "+message,false);
                else { status="Checking dungeon set. "+message; nextDecision=now+900; scanAt=0; }
                return;
            }
        }
        foreach (var goal in itinerary)
        {
            var source=goal.Pick.Source;
            if (DungeonRun.Eligibility(progress,source,DungeonTeachers.Find(source)!,false) is {} blocker)
            { EndRun(blocker,false); return; }
        }
        if (synced && (!progress.Equipped.IsSupersetOf([91,30]) || !progress.Equipped.Overlaps([58,108,13])))
        { EndRun("Equip Basic Instinct, Mighty Guard and a heal for solo sync.",false); return; }
        equipSince=scanAt=0;
        expedition=new(services,hunter,navigation,entry,itinerary,owner,now,synced,prefs);
        Record($"#{string.Join(", #",itinerary.Select(x=>x.Spell.Number))} · {site.Location} · "+
            $"{(arena?"MTR approach":"AutoDuty travel")}, Azure combat · unrestricted solo, level sync {(synced?"on":"off")}.");
    }

    private void TickExpedition(WorkOrder q,long now)
    {
        var run=expedition!;
        var prefs=character.Preferences;
        if (!DutyEnabled(run.Plan.Pick.Source,prefs) || !lease.IsHeld)
        { EndRun("Duty route stopped. Check settings and activity ownership.",false); return; }
        var result=run.Tick(progress,now);
        if (result.State==Activity.Running) { status=result.Message; return; }
        if (result.State is not (Activity.Learned or Activity.Attempt))
        {
            if (result.State==Activity.Paused)
            {
                var source=run.Plan.Pick.Source;
                q.Reject(source.Id,result.Message,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),true);
                character.Deferrals++;
                SaveLesson(run.Plan,"Interrupted · "+result.Message);
            }
            EndRun(result.Message,false);
            return;
        }
        if (!run.Stop()) { EndRun("Check AutoDuty before starting another run.",false); return; }
        expedition=null;
        bool missing=false;
        var counted=new HashSet<uint>();
        foreach (var goal in run.Attempted)
        {
            int number=goal.Spell.Number;
            bool learned=progress.Learned.Contains(number);
            bool verified=run.Defeated(number), qualified=run.Qualified(number);
            bool wipe=run.Wiped && !verified;
            var row=DungeonTeachers.Find(goal.Pick.Source)!;
            string outcome=learned?"Learned":wipe?"Duty wipe":verified && qualified?"Still missing after a verified effect":
                run.Failure??(verified?"Teacher died before the effect was verified":"Encounter incomplete");
            DungeonRun.Account(q,character,goal,learned?Activity.Learned:Activity.Attempt,verified,wipe,qualified,
                (verified || learned) && counted.Add(row.BaseId),outcome);
            if (!learned && (!verified || wipe || !qualified)) ReportFault(outcome,number);
            else signals?.Emit(learned ? SentinelCore.Diagnostics.SignalKind.Milestone :
                SentinelCore.Diagnostics.SignalKind.Checkpoint,number);
            SaveLesson(goal,outcome);
            Record($"#{number} · {goal.Pick.Source.Location} · {goal.Pick.Source.Enemy} · {outcome}");
            missing|=!learned;
        }
        scanAt=probesAt=0;
        if (missing && !prefs.AutomaticRetry) { EndRun("Automatic duty retry is off. Resume for another attempt.",false); return; }
        nextDecision=ContinueAfterLesson(!missing && result.State==Activity.Learned && run.Attempted.Any(),run.Wiped)
            ? now : now+(run.Wiped?6500:2200);
    }
}
