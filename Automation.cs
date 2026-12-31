using SentinelCore.Diagnostics;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace SentinelAzure;

internal sealed partial class Feature
{
    private PlannedSpell? active;
    private long readinessAt,restoreUntil,clock,nextDecision,equipSince;
    private (LoadoutMode Mode,int Stage)? manualSet;
    private string Current => leveling ? $"Leveling · BLU {progress.Level}/{progress.MaxLevel}" :
        expedition is {} run ? $"#{run.Plan.Spell.Number} {run.Plan.Spell.Name} · {run.Plan.Pick.Source.Location}" :
        active!=null ? $"#{active.Spell.Number} {active.Spell.Name} · {active.Pick.Source.Location}" :
        manualPlan!=null ? $"Guided · {manualPlan.Pick.Source.Location}" :
        bridge?.Active==true ? $"Job quest {bridge.QuestId}" :
        challenge is {} target ? $"{target.Mode} · Stage {target.Stage}" :
        character.Queue?.Mode.ToString()??"Idle";
    private PlannerContext Context => new(progress,character.Queue?.Attempts??[],
        character.Queue?.Unavailable(DateTimeOffset.UtcNow.ToUnixTimeSeconds())??[],CanRun)
        { CanPrepare = s=>CanRun(s,false), Misses=character.Queue?.Misses, Failures=character.Queue?.Failures };

