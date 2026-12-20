using static Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace SentinelAzure;

internal enum ArenaStep { Approach, Register, VerifyIdentity, Fight, Results, VerifyClear, Complete, Pause }

internal readonly record struct ArenaObservation(
    bool InArena, bool InDuty, bool Matches, bool AtAttendant, bool Pending, bool VerifiedClear, bool Result,
    bool Dead, bool Unsafe, bool Combat);

/// <summary>One fresh, explicitly started clear. A fight is never inferred from a map alone.</summary>
internal sealed class ArenaFlow
{
    private bool seen, result;
    private int stage;
    private long verifySince, returnedAt, started, insideAt;
    internal bool Seen=>seen;
    internal bool Result=>result;

    internal void Begin(int number,long now)
    {
        stage=number;
        started=now;
        seen=result=false;
        insideAt=verifySince=returnedAt=0;
    }

    internal (ArenaStep Step,string Reason) Next(ArenaObservation o,long now)
    {
        if (o.Unsafe) return (ArenaStep.Pause,"Stage controls unavailable. Check job, party and duty.");
        if (o.Dead) return (ArenaStep.Pause,"Defeated. Revive and resume the stage when ready.");
        if (o.InArena)
        {
            if (!o.Matches)
            {
                if (verifySince==0) verifySince=now;
                return now-verifySince>=15000
                    ? (ArenaStep.Pause,$"Cannot verify Stage {stage}. No combat or exit commands sent.")
                    : (ArenaStep.VerifyIdentity,"Verifying the active Masked Carnivale stage.");
            }
            verifySince=0;
            if (!seen) { seen=true; insideAt=now; }
            if (now-insideAt>=35*60000)
                return (ArenaStep.Pause,"Stage timed out. Review the duty before resuming.");
            result|=o.Result || o.VerifiedClear;
            return result ? (ArenaStep.Results,"Clear detected. Waiting for the results.")
                          : (ArenaStep.Fight,$"Stage {stage} confirmed.");
        }
        if (o.InDuty)
        {
            // BoundByDuty can be set briefly on either side of a zone change.
            if (verifySince==0) verifySince=now;
            return now-verifySince<15000
                ? (ArenaStep.VerifyIdentity,"Waiting for the instance transition.")
                : (ArenaStep.Pause,"A different duty is active. Check the selected stage.");
        }
        if (o.Combat && seen && result)
        {
            if (returnedAt==0) returnedAt=now;
            if (now-returnedAt<10000) return (ArenaStep.VerifyClear,"Waiting for combat flags to reset after leaving the arena.");
        }
        if (o.Combat) return (ArenaStep.Pause,"Resolve unexpected combat before continuing.");
        if (o.VerifiedClear) return (ArenaStep.Complete,$"Stage {stage} clear verified.");
        if (seen)
        {
            if (returnedAt==0) returnedAt=now;
            return now-returnedAt>=30000
                ? (ArenaStep.Pause,$"Stage {stage} was left without a confirmed clear. Resume to retry.")
                : (ArenaStep.VerifyClear,$"Checking Stage {stage} completion after leaving the arena.");
        }
        if (now-started>=600000) return (ArenaStep.Pause,"Carnivale entry timed out. Check the attendant and resume.");
        return o.AtAttendant || o.Pending ? (ArenaStep.Register,$"Registering for Stage {stage}.")
                                          : (ArenaStep.Approach,"Approaching the Celestium Attendant.");
    }

    internal static bool Requested(WorkOrder order,Character journal,Progress p,int stage) =>
        stage is >=1 and <=32 && journal.PrepareStages && journal.AutomateStages && p.Valid && p.OnBlue &&
        p.StagesAvailable && p.Stages.Any(o=>o.Id==stage && o.Done==false) &&
        (order.Mode==RunMode.Complete || order.Mode==RunMode.Stages && order.Targets.Contains(stage));
}

internal sealed class ArenaRun(Services s) : IDisposable
{
    private readonly StageIdentity identity=new(s);
    private readonly Approach approach=new(s);
    private readonly CarnivaleEntry registration=new(s);
    private readonly Bombs bombs=new(s);
    private readonly StageCombat combat=new(s);
    private int stage;
    private bool repeat;
    private PlannedSpell? lesson;
    private long identificationSince;
    private readonly CarnivaleExit exit=new(s);
    private readonly ArenaFlow flow=new();
    private bool near, cleared, armed;
    private long checkAt;
    private ulong owner;
    internal ArenaStep? Step {get; private set;}
    internal bool Active=>armed;
    internal int Act=>stage==11?bombs.ActNumber:combat.Act;

