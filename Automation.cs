using static Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace SentinelAzure;

internal sealed partial class Feature
{
    private PlannedSpell? active;
    private long readinessAt,restoreUntil,clock,nextDecision,equipSince;
    private (LoadoutMode Mode,int Stage)? manualSet;
    private string Current => active!=null ? $"#{active.Spell.Number} {active.Spell.Name} · {active.Pick.Source.Location}" :
        bridge?.Active==true ? $"Job quest {bridge.QuestId}" : character.Queue?.Mode.ToString()??"Idle";
    private PlannerContext Context => new(progress,character.Queue?.Attempts??[],
        character.Queue?.Unavailable(DateTimeOffset.UtcNow.ToUnixTimeSeconds())??[],CanRun);

    private bool CanRun(AzureSource source)
    {
        if (!progress.Valid || !progress.OnBlue) return false;
        if (source.Kind=="Totem") return progress.TotemItems.ContainsValue(source.ItemId) && source.ItemId!=0;
        if (hunter==null || !hunter.Supports(source) || progress.PartySize>1 || source.Level>progress.Level) return false;
        bool Local() => source.TerritoryId==progress.Territory;
        bool Enabled(string name) => providers.Any(p=>p.Name==name && p.Enabled);
        if (!Local() && source.TerritoryId!=0 && (!character.Teleport || !Enabled("Lifestream") ||
            !progress.TeleportGil.TryGetValue(source.TerritoryId,out int cost) || cost>character.MaxGil)) return false;
        var available=character.AutoEquip ? progress.Learned : progress.Equipped;
        if (!available.Contains(1) || (source.Id.StartsWith("5:") || source.Id.StartsWith("107:")) && !available.Contains(35)
            || source.Id.StartsWith("57:") && !available.Contains(12)) return false;
        return Enabled("vnavmesh") || Local() && progress.MapPosition is {} here && source.X>0 &&
            System.Numerics.Vector2.Distance(here,new(source.X,source.Y))<.5f;
    }
    private void Record(string message)
    {
        status=message;
        character.Record(message);
        Changed();
    }
    private void Start(RunMode mode,int[] numbers)
    {
        if (running) { status="Stop or pause the current queue first."; return; }
        if (!fresh || owner==0) { status="Wait for character data."; return; }
        if (mode is RunMode.Selected or RunMode.Weekly or RunMode.Stages or RunMode.Achievements && numbers.Length==0)
        { status="Select at least one objective."; return; }
        character.Queue=new() {Mode=mode,Targets=numbers.Distinct().ToArray()};
        character.Queue.Initial=mode switch
        {
            RunMode.Selected=>numbers.Except(progress.Learned).Count(),
            RunMode.Stages or RunMode.Weekly or RunMode.Achievements=>numbers.Length,
            RunMode.Quests=>progress.Quests.Count(q=>q.Done==false),
            _=>progress.LiveSpells.Count(s=>!progress.Learned.Contains(s.Number) &&
                (mode!=RunMode.World || s.Sources.Any(x=>x.World)) &&
                (mode!=RunMode.Totems || s.Sources.Any(x=>x.Kind=="Totem")))
        };
        Resume();
    }
    private void Resume()
    {
        if (running || character.Queue==null) return;
        if (!fresh || services==null) { status="Wait for a fresh character scan."; return; }
        if (!progress.OnBlue && !(progress.Level==0 && character.Queue.Mode is RunMode.Complete or RunMode.Quests))
        { Record("Switch to Blue Mage and resume."); return; }
        manualSet=null;
        restoreUntil=nextDecision=scanAt=readinessAt=equipSince=0;
        clock=Environment.TickCount64;
        running=true;
        Record($"Started · {character.Queue.Mode}. Checking readiness.");
    }
    private void EndRun(string message,bool clear)
    {
        running=false;
        hunter?.Stop();
        bridge?.Stop();
        active=null;
        manualSet=null;
        lease.Release();
        restoreUntil=character.Backup.Pending ? Environment.TickCount64+45000 : 0;
        if (clear) character.Queue=null;
        Record(message);
        scanAt=0;
    }