    private bool CanRun(AzureSource source) => CanRun(source,true);
    private bool CanRun(AzureSource source,bool checkPrepared)
    {
        if (!progress.Valid || !progress.OnBlue) return false;
        if (source.Kind is "Dungeon" or "Trial" or "Raid") return DungeonReason(source)==null;
        if (source.Kind=="Totem") return source.ItemId!=0 && (progress.TotemItems.ContainsValue(source.ItemId) ||
            reader!=null && reader.OfferAvailable(source.ItemId));
        if (source.Kind=="Carnivale")
            return AutomaticStage(source.Stage,LoadoutMode.Carnivale) && StageRoute.Eligible(progress,source.Stage) &&
                progress.PartySize<=1 && Objectives.Build(progress,character,LoadoutMode.Carnivale,source.Stage).Ready;
        if (hunter==null || !hunter.Supports(source) || progress.PartySize>1 || source.Level>progress.Level) return false;
        bool Local() => source.TerritoryId==progress.Territory;
        bool Enabled(string name) => providers.Any(p=>p.Name==name && p.Enabled);
        uint via=Hinterlands.Poroggo(source) ? Hinterlands.City : source.TerritoryId;
        if (!Local() && via!=progress.Territory && via!=0 && (!character.Teleport || !Enabled("Lifestream") ||
            !progress.TeleportGil.TryGetValue(via,out int cost) || cost>character.FareLimit)) return false;
        var available=character.AutoEquip ? progress.Learned : progress.Equipped;
        if (progress.Level<8 && !available.Overlaps([31,35,20])) return false;
        if (!available.Contains(1) || checkPrepared && !FieldPreparation.Ready(source,progress.Level,available)) return false;
        return services.Nav.Compatible || Local() && progress.MapPosition is {} here && source.X>0 &&
            System.Numerics.Vector2.Distance(here,new(source.X,source.Y))<.5f;
    }
    private void Record(string message)
    {
        status=message;
        character.Record(message);
        Changed();
    }
    private void Start(RunMode mode,int[] numbers,int firstStage=1,bool solo=false)
    {
        if (running || claim!=0) { status="Finish the current request or pause the queue first."; return; }
        if (!fresh || owner==0) { status="Wait for character data."; return; }
        if (mode is RunMode.Selected or RunMode.Weekly or RunMode.Stages or RunMode.Achievements && numbers.Length==0)
        { status="Select at least one objective."; return; }
        if (solo && (!progress.OnBlue || SoloPlan.InParty(progress.PartySize,services.Party.Length)))
        { status="Equip Blue Mage and leave your party before starting Solo Completion."; return; }
        character.Queue=new() {Mode=mode,Targets=numbers.Distinct().ToArray(),FirstStage=firstStage,SoloSession=solo};
        if (character.Queue.SoloRun)
        {
            character.Queue.StartedMissing=SoloPlan.Missing(progress,character.Queue);
            character.Queue.Initial=character.Queue.StartedMissing.Length;
            Resume();
            return;
        }
        character.Queue.Initial=mode switch
        {
            RunMode.Selected=>numbers.Except(progress.Learned).Count(),
            RunMode.Stages or RunMode.Weekly or RunMode.Achievements=>numbers.Length,
            RunMode.Quests=>progress.Quests.Count(q=>q.Done==false),
            RunMode.Leveling=>Math.Max(0,progress.MaxLevel-progress.Level),
            _=>progress.LiveSpells.Count(s=>!progress.Learned.Contains(s.Number) &&
                (mode!=RunMode.World || s.Sources.Any(x=>x.World)) &&
                (mode!=RunMode.Totems || s.Sources.Any(x=>x.Kind=="Totem")))
        };
        Resume();
    }
    private void Resume()
    {
        if (running || claim!=0 || character.Queue==null) return;
        if (!fresh || services==null) { status="Wait for a fresh character scan."; return; }
        if (character.Queue.SoloRun && SoloPlan.InParty(progress.PartySize,services.Party.Length))
        { status="Leave your party before resuming Solo Completion."; return; }
        if (!progress.OnBlue && !Progression.IncludesJob(character.Queue.Mode))
        { Record("Switch to Blue Mage and resume."); return; }
        manualSet=null;
        scheduleAt=0;
        restoreUntil=nextDecision=scanAt=readinessAt=equipSince=0;
        clock=Environment.TickCount64;
        services.Nav.Reset();
        navigationPaused=false;
        lastSoloChange=clock;
        lastObservation=0;
        idleReported=false;
        totemWaiting=0;
        collectingTotem=0;
        fieldDeathAt=0;
        fieldReturnSent=false;
        soloPlanAt=0;
        running=true;
        workflowInterrupted=false;
        signals?.Emit(character.Queue.Seconds>0 ? SignalKind.Resumed : SignalKind.Started);
        Record($"Started · {character.Queue.Mode}. Checking readiness.");
    }
    private bool navigationPaused;
    private void NavigationControl(string command)
    {
        if (disposed) return;
        if (running && command is "pause" or "stop" or "cancel" or "failed")
        {
            EndRun(command=="pause" && services.Nav.Error.Length==0 ? "Paused." :
                "Navigation stopped. "+services.Nav.Status+" "+services.Nav.Error,false);
            navigationPaused=command=="pause";
        }
        else if (navigationPaused && command is "resume" or "retry") Resume();
    }
    // Hold the same navigation reservation across a delegated teleport,
    // quest or AutoDuty leg and its local approach. Guides yield both leases.
    private bool AcquireTravel()
    {
        if (!lease.TryAcquire()) return false;
        if (services.Nav.Reserve("Blue Mage")) return true;
        lease.Release();
        return false;
    }
    private void YieldTravel()
    {
        services.Nav.Stop();
        services.Nav.Release();
        lease.Release();
    }
    private void EndRun(string message,bool clear)
    {
        FinishReview("Stopped");
        if (running && !clear && message!="Paused." && !disposed)
            ReportFault(message,LiveLesson?.Spell.Number??0);
        workflowInterrupted=running && !clear && message!="Paused." && !disposed;
        if (running) signals?.Emit(workflowInterrupted ? SignalKind.UnexpectedStop :
            !clear ? SignalKind.Paused : message=="Stopped." ? SignalKind.Cancelled : SignalKind.ActivityCompleted);
        running=false;
        manualPlan=null;
        challenge=null;
        scheduleAt=0;
        claim=0;
        leveling=false;
        hunter?.StopLeveling();
        if (expedition!=null)
        {
            if (!expedition.Stop()) message+=" Check AutoDuty. Its stop could not be confirmed.";
            expedition=null;
            entry.Restore(owner);
        }
        StopDungeon();
        arena?.Stop();
        hunter?.Stop();
        bridge?.Stop();
        active=null;
        manualSet=null;
        YieldTravel();
        restoreUntil=character.Preferences.RestoreOriginal && character.Backup.Pending ? Environment.TickCount64+45000 : 0;
        if (clear) character.Queue=null;
        Record(message);
        scanAt=0;
    }

    private SpellSet Set(LoadoutMode mode,int stage)=>Objectives.Build(progress,character,mode,stage,Context);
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

