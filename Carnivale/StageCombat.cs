using System.Numerics;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;
using static SentinelAzure.StageCombatRules;

namespace SentinelAzure;

// ArenaRun owns stage identity, duty entry, clear confirmation and exit.
// An empty object table is an intermission, never proof of a clear.
internal sealed unsafe partial class StageCombat(Services s) : IDisposable
{
    internal int Act {get;private set;}
    internal int Rejections,Cancellations,UrgentResponses;
    internal string LastDefense="";
    internal bool Holding;
    private bool defending;
    internal void ResetReview() { Rejections=Cancellations=UrgentResponses=0; Holding=defending=false; LastDefense=""; }
    private int active;
    private long started,actAt,gapAt,damageAt,nextCommand,lastRequest,cancelAt;
    private uint requested;
    private int requestedNumber;
    private readonly Dictionary<ulong,uint> health=[];
    private readonly Dictionary<int,long> lastUse=[];
    private readonly Dictionary<int,long> rejected=[];
    private readonly StageEngage engage=new();
    private readonly StageMotion motion=new();
    private readonly StageDefense defense=new();

    public void Dispose()=>Stop();
    internal void Stop()
    {
        try { Halt(); }
        catch (Exception ex) { s.Log.Warning(ex,"Check navigation after stopping arena movement."); }
        active=Act=0;
        started=actAt=gapAt=damageAt=nextCommand=lastRequest=cancelAt=0;
        requested=0;
        requestedNumber=0;
        health.Clear();
        lastUse.Clear();
        rejected.Clear();
        engage.Reset();
        motion.Reset();
        defense.Reset();
        lessonWatch.Reset();
    }

    private static HuntResult Pause(string why)=>new(Activity.Paused,why);
    private HuntResult Running(string why)=>new(Activity.Running,Act==0?why:$"Act {Act} · {why}");

    internal HuntResult Tick(int stage,Progress p,long now,PlannedSpell? lesson=null)
    {
        Holding=false;
        HuntResult result;
        try { result=Update(stage,p,now,lesson); }
        catch (Exception e)
        {
            s.Log.Warning(e,"Could not verify Stage {Stage} combat or movement.",stage);
            result=Pause("Check arena controls and navigation before resuming.");
        }
        if (result.State!=Activity.Running) Stop();
        return result;
    }

