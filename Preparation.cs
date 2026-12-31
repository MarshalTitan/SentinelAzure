using static Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace SentinelAzure;

internal sealed partial class Feature
{
    private sealed record Challenge(LoadoutMode Mode,int Stage,uint ObjectiveId,PlannedSpell? Hunt=null);
    private readonly ArenaRun arena=null!;
    private void OnArenaCompleted(Dalamud.Game.DutyState.IDutyStateEventArgs args) =>
        arena.Completed(args.TerritoryType.RowId,args.ContentFinderCondition.RowId);

    private bool AutomaticStage(int stage,LoadoutMode mode) =>
        stage is >=1 and <=32 && mode==LoadoutMode.Carnivale && character.PrepareStages && character.AutomateStages;

    private void StartArena(Challenge target,long now)
    {
        hunter.Stop();
        if (!services.Nav.Reserve("Masked Carnivale")) { EndRun("Unable to reserve stage navigation.",false); return; }
        stageFocus=target.Stage;
        if (target.Hunt==null && services.Client.TerritoryType==StageIdentity.Territory && character.Queue is {} q)
            ArenaFlow.Adopt(q,target.Stage);
        adopted=services.Client.TerritoryType==StageIdentity.Territory;
        challenge=target;
        scanAt=equipSince=0;
        arena.Begin(owner,target.Stage,progress.Cleared.Contains(target.Stage),now,target.Hunt);
        Record($"Stage {target.Stage} · Checking the Celestium or active duty.");
    }
    private Challenge? challenge;
    private bool entered;
    private long enteredAt,exitedAt,travelAt;
    private int claim,delay=15;
    private long scheduleAt,claimSince;
    private DateTime scheduledWeek;
    private PlannedSpell? manualPlan;
    private int[] sameStop=[];
    private long guideAt,guideDoneAt;

    private void StartGuide(PlannedSpell[] route,long now)
    {
        if (TryDungeonGuide(route,now)) return;
        manualPlan=route[0];
        sameStop=route.Where(s=>s.Pick.Stop==manualPlan.Pick.Stop).Select(s=>s.Spell.Number).ToArray();
        guideAt=now;
        guideDoneAt=0;
        YieldTravel();
        Record($"Manual step · {manualPlan.Pick.Source.Location}. Learn {SpellNames(sameStop)}. Azure rechecks your spellbook before continuing.");
    }

    private void GuideTick(WorkOrder q,long now)
    {
        if (!progress.OnBlue || services.Client.IsPvP || services.Objects.LocalPlayer is not {IsDead:false})
        { EndRun("Manual step interrupted. Check your character and resume.",false); return; }
        var learned=sameStop.Where(progress.Learned.Contains).ToArray();
        if (learned.Length>0)
        {
            q.SkippedQuests.Clear();
            sameStop=sameStop.Except(learned).ToArray();
            character.Acquired+=learned.Length;
            q.Completed+=learned.Length;
            Record($"Spellbook verified {SpellNames(learned)}.");
            guideDoneAt=now;
        }
        var s=manualPlan!.Pick.Source;
        bool instance=s.DutyId!=0 || s.Kind=="Carnivale";
        if (now-guideAt>(instance?3600000:600000))
        { EndRun("Manual step timed out. Check progress and resume.",false); return; }
        if (DungeonTick(q,now)) return;
        if (services.Condition.Any(InCombat,BoundByDuty,BoundByDuty56,BoundByDuty95,OccupiedInEvent,OccupiedInQuestEvent,
            WatchingCutscene,Occupied,Casting,TradeOpen)) return;
        if (guideDoneAt==0)
        {
            // The player can arrive at a manual stop or acquire a missing
            // totem while the guide is open. Re-evaluate on a new scan.
            if (now<nextDecision || !s.World && s.Kind!="Totem") return;
            nextDecision=now+2400;
            var target=new WorkOrder { Mode=RunMode.Selected, Targets=sameStop };
            var ready=Objectives.Plan(Context,character,target,Goal.RemainingSpells)
                .Any(item=>q.Mode!=RunMode.World || item.Pick.Source.World);
            if (!ready) return;
        }
        else if (now-guideDoneAt<3000) return;
        StopDungeon();
        manualPlan=null;
        scanAt=0;
        nextDecision=now+1200;
    }

    private bool ReadyToPrepare(Challenge c) => StageRoute.Eligible(progress,c.Stage) &&
        AzureStages.Find(c.Stage)!=null && StageSet(c.Mode,c.Stage).Set.Ready;