    private bool ContinueAfterLesson(bool confirmed,bool wipe=false)
    {
        var p=services.Nav.Optimization;
        return HuntRules.ContinueAfterLesson(p.Enabled,p.ChainDestinations,confirmed && fresh,
            services.Condition[InCombat],services.Objects.LocalPlayer is not {IsCasting:false, IsDead:false} ||
            services.Condition.Any(Casting,Casting87,BetweenAreas,BetweenAreas51,BoundByDuty,BoundByDuty56,BoundByDuty95),wipe);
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
        if (q.SoloRun && fresh && SoloPlan.InParty(progress.PartySize,services.Party.Length))
        { EndRun("Party composition changed. Leave the party before resuming Solo Completion.",false); return; }
        if (expedition!=null) { TickExpedition(q,now); return; }
        if (leveling) { LevelTick(q,now); return; }
        if (manualPlan!=null)
        {
            GuideTick(q,now);
            return;
        }
        if (challenge!=null)
        {
            ChallengeTick(q,now);
            return;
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
            if (FieldRecovery(q,plan,now)) return;
            if (site.Kind=="Totem" && !fresh) return;
            HuntResult r=site.Kind=="Totem" ? TotemStep(plan,now) :
                hunter.Tick(plan.Spell,site,progress,character.Teleport,character.FareLimit,
                    q.Mode==RunMode.Selected && q.Targets.Contains(plan.Spell.Number) ? q.Targets : null);
            if (r.State==Activity.Running) { status=r.Message; return; }
            if (r.State==Activity.Paused) { EndRun(r.Message,false); return; }
            active=null;
            SaveLesson(plan,r.State==Activity.Learned?"Learned":r.State==Activity.Attempt?"Still missing":"Unavailable");
            if (site.World && r.State is Activity.Learned or Activity.Attempt)
            {
                if (hunter.CompanionMiss is {} second) q.Miss(second);
                if (hunter.CompanionLearned is {} other && progress.Learned.Contains(other) && q.Credit(other))
                    character.Acquired++;
            }
            if (r.State==Activity.Learned)
            {
                q.SkippedQuests.Clear();
                if (q.Credit(plan.Spell.Number)) character.Acquired++;
                if (site.World) character.Kills++;
                signals?.Emit(SignalKind.Milestone,plan.Spell.Number);
            }
            else if (r.State==Activity.Attempt)
            {
                character.Kills++;
                q.Miss(site.Id);
                signals?.Emit(SignalKind.Checkpoint,plan.Spell.Number);
                if (!character.Preferences.RepeatUntilLearned && q.Attempts[site.Id]>=character.Preferences.MaxAttempts) q.Problems[site.Id]="Attempt limit reached.";
            }
            else
            {
                character.Deferrals++;
                q.Reject(site.Id,r.Message,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),true);
                ReportFault(r.Message,plan.Spell.Number);
            }
            Record($"#{plan.Spell.Number} · {site.Location} · {r.Message}");
            nextDecision=ContinueAfterLesson(site.World && r.State==Activity.Learned &&
                progress.Learned.Contains(plan.Spell.Number)) ? now : now+1200;
            scanAt=0;
            return;
        }
        if (now<nextDecision) return;
        // A player may have entered the stage before starting or resuming.
        // Never swap action slots in the instance. ArenaRun verifies its ID first.
        if (JoinDungeon(q,now) || JoinStage(q,now)) return;
        if (services.Objects.LocalPlayer is not {IsDead:false} || services.Client.IsPvP ||
            services.Condition.Any(InCombat,BoundByDuty,BoundByDuty56,BoundByDuty95))
        { EndRun("Resume after leaving combat or the duty and returning to safety.",false); return; }
        var wait=Readiness();
        if (wait!=null || !AcquireTravel())
        {
            YieldTravel();
            if (readinessAt==0) readinessAt=now;
            status=wait??(services.Nav.Blocked ? services.Nav.Status : "Waiting for "+SentinelCore.SentinelActivityLease.CurrentOwner);
            bool waitingQueue=character.PrepareStages && character.AutomateStages &&
                (q.Mode==RunMode.Stages || q.ContinueStages) ||
                character.Preferences.RepeatDungeonsUntilLearned && character.Preferences.UseAutoDuty &&
                q.Attempts.Keys.Any(id=>DungeonTeachers.All.Any(t=>t.Automatic && t.SourceId==id));
            if (!waitingQueue && now-readinessAt>180000) EndRun("Readiness timed out. "+status,false);
            nextDecision=now+1000;
            return;
        }
        readinessAt=0;
        if (!progress.OnBlue && progress.Level>0) { ActivateJob(q,now); return; }
        Decide(q,now);
    }

    private void HandleQuest(WorkOrder q,uint id,HuntResult result,long now)
    {
        if (result.State==Activity.Running) { status=result.Message; return; }
        if (result.State==Activity.Paused) { EndRun(result.Message,false); return; }
        if (result.State==Activity.Learned) { q.Completed++; character.CompletedQuests++; q.SkippedQuests.Clear(); q.Problems.Remove($"Quest {id}"); }
        else { q.SkippedQuests.Add(id); q.Problems[$"Quest {id}"]=result.Message; character.Deferrals++; }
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
        if (Progression.IncludesJob(q.Mode) && progress.Level==0)
        {
            if (!TryQuest(q,quest,needs,now))
                EndRun(quest!=null && progress.QuestBlocks.TryGetValue(quest.Id,out string? reason) ? reason :
                    "Unlock Blue Mage on an eligible combat job. Check Questionable and the job quest requirements.",false);
            return;
        }
        if (q.Mode==RunMode.Leveling && progress.MaxLevel>0 && progress.Level>=progress.MaxLevel)
        { EndRun("Level cap verified.",true); return; }
        if (q.Mode==RunMode.Stages && (!progress.StagesAvailable || q.Targets.Any(n=>!progress.Stages.Any(x=>x.Id==n && x.Done.HasValue))))
        { EndRun("Cannot verify all requested stages. Refresh the Carnivale data and resume.",false); return; }
        Challenge? prepared=null;
        foreach (var goal in Objectives.Goals(q,character))
        {
            IEnumerable<int>? needed=null;
            if (goal==Goal.JobQuests)
            {
                if (TryQuest(q,quest,needs,now)) return;
                if (quest!=null) guided??=quest.Name+" · "+quest.Hint;
                continue;
            }
            if (goal==Goal.Prerequisites)
            {
                if (quest==null || !character.UseQuests || progress.QuestBlocks.ContainsKey(quest.Id) ||
                    progress.QuestLevels.GetValueOrDefault(quest.Id)>progress.Level) continue;
                if (quest.Id==68729 && TryQuest(q,quest,needs,now)) return;
                if (needs.Length==0 && q.Mode is RunMode.Quests or RunMode.Leveling)
                {
                    if (TryGate(q,quest,now,out var gateSpells)) return;
                    needed=gateSpells;
                }
                else needed=needs;
                if (!needed.Any()) continue;
            }
            if (goal==Goal.Level)
            {
                if (!Progression.NeedsLevels(progress,quest,q.Mode)) continue;
                // Recheck newly available job quests before committing to another XP pull.
                if (q.Mode==RunMode.Complete && TryQuest(q,quest,needs,now)) return;
            }
            if (goal==Goal.Log) continue;
            if (goal==Goal.Achievements)
            {
                var objective=progress.Achievements.FirstOrDefault(a=>a.Done!=true &&
                    (q.Mode==RunMode.Complete || q.Targets.Contains((int)a.Id)));
                if (objective!=null) guided??="Review achievement · "+objective.Name;
                if (objective==null) continue;
                var feats=progress.Achievements.Where(a=>a.Done==false && (q.Mode==RunMode.Complete || q.Targets.Contains((int)a.Id)))
                    .Select(a=>new Challenge(LoadoutMode.Achievement,AzureStages.Achievement(a.Id),a.Id)).Where(x=>x.Stage>0).ToArray();
                prepared??=feats.FirstOrDefault(ReadyToPrepare);
                needed=feats.SelectMany(f=>StageSet(f.Mode,f.Stage).Set.Missing).Distinct().ToArray();
            }
            if (goal is Goal.Stages or Goal.Weekly)
            {
                var list=goal==Goal.Weekly ? progress.Weekly : progress.Stages;
                var stages=list.Where(o=>o.Done==false && o.Id!=0 &&
                    (q.Mode==RunMode.Complete || q.Targets.Contains((int)o.Id))).ToArray();
                if (stages.Length==0)
                {
                    if (goal==Goal.Stages && progress.StagesAvailable)
                    { q.StageNotes.Clear(); q.ContinueStages=false; }
                    continue;
                }
                var mode=goal==Goal.Weekly ? LoadoutMode.Weekly : LoadoutMode.Carnivale;
                if (goal==Goal.Stages && character.PrepareStages && character.AutomateStages)
                {
                    var route=PlanStages(q,stages.Select(o=>(int)o.Id));
                    if (route.Next!=0)
                    {
                        q.ContinueStages=true;
                        StartChallenge(new(mode,route.Next,(uint)route.Next),now);
                        return;
                    }
                    if (route.Notes.Count>0)
                        guided=$"Stage {route.Notes.First().Key} · {route.Notes.First().Value}. See the queue for all deferred stages.";
                    needed=route.Needs;
                }
                else
                {
                    guided??=$"Review stage {stages[0].Id} and its required spells on the {Objectives.Label(goal)} page.";
                    prepared??=stages.Select(o=>new Challenge(mode,(int)o.Id,o.Id)).FirstOrDefault(ReadyToPrepare);
                    needed=stages.SelectMany(o=>StageSet(mode,(int)o.Id).Set.Missing).Distinct().ToArray();
                }
            }
            var lessons=Objectives.Plan(ctx,character,q,goal,needed);
            var plan=lessons.FirstOrDefault();
            if (plan==null)
            {
                if (q.Mode==RunMode.Quests && goal==Goal.Prerequisites && TryQuestDungeon(q,needs,now)) return;
                if (goal==Goal.Level) { StartLeveling(now); return; }
                if (goal==Goal.Stages) q.ContinueStages=false;
                continue;
            }
            if (plan.Pick.Source.Kind is "Dungeon" or "Trial" or "Raid")
            {
                StartExpedition(plan,now,lessons);
                return;
            }
            if (plan.Pick.Source.Kind=="Carnivale")
            {
                int n=plan.Pick.Source.Stage;
                StartChallenge(new(LoadoutMode.Carnivale,n,(uint)n,plan),now);
                return;
            }
            var fieldSet=plan.Pick.Source.World && character.AutoEquip ? Set(LoadoutMode.Farming,0) : null;
            var movement=services.Nav.Optimization;
            bool stay=HuntRules.KeepMount(movement.Enabled,movement.RemainMounted,plan.Pick.Source.World,
                fieldSet?.Ready==true,fieldSet!=null && progress.Equipped.SetEquals(fieldSet.Numbers),
                plan.Pick.Source.TerritoryId!=0 && services.Client.TerritoryType==plan.Pick.Source.TerritoryId);
            if (services.Condition[Mounted] && !stay && (character.AutoEquip || plan.Pick.Source.Kind=="Totem"))
            {
                if (services.Condition[InFlight]) { EndRun("Land and resume before changing spell sets or using items.",false); return; }
                var dismount=hunter.Dismount(now);
                if (dismount.State==Activity.Paused) EndRun(dismount.Message,false);
                else { status=dismount.Message; nextDecision=now+700; }
                return;
            }
            // TryEquip still verifies the live slots and the manual set backup.
            // It never sends a spell change while the character is mounted.
            if (fieldSet is {} loadout)
            {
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
        if (q.Mode==RunMode.Complete && character.UseQuests && quest!=null &&
            !progress.QuestBlocks.ContainsKey(quest.Id) && progress.QuestLevels.GetValueOrDefault(quest.Id)<=progress.Level &&
            TryQuestDungeon(q,needs,now)) return;
        if (prepared!=null && character.PrepareStages)
        {
            StartChallenge(prepared,now);
            return;
        }
        if (q.SoloRun || character.Preferences.RepeatUntilLearned && q.Mode is RunMode.Selected or RunMode.All or RunMode.World)
        {
            long utc=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            long retry=SoloPlan.NextRetry(q,progress,character.Preferences,utc);
            if (retry>utc)
            {
                YieldTravel();
                status=$"Rechecking deferred routes in {retry-utc}s. Other plugins can use movement.";
                nextDecision=now+Math.Min(15000,(retry-utc)*1000);
                return;
            }
        }
        if (q.SoloRun)
        {
            var missing=SoloPlan.Missing(progress,q);
            if (missing.Length==0) { EndRun("Solo objectives verified in the spellbook.",true); return; }
            var blocked=progress.LiveSpells.First(x=>x.Number==missing[0]);
            var reason=Planner.Rank(blocked,ctx,character.Preferences).FirstOrDefault(x=>SoloPlan.Accept(q.Mode,x.Source));
            EndRun($"No further automatic steps. {missing.Length} missing. See Solo Completion for prerequisites. " +
                $"#{blocked.Number} {blocked.Name} · {reason?.Reason ?? "No verified route"}.",false);
            return;
        }
        if (q.Mode is RunMode.Selected or RunMode.All or RunMode.World)
        {
            var pending=Objectives.Plan(ctx,character,q,q.Mode==RunMode.World?Goal.OpenWorld:Goal.RemainingSpells,null,false);
            if (pending.Length>0)
            {
                StartGuide(pending,now);
                return;
            }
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