    private SpellSet Set(LoadoutMode mode,int stage)=>Objectives.Build(progress,character,mode,stage);
    private void Equip(LoadoutMode mode,int stage)
    {
        if (running || !fresh) { status="Pause and wait for a verified spellbook before changing sets."; return; }
        restoreUntil=0;
        manualSet=(mode,stage);
    }
    private void ProcessSet(long now)
    {
        if (manualSet==null && restoreUntil==0) return;
        if (!lease.TryAcquire())
        {
            if (now>restoreUntil)
            {
                status="Spell change deferred. Another Sentinel activity is running.";
                manualSet=null;
                restoreUntil=0;
            }
            return;
        }
        try
        {
            if (manualSet is {} change)
            {
                manualSet=null;
                var set=Set(change.Mode,change.Stage);
                if (!set.Ready) { Record(set.Reason); return; }
                reader.TryEquip(set.Numbers,out var info);
                Record(info);
            }
            else if (reader.TryRestore(out var info) || now>restoreUntil)
            {
                restoreUntil=0;
                if (character.Backup.Pending) Record("Original set saved. "+info);
                else { character.Record(info); Changed(); }
            }
        }
        finally { lease.Release(); scanAt=0; }
    }

    private void Execute(long now)
    {
        if (character.Queue is not {} q) { EndRun("No queue.",true); return; }
        if (now-clock>=1000)
        {
            long seconds=(now-clock)/1000;
            clock+=seconds*1000;
            q.Seconds+=seconds;
            character.Seconds+=seconds;
            if (q.Seconds%15==0) Changed();
        }
        if (bridge.Active)
        {
            uint id=bridge.QuestId;
            HandleQuest(q,id,bridge.Tick(),now);
            return;
        }
        if (active is {} plan)
        {
            var site=plan.Pick.Source;
            if (site.Kind=="Totem" && !fresh) return;
            HuntResult r=site.Kind=="Totem" ? reader.UseTotem(plan.Spell.Number) :
                hunter.Tick(plan.Spell,site,progress,character.Teleport,character.MaxGil);
            if (r.State==Activity.Running) { status=r.Message; return; }
            if (r.State==Activity.Paused) { EndRun(r.Message,false); return; }
            active=null;
            if (r.State==Activity.Learned)
            {
                character.Acquired++;
                if (site.World) character.Kills++;
                q.Completed++;
            }
            else if (r.State==Activity.Attempt)
            {
                character.Kills++;
                q.Count(site.Id);
                if (q.Attempts[site.Id]>=character.Preferences.MaxAttempts) q.Problems[site.Id]="Attempt limit reached.";
            }
            else
            {
                character.Deferrals++;
                q.Reject(site.Id,r.Message,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),r.State==Activity.Unavailable);
            }
            Record($"#{plan.Spell.Number} · {site.Location} · {r.Message}");
            nextDecision=now+1200;
            scanAt=0;
            return;
        }
        if (now<nextDecision) return;
        if (services.Objects.LocalPlayer is not {IsDead:false} || services.Client.IsPvP ||
            services.Condition.Any(InCombat,BoundByDuty,BoundByDuty56,BoundByDuty95))
        { EndRun("Resume after leaving combat or the duty and returning to safety.",false); return; }
        if (!progress.OnBlue && progress.Level>0)
        { EndRun("Switch to Blue Mage to continue.",false); return; }
        var wait=Readiness();
        if (wait!=null || !lease.TryAcquire())
        {
            lease.Release();
            if (readinessAt==0) readinessAt=now;
            status=wait??"Waiting for "+SentinelCore.SentinelActivityLease.CurrentOwner;
            if (now-readinessAt>180000) EndRun("Readiness timed out. "+status,false);
            nextDecision=now+1000;
            return;
        }
        readinessAt=0;
        Decide(q,now);
    }

    private void HandleQuest(WorkOrder q,uint id,HuntResult result,long now)
    {
        if (result.State==Activity.Running) { status=result.Message; return; }
        if (result.State==Activity.Paused) { EndRun(result.Message,false); return; }
        if (result.State==Activity.Learned) { q.Completed++; character.CompletedQuests++; q.SkippedQuests.Clear(); }
        else { q.SkippedQuests.Add(id); character.Deferrals++; }
        Record(result.Message);
        nextDecision=now+1500;
        scanAt=0;
    }

    private void Decide(WorkOrder q,long now)
    {
        var ctx=Context;
        var quest=progress.Quests.FirstOrDefault(x=>x.Done==false);
        int[] needs=Objectives.QuestNeeds(progress,quest);
        string? guided=null;
        foreach (var goal in Objectives.Goals(q,character))
        {
            IEnumerable<int>? needed=null;
            if (goal==Goal.JobQuests || goal==Goal.Prerequisites && progress.Level==0)
            {
                if (quest==null || !character.UseQuests || needs.Length>0 || q.SkippedQuests.Contains(quest.Id)) continue;
                HandleQuest(q,quest.Id,bridge.Start(quest.Id),now);
                return;
            }
            if (goal==Goal.Prerequisites) { if (needs.Length==0) continue; needed=needs; }
            if (goal==Goal.Log) continue;
            if (goal==Goal.Achievements)
            {
                var objective=progress.Achievements.FirstOrDefault(a=>a.Done!=true &&
                    (q.Mode==RunMode.Complete || q.Targets.Contains((int)a.Id)));
                if (objective!=null) guided??="Review achievement · "+objective.Name;
                if (objective==null) continue;
                needed=progress.Achievements.Where(a=>a.Done==false && (q.Mode==RunMode.Complete || q.Targets.Contains((int)a.Id)))
                    .Select(a=>AzureStages.Achievement(a.Id)).Where(n=>n>0)
                    .SelectMany(n=>Set(LoadoutMode.Achievement,n).Missing).Distinct().ToArray();
            }
            if (goal is Goal.Stages or Goal.Weekly)
            {
                var list=goal==Goal.Weekly ? progress.Weekly : progress.Stages;
                var stages=list.Where(o=>o.Done==false && o.Id!=0 &&
                    (q.Mode==RunMode.Complete || q.Targets.Contains((int)o.Id))).ToArray();
                if (stages.Length==0) continue;
                var mode=goal==Goal.Weekly ? LoadoutMode.Weekly : LoadoutMode.Carnivale;
                guided??=$"Review and equip stage {stages[0].Id} on the {Objectives.Label(goal)} page. Enter and fight manually.";
                needed=stages.SelectMany(o=>Set(mode,(int)o.Id).Missing).Distinct().ToArray();
            }
            var plan=Objectives.Plan(ctx,character,q,goal,needed).FirstOrDefault();
            if (plan==null) continue;
            if (plan.Pick.Source.World && character.AutoEquip)
            {
                var loadout=Set(LoadoutMode.Farming,0);
                if (!loadout.Ready) { EndRun(loadout.Reason,false); return; }
                if (!reader.TryEquip(loadout.Numbers,out var message))
                {
                    if (equipSince==0) equipSince=now;
                    if (now-equipSince>30000) EndRun("Loadout timed out. "+message,false);
                    else { status=message; nextDecision=now+1000; }
                    return;
                }
            }
            equipSince=0;
            active=plan;
            scanAt=0;
            Record($"{Current} · {plan.Pick.Reason}");
            return;
        }
        bool done=q.Mode switch
        {
            RunMode.Selected=>q.Targets.All(progress.Learned.Contains),
            RunMode.Quests=>progress.Quests.Count>0 && progress.Quests.All(o=>o.Done==true),
            RunMode.World=>!progress.LiveSpells.Any(s=>!progress.Learned.Contains(s.Number) && s.Sources.Any(x=>x.World)),
            RunMode.Totems=>!progress.LiveSpells.Any(s=>!progress.Learned.Contains(s.Number) && s.Sources.Any(x=>x.Kind=="Totem")),
            RunMode.All=>progress.LiveSpells.All(s=>progress.Learned.Contains(s.Number)),
            RunMode.Leveling=>progress.MaxLevel>0 && progress.Level>=progress.MaxLevel,
            RunMode.Stages or RunMode.Weekly or RunMode.Achievements=>q.Targets.All(n=>
                (q.Mode==RunMode.Stages ? progress.Stages : q.Mode==RunMode.Weekly ? progress.Weekly :
                progress.Achievements).Any(o=>o.Id==n && o.Done==true)),
            _=>false
        };
        if (!done && guided==null)
        {
            var first=progress.LiveSpells.FirstOrDefault(s=>!progress.Learned.Contains(s.Number) &&
                (q.Mode!=RunMode.Selected || q.Targets.Contains(s.Number)) &&
                (q.Mode!=RunMode.World || s.Sources.Any(x=>x.World)) &&
                (q.Mode!=RunMode.Totems || s.Sources.Any(x=>x.Kind=="Totem")));
            if (first!=null && Planner.Rank(first,ctx,character.Preferences).FirstOrDefault() is {} pick)
                guided=$"#{first.Number} · {pick.Source.Location} · {pick.Reason}. Check sources and Plugins.";
        }
        EndRun(done ? "Queue complete. Verified against game data." :
            "No further automatic steps. "+(guided??"Check locked objectives and History, then resume."),done);
    }
}