    internal int CurrentStage()
    {
        identificationSince=identificationSince==0?Environment.TickCount64:identificationSince;
        for (int n=1;n<=32;n++)
            if (identity.Matches(n)) return n;
        return Environment.TickCount64-identificationSince>=15000 ? -1 : 0;
    }

    internal void Begin(ulong id,int number,bool alreadyCleared,long now,PlannedSpell? spell=null)
    {
        Stop();
        owner=id;
        stage=number;
        repeat=alreadyCleared;
        lesson=spell;
        flow.Begin(number,now);
        armed=true;
    }

    internal void Completed(uint territory,uint duty)
    {
        if (armed && flow.Seen && territory==StageIdentity.Territory && duty!=0 &&
            s.Player.ContentId==owner && duty==identity.Duty(stage)) cleared=true;
    }

    internal HuntResult Tick(Progress p,Character character,Hunter hunter,long now)
    {
        if (!armed || owner==0 || owner!=s.Player.ContentId || !p.Valid || !character.AutomateStages || !character.PrepareStages)
            return new(Activity.Paused,"Stage automation interrupted. Review the current character and settings.");
        bool inArena=s.Client.TerritoryType==StageIdentity.Territory;
        bool inDuty=s.Condition.Any(BoundByDuty,BoundByDuty56,BoundByDuty95);
        bool matches=inArena && identity.Matches(stage);
        bool hasResult=matches && (cleared || exit.HasResult(stage));
        // For a repeat spell hunt a previously earned checkmark cannot end the run.
        bool verified=p.StagesAvailable && p.Cleared.Contains(stage) &&
            (!repeat || !inArena && flow.Seen && (cleared || flow.Result));
        bool unsafeState=!p.OnBlue || s.Player.ClassJob.RowId!=36 || s.Client.IsPvP || s.Party.Length>1 ||
            s.Party.IsAlliance || s.Condition.Any(LoggingOut,RolePlaying,Crafting,Gathering);
        var (step,message)=flow.Next(new(inArena,inDuty,matches,near,registration.Pending,verified,hasResult,
            s.Objects.LocalPlayer is not {IsDead:false},unsafeState,s.Condition[InCombat]),now);
        if (Step!=step)
        {
            if (Step==ArenaStep.Approach) approach.Stop();
            if (Step==ArenaStep.Fight) { bombs.Stop(); combat.Stop(); }
            if (step==ArenaStep.Fight) registration.Reset();
            Step=step;
            checkAt=0;
        }
        if (step is ArenaStep.Approach or ArenaStep.Register or ArenaStep.Fight && now>=checkAt)
        {
            checkAt=now+500;
            try
            {
                if (hunter.ControllerConflict() is {} reason) return new(Activity.Paused,reason);
            }
            catch (Exception e)
            {
                s.Log.Warning(e,"Cannot verify combat provider state for the Carnivale.");
                return new(Activity.Paused,"Cannot verify the active combat controller. Check Plugins before resuming.");
            }
        }
        switch (step)
        {
            case ArenaStep.Approach:
                var travel=approach.Tick(p,character.Teleport,character.FareLimit,now);
                if (travel.State!=Activity.Learned) return travel;
                near=true;
                return new(Activity.Running,"At the Celestium Attendant. Checking registration.");
            case ArenaStep.Register:
                var entry=registration.Tick(stage,now);
                if (entry.State!=Activity.Unavailable) return entry;
                near=false;
                return new(Activity.Running,entry.Message);
            case ArenaStep.Fight:
                if (s.Condition.Any(OccupiedInCutSceneEvent,WatchingCutscene,WatchingCutscene78))
                    return new(Activity.Running,"Waiting for the stage introduction.");
                if (!StageRoute.Compatible(p,character,stage))
                    return new(Activity.Paused,$"Stage {stage} · Required spells changed. Check the active set and resume.");
                return stage==11 ? bombs.Tick(p,now) : combat.Tick(stage,p,now,lesson);
            case ArenaStep.Results:
                var leave=exit.Tick(stage,now);
                return leave.State==Activity.Learned ? new(Activity.Running,"Waiting for the duty exit.") : leave;
            case ArenaStep.Pause: return new(Activity.Paused,message);
            case ArenaStep.Complete: return new(Activity.Learned,message);
            default: return new(Activity.Running,message);
        }
    }

    internal void Stop()
    {
        armed=near=cleared=repeat=false;
        identificationSince=0;
        lesson=null;
        stage=0;
        combat.Stop();
        Step=null;
        owner=0;
        checkAt=0;
        registration.Reset();
        exit.Reset();
        bombs.Stop();
        approach.Stop();
    }

    public void Dispose()
    {
        Stop();
        bombs.Dispose();
        combat.Dispose();
        approach.Dispose();
    }
}