    private HuntResult Update(int stage,Progress p,long now,PlannedSpell? lesson)
    {
        if (stage is <1 or 11 or >32 || active!=0 && active!=stage)
            return Pause("The active Carnivale encounter changed.");
        if (active==0) { active=stage; started=now; }
        if (now-started>35*60000) return Pause("Stage time limit reached.");
        if (s.Condition.Any(BetweenAreas,BetweenAreas51,WatchingCutscene,WatchingCutscene78,OccupiedInCutSceneEvent))
        {
            engage.Reset();
            motion.Reset();
            defense.Reset();
            Halt();
            return Running("Waiting for the arena to load.");
        }
        if (!p.Valid || !p.OnBlue || s.Client.TerritoryType!=796 || !s.Client.IsLoggedIn ||
            s.Client.IsPvP || s.Player.ClassJob.RowId!=36 || s.Condition[DutyRecorderPlayback] ||
            !s.Condition.Any(BoundByDuty,BoundByDuty56,BoundByDuty95) ||
            s.Objects.LocalPlayer is not { Address:not 0,IsDead:false,CurrentHp:>0 } player)
            return Pause("The active arena or player could not be verified.");
        Vector2 here=new(player.Position.X,player.Position.Z);
        if (!InArena(here)) return Pause("Unexpected position outside the arena.");
        var am=ActionManager.Instance();
        var ui=UIState.Instance();
        if (am==null || ui==null) return Pause("Game controls unavailable.");
        if (requested!=0 && now-lastRequest>1100 && (!player.IsCasting || player.CastActionId!=requested))
            requested=0;
        var enemies=Enemies(now);
        int phase=Identify(stage,Act,enemies.Where(e=>e.Targetable || e.Cast!=0).Select(e=>e.BaseId));
        if (phase==0) phase=Identify(stage,Act,enemies.Where(e=>e.CurrentHp>0).Select(e=>e.BaseId));
        if (phase==0 && Act>0 && s.Condition[InCombat] && enemies.Any(e=>e.Targetable || e.Cast!=0))
            phase=Act;
        if (phase==0 || !enemies.Any(e=>e.Targetable || e.Cast!=0 || e.CurrentHp>0 && e.BaseId!=0x233C))
        {
            engage.Reset();
            motion.Reset();
            defense.Reset();
            Halt();
            Holding=true;
            if (gapAt==0) gapAt=now;
            return now-gapAt>55000 ? Pause("No verified encounter wave. Check the duty result.") :
                Running("Waiting for the next act or a verified clear.");
        }
        gapAt=0;
        if (phase!=Act)
        {
            engage.Reset();
            motion.Reset();
            defense.Reset();
            Halt();
            Act=phase;
            actAt=damageAt=now;
            lastRequest=nextCommand=cancelAt=0;
            requested=0;
            requestedNumber=0;
            lastUse.Clear();
            rejected.Clear();
            health.Clear();
        }
        // Both player and automated hits count. A successful local action
        // request, repeated casts by the boss or movement alone do not.
        foreach (var e in enemies)
        {
            if (!e.Targetable && e.CurrentHp==0) continue;
            if (health.TryGetValue(e.Id,out var old) && e.CurrentHp<old) damageAt=now;
            health[e.Id]=e.CurrentHp;
        }
        if (now-damageAt>75000) return Pause("No enemy HP loss for 75 seconds. Check the current mechanic and spell set.");
        var battle=new Battle
        {
            Stage=stage,Act=Act,Now=now,Elapsed=now-actAt,Pos=here,PlayerId=player.GameObjectId,
            Hp=Percent(player.CurrentHp,player.MaxHp),Mp=(int)player.CurrentMp,InCombat=s.Condition[InCombat],
            Enemies=enemies,Status=Statuses(player),LastUse=lastUse
        };
        foreach (var (number,id) in p.ActionIds)
        {
            if (id==0 || !am->BlueMageActions.Contains(id)) continue;
            battle.Equipped.Add(number);
            if (now>=rejected.GetValueOrDefault(number) && !am->IsRecastTimerActive(ActionType.Action,id))
                battle.Ready.Add(number);
        }
        if (battle.Equipped.Count==0) return Pause("No verified Blue Magic actions are equipped.");
        if (ui->WeaponState.AutoAttackState.Get() && !ui->WeaponState.AutoAttackState.Set(false))
            return Pause("Unable to suppress auto-attacks during arena mechanics.");
        bool still=motion.Sample(player.Position,now,route!=null || s.Condition.Any(BeingMoved,Jumping,Jumping61));
        bool committed=defense.Committed(player.IsCasting || s.Condition.Any(Casting,Casting87),am->ActionQueued,now);
        var command=MustHold(battle)?Intent.Wait("Holding still for Pyretic or Mimic."):Tactics.Decide(battle);
        if (lesson!=null && !p.Learned.Contains(lesson.Spell.Number))
            command=lessonWatch.Protect(battle,lesson,command,player);
        else command=Burst.Choose(battle,command);
        if (command.Kind==Play.Pause) return Pause(command.Reason);
        if (requestedNumber==29 && requested!=0 && committed)
        {
            engage.Reset();
            Halt();
            return Running("Holding still for Diamondback.");
        }
        // Resolve engagement before the general halt-on-cast rule. Otherwise
        // the next tick stops the route issued by a failed range check.
        if (committed) engage.Reset();
        command=engage.Continue(battle,command,engage.Moving && route!=null && Nav ? Remaining() : null);
        command=defense.Resolve(battle,command);
        if (command.Kind==Play.Pause) return Pause(command.Reason);
        bool urgent=StageDefense.Urgent(battle,command,requested==0?0:requestedNumber);
        Holding=command.Kind==Play.Wait;
        if (urgent && !defending)
        {
            UrgentResponses++;
            LastDefense=command.Reason;
        }
        defending=urgent;
        if (command.Kind!=Play.Move || committed && !urgent) Halt();
        if (committed && !urgent)
            return Running(requested==0?"Waiting for the current cast.":$"Finishing spell #{requestedNumber} before moving.");
        if (urgent && (committed || Cancel(battle,command.Kind)))
        {
            CancelOwnCast(player,ui,now);
            if (s.Targets.Target is {} t && enemies.Any(e=>e.Id==t.GameObjectId)) s.Targets.Target=null;
        }
        if (command.Kind==Play.Wait) return Running(command.Reason);
        if (ExternalRoute()) return Pause("Another controller has an active MappingTheRealm route.");
        if (command.Kind==Play.Face)
        {
            if (command.Point is not {} aim || !Face(am,player,aim)) return Pause("Missing or invalid gaze direction.");
            return Running(command.Reason);
        }
        if (command.Kind==Play.Move)
        {
            if (command.Point is not {} point || !InArena(point)) return Pause("Unsafe movement destination.");
            return Walk(player.Position,point,command.Reason,now);
        }
        if (command.Kind!=Play.Cast || committed ||
            am->AnimationLock>0 || now<nextCommand) return Running("Waiting for the current action to resolve.");
        return Cast(command,battle,player,p,am,now,still);
    }

    private void CancelOwnCast(IPlayerCharacter player,UIState* ui,long now)
    {
        if (requested==0 || requestedNumber==29 || now-lastRequest>12000 || now<cancelAt ||
            !player.IsCasting || player.CastActionId!=requested) return;
        ui->Hotbar.CancelCast();
        Cancellations++;
        cancelAt=now+900;
        lastUse.Remove(requestedNumber);
        rejected[requestedNumber]=now+1250;
        requested=0;
    }
}