    private void StartChallenge(Challenge target,long now)
    {
        bool automatic=AutomaticStage(target.Stage,target.Mode);
        if (services.Condition[Mounted])
        {
            if (automatic && !services.Condition[InFlight])
            {
                var result=hunter.Dismount(now);
                if (result.State==Activity.Paused) EndRun(result.Message,false);
                else { status=result.Message; nextDecision=now+700; }
                return;
            }
            EndRun("Dismount to prepare the next stage, then resume.",false);
            return;
        }
        var set=StageSet(target.Mode,target.Stage).Set;
        if (automatic && services.Gui.GetAddonByName("AOZContentBriefing").IsVisible)
        {
            if (progress.Equipped.SetEquals(set.Numbers)) { StartArena(target,now); return; }
            // The client may reopen its briefing after a wipe or during
            // a cooldown. Only close the verified idle attendant window.
            equipSince=0;
            status=CarnivaleEntry.CloseBriefing(services)?"Closing the briefing to change spells.":
                "Waiting for the idle Carnivale briefing before changing spells.";
            nextDecision=now+1500;
            return;
        }
        if (!reader.TryEquip(set.Numbers,out var message))
        {
            if (ArenaReturn.LoadoutTimedOut(automatic,reader.SpellSwapWaiting,now,ref equipSince))
                EndRun("Stage loadout timed out. "+message,false);
            else { status=message; nextDecision=now+1000; }
            return;
        }
        if (automatic) { StartArena(target,now); return; }
        challenge=target;
        stageFocus=target.Stage;
        entered=false;
        equipSince=travelAt=exitedAt=0;
        enteredAt=now;
        scanAt=0;
        Record($"Prepared {target.Mode} · stage {target.Stage}. Enter and fight manually.");
    }

    private void ChallengeTick(WorkOrder order,long now)
    {
        if (challenge is not {} target) return;
        if (arena.Active)
        {
            if (!lease.IsHeld) { EndRun("Another Sentinel activity took control. Resume when ready.",false); return; }
            var prior=arena.Step;
            int previousAct=arena.Act;
            var r=arena.Tick(progress,character,hunter,now);
            if (review==null && arena.Step==ArenaStep.Fight) reviewTick=now;
            RecordFrame(target.Stage,now);
            if (r.State==Activity.Attempt) FinishReview("Incomplete");
            if (r.State==Activity.Learned && arena.Step==ArenaStep.Complete) FinishReview("Clear");
            if (r.State==Activity.Running)
            {
                if (prior!=arena.Step || arena.Act!=previousAct) Record(r.Message);
                else status=r.Message;
                return;
            }
            if (r.State==Activity.Attempt && arena.Step==ArenaStep.Retry)
            {
                // Re-enter through the normal readiness and equipment checks.
                // A defeat is not a failed learning roll. Never spend a source
                // attempt, skip a stage, or manufacture a clear here.
                arena.Stop();
                challenge=null;
                if (target.Hunt is {} retry) SaveLesson(retry,progress.Learned.Contains(retry.Spell.Number)?"Learned":"Stage incomplete");
                if (target.Hunt is {} missing && progress.Learned.Contains(missing.Spell.Number))
                {
                    order.SkippedQuests.Clear();
                    if (order.Credit(missing.Spell.Number)) character.Acquired++;
                    Record($"#{missing.Spell.Number} {missing.Spell.Name} verified. Stage {target.Stage} remains uncleared.");
                }
                else if (target.Hunt is {} failed)
                {
                    if (!character.Preferences.DeathRecovery || !character.Preferences.AutomaticRetry)
                    { EndRun("Carnivale attempt ended. Automatic recovery is off.",false); return; }
                    order.Reject(failed.Pick.Source.Id,r.Message,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),true);
                    ReportFault("Stage defeat · "+r.Message,failed.Spell.Number);
                    Record(r.Message);
                }
                else Record(r.Message);
                scanAt=equipSince=0;
                nextDecision=now+1500;
                return;
            }
            if (r.State!=Activity.Learned || arena.Step!=ArenaStep.Complete)
            { EndRun(r.Message,false); return; }
            bool witnessed=arena.LessonObserved;
            arena.Stop();
            order.SkippedQuests.Clear();
            order.StageNotes.Remove(target.Stage);
            if (target.Hunt is {} hunt)
            {
                int n=hunt.Spell.Number;
                SaveLesson(hunt,progress.Learned.Contains(n)?"Learned":"Stage cleared · still missing");
                if (progress.Learned.Contains(n))
                {
                    if (order.Credit(n)) character.Acquired++;
                    Record($"Stage {target.Stage} cleared · #{n} {hunt.Spell.Name} verified.");
                }
                else
                {
                    string id=hunt.Pick.Source.Id;
                    if (witnessed)
                    {
                        order.Miss(id);
                        if (!character.Preferences.RepeatUntilLearned && order.Attempts[id]>=character.Preferences.MaxAttempts)
                            order.Problems[id]="Attempt limit reached.";
                        Record($"Stage {target.Stage} cleared · #{n} still missing. Rechecking sources.");
                    }
                    else
                    {
                        string reason=$"Stage {target.Stage} cleared without a confirmed teaching action for #{n}.";
                        order.Reject(id,reason,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),true);
                        ReportFault(reason,n);
                        Record(reason);
                    }
                }
            }
            else
            {
                order.Completed++;
                Record($"Verified Stage {target.Stage}. Checking the next objective.");
            }
            challenge=null;
            nextDecision=now+2400;
            scanAt=0;
            return;
        }
        if (!progress.OnBlue || services.Client.IsPvP || services.Objects.LocalPlayer is not {IsDead:false})
        { EndRun("Stage interrupted. Check your character before resuming.",false); return; }
        if (services.Condition.Any(BoundByDuty,BoundByDuty56,BoundByDuty95))
        {
            if (!entered) { entered=true; enteredAt=now; }
            status=$"Stage {target.Stage} · player controls the fight. Check the act guide.";
            if (now-enteredAt>35*60000) EndRun("Duty time limit reached. Check the result and resume.",false);
            return;
        }
        if (services.Condition[InCombat])
        { EndRun("Unexpected combat while preparing the stage.",false); return; }

        var items=target.Mode switch
        {
            LoadoutMode.Weekly=>progress.Weekly, LoadoutMode.Achievement=>progress.Achievements,
            _=>progress.Stages
        };
        if (items.Any(x=>x.Id==target.ObjectiveId && x.Done==true))
        {
            order.Completed++;
            Record($"Verified {target.Mode} objective for stage {target.Stage}.");
            challenge=null;
            nextDecision=now+2400;
            scanAt=0;
            return;
        }
        if (entered)
        {
            if (exitedAt==0) exitedAt=now;
            status=target.Mode switch
            {
                LoadoutMode.Weekly=>"Reopen the weekly briefing to confirm reward credit.",
                LoadoutMode.Achievement=>"Open Achievements to check the award.",
                _=>"Waiting for the stage clear flag."
            };
            if (now-exitedAt>90000) EndRun("Clear unconfirmed. "+status+" Resume to retry.",false);
            return;
        }
        if (now-enteredAt>600000) { EndRun("Stage entry timed out. Resume at the Celestium.",false); return; }
        if (travelAt>0 && progress.Territory is not (130 or 131))
        {
            if (now-travelAt>90000) EndRun("Ul'dah arrival unconfirmed. Check travel before resuming.",false);
            return;
        }
        if (travelAt==0 && character.ReturnToCity && character.Teleport && progress.Territory is not (130 or 131))
        {
            travelAt=-1;
            try
            {
                var city=services.Aetherytes.FirstOrDefault(x=>x.TerritoryId==130 && x.SubIndex==0 &&
                    !x.IsApartment && !x.IsSharedHouse && x.Ward==0 && x.Plot==0 && x.GilCost<=character.FareLimit);
                if (city!=null && providers.Any(x=>x.Enabled && x.Name=="Lifestream") &&
                    !services.Condition.Any(Occupied,Mounted,Casting,OccupiedInEvent,OccupiedInQuestEvent,WatchingCutscene) &&
                    !services.Pi.GetIpcSubscriber<bool>("Lifestream.IsBusy").InvokeFunc() &&
                    services.Pi.GetIpcSubscriber<uint,byte,bool>("Lifestream.Teleport").InvokeFunc(city.AetheryteId,0))
                {
                    travelAt=now;
                    Record($"Returning to Ul'dah · {city.GilCost} gil.");
                    return;
                }
            }
            catch (Exception) { EndRun("Travel unavailable. Resume once you reach Ul'dah.",false); return; }
        }
        status=$"Enter stage {target.Stage} at the Celestium in Ul'dah, Steps of Thal. Fight manually.";
    }

    private int SchedulerWindow()
    {
        try
        {
            if (providers.Any(p=>p.Name=="Sentinel Scheduler" && p.Enabled))
                return services.Pi.GetIpcSubscriber<int>("Sentinel.SentinelScheduler.Window.v1").InvokeFunc();
        }
        catch (Exception) { }
        return -1;
    }

    // A timed request belongs to this character and session only. Never start
    // a moving queue solely because the user has logged back in.
    private void Scheduled(long now)
    {
        if (scheduleAt==0 || now<scheduleAt) return;
        scheduleAt=0;
        int window=SchedulerWindow();
        var targets=progress.Weekly.Where(o=>o.Done==false).Select(o=>(int)o.Id).ToArray();
        if (!WindowAvailable(window) || !progress.OnBlue || targets.Length==0 ||
            scheduledWeek!=GameReader.Reset(DateTime.UtcNow) || character.Queue!=null || restoreUntil!=0 ||
            services.Objects.LocalPlayer is not {IsDead:false} || services.Client.IsPvP ||
            services.Condition.Any(InCombat,BoundByDuty,Occupied,OccupiedInEvent,Casting,Mounted,WatchingCutscene))
        { Record("Scheduled preparation skipped. Check availability, Scheduler and weekly objectives."); return; }
        Start(RunMode.Weekly,targets);
    }

    internal static bool WindowAvailable(int minutes)=>minutes==-1 || minutes>=15;

    private void ClaimTick(long now)
    {
        if (now-claimSince>20000 || !lease.TryAcquire())
        {
            claim=0;
            lease.Release();
            Record("Totem request interrupted. Check your bag and the NPC before retrying.");
            return;
        }
        var result=reader.Claim(claim);
        if (result.State==Activity.Running) { status=result.Message; return; }
        claim=0;
        lease.Release();
        Record(result.Message);
        scanAt=0;
    }
}
