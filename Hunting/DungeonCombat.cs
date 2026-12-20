using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using NativeActor=FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara;
using NativeCharacter=FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using NativeObject=FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using ActionRow=Lumina.Excel.Sheets.Action;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;
using static SentinelAzure.DungeonCombat;

namespace SentinelAzure;

// The dungeon driver owns routing, party checks and lesson handoff. This
// controller only clears ordinary hostiles in casting range. Even if a teacher
// spawns during a cast, the selected attack cannot splash onto it.
internal sealed unsafe class DungeonCombat(Services s) : IDisposable
{
    internal readonly record struct Candidate(ulong Id,float Distance,uint Hp,bool Protected,
        bool Aggro,bool Claimed,bool Interruptible);

    internal readonly record struct Hazard(int Shape,Vector2 Origin,float Rotation,float Radius,
        float Width,float Left);

    private ulong target,owner,castTarget;
    private uint previousHp,territory,casting;
    private long started,damageAt,nextAction,requestedAt;
    private readonly DungeonEvasion evasion=new(s);
    private readonly StageMotion motion=new();
    private readonly Dictionary<int,long> retry=[];
    internal bool Active=>target!=0;
    internal ulong ApproachId {get;private set;}

    internal static ulong Select(IEnumerable<Candidate> candidates,bool inCombat,bool allowPull,
        ulong preferredId,ulong current) =>
        candidates.Where(c=>c.Id is not (0 or 0xE0000000) && !c.Protected && c.Hp>0 &&
                c.Distance is >=0 and <=24.7f &&
                (c.Aggro || !inCombat && allowPull && !c.Claimed && (c.Distance<=22 || c.Id==preferredId) &&
                    (preferredId==0 || c.Id==preferredId)))
            .OrderByDescending(c=>c.Aggro).ThenByDescending(c=>c.Interruptible)
            .ThenByDescending(c=>c.Id==current).ThenBy(c=>c.Aggro?c.Hp:0)
            .ThenBy(c=>c.Distance).ThenBy(c=>c.Id).Select(c=>c.Id).FirstOrDefault();

    // 565 can occur solely because the caster is facing away. WrathCombo's
    // range check accepts it, then lets the game's auto-facing resolve it.
    internal static bool MayFace(uint status)=>status is 0 or 565;
    internal static bool Approach(Candidate c,ulong preferredId,bool combat,bool allowPull,uint line) =>
        allowPull && !combat && preferredId!=0 && c.Id==preferredId && !c.Protected && !c.Claimed &&
        !c.Aggro && c.Hp>0 && c.Distance is >=0 and <=32 && (c.Distance>24.7f || !MayFace(line));
    internal static bool Pending(uint sent,ulong intended,long elapsed,bool combat,uint active,ulong actual) =>
        sent!=0 && elapsed is >=0 and <6500 && (active==sent && (intended==0 || intended==actual) ||
            !combat && intended!=0 && elapsed<3000);

    // Keep the actual game action IDs paired with their spellbook numbers.
    // No area damage, ground damage, damage shields, lingering effects or
    // self-sacrifice actions are valid substitutes for a single-target attack.
    internal static uint ActionId(int spell)=>spell switch
    {
        1=>11385, 17=>11395, 20=>11411, 24=>11423, 55=>18300, 63=>18308,
        90=>23275, 100=>23285,
        12=>11393, 13=>11406, 30=>11417, 58=>18303, 73=>18318, 91=>23276, 108=>34566,
        _=>0
    };
    internal static bool Single(int spell)=>spell is 1 or 17 or 20 or 24 or 55 or 63 or 90 or 100;

    internal static int Pick(ISet<int> usable,int hp,uint mp,bool instinct,bool guard,
        bool interruptible,bool durable,bool boosted)
    {
        if (hp<=0) return 0;
        if (interruptible && usable.Contains(24)) return 24;
        if (hp<=65)
        {
            if (mp>=200 && usable.Contains(58)) return 58;
            if (mp>=1500 && usable.Contains(13)) return 13;
            if (usable.Contains(108)) return 108;
            if (usable.Contains(73)) return 73;
        }
        if (!instinct && usable.Contains(91)) return 91;
        if (!guard && usable.Contains(30)) return 30;
        if (mp<1400 && usable.Contains(17)) return 17;
        if (durable && usable.Contains(20)) return 20;
        if (durable && usable.Contains(100) && !boosted && usable.Contains(12)) return 12;
        foreach (int n in new[]{100,90,63,1,55,17})
            if (usable.Contains(n)) return n;
        return 0;
    }

    public void Dispose()=>Stop();
    internal void Stop()
    {
        motion.Reset();
        try { evasion.Halt(); }
        catch (Exception e) { s.Log.Warning(e,"Could not verify the end of dungeon evasion."); }
        ApproachId=owner=target=castTarget=0;
        previousHp=territory=casting=0;
        started=damageAt=nextAction=requestedAt=0;
        retry.Clear();
    }

    private static HuntResult Wait(string message)=>new(Activity.Running,message);
    private static HuntResult Pause(string message)=>new(Activity.Paused,message);
    private static HuntResult Clear()=>new(Activity.Unavailable,"No eligible dungeon target in casting range.");

    internal HuntResult Tick(Progress p,long now,Func<IBattleNpc,bool> protectedMob,bool allowPull,
        ulong preferredId,DutyNavigation navigation)
    {
        HuntResult result;
        ApproachId=0;
        try
        {
            result=Update(p,now,protectedMob,allowPull,preferredId,navigation);
        }
        catch (Exception ex)
        {
            s.Log.Warning(ex,"Dungeon combat stopped after a failed target, action or navigation check.");
            result=Pause("Check the dungeon encounter and movement before resuming.");
        }
        if (result.State!=Activity.Running)
        {
            ulong approach=result.State==Activity.Unavailable?ApproachId:0;
            Stop();
            ApproachId=approach;
        }
        return result;
    }

    private static bool Live(IBattleNpc npc)=>npc.Address!=0 && !npc.IsDead && npc.CurrentHp>0 &&
        npc.IsTargetable && npc.GameObjectId is not (0 or 0xE0000000) &&
        npc.BattleNpcKind==BattleNpcSubKind.Combatant && !npc.StatusFlags.HasFlag(StatusFlags.Friend) &&
        ActionManager.ClassifyTarget((NativeCharacter*)npc.Address)==ActionManager.TargetCategory.Enemy;

    private HuntResult Update(Progress p,long now,Func<IBattleNpc,bool> protectedMob,bool allowPull,
        ulong preferredId,DutyNavigation navigation)
    {
        if (!p.Valid || !p.OnBlue || !s.Framework.IsInFrameworkUpdateThread ||
            !s.Client.IsLoggedIn || !s.Player.IsLoaded || s.Player.ContentId==0 || s.Player.ClassJob.RowId!=36 ||
            s.Client.IsPvP || s.Condition.Any(LoggingOut,DutyRecorderPlayback) ||
            !s.Condition.Any(BoundByDuty,BoundByDuty56,BoundByDuty95) ||
            s.Objects.LocalPlayer is not { Address:not 0,IsDead:false,CurrentHp:>0 } player ||
            Active && (owner!=s.Player.ContentId || territory!=s.Client.TerritoryType))
            return Pause("Dungeon combat requires a living Blue Mage in the same duty.");
        if (!s.Duty.IsDutyStarted || s.Condition.Any(BetweenAreas,BetweenAreas51,Occupied,OccupiedInEvent,
            WatchingCutscene,WatchingCutscene78,OccupiedInCutSceneEvent,OccupiedInQuestEvent))
        {
            return Clear();
        }
        var am=ActionManager.Instance();
        var ui=UIState.Instance();
        if (am==null || ui==null) return Pause("Dungeon action controls are unavailable.");
        if (ui->WeaponState.AutoAttackState.Get() && !ui->WeaponState.AutoAttackState.Set(false))
            return Pause("Disable auto-attack to protect the spell teacher.");
        if (s.Targets.Target is IBattleNpc selected && selected.Address!=0 && protectedMob(selected))
            s.Targets.Target=null;
        if (castTarget!=0 && now-requestedAt<6500 &&
            s.Objects.SearchById(castTarget) is IBattleNpc previous && protectedMob(previous))
        {
            if (player.IsCasting && player.CastActionId==casting && player.CastTargetObjectId==castTarget)
                ui->Hotbar.CancelCast();
            return Clear();
        }
        bool combat=s.Condition[InCombat];
        var actors=s.Objects.OfType<IBattleNpc>().Where(m=>m.Address!=0).ToArray();
        var candidates=new List<Candidate>();
        var exclude=new List<Vector3>();
        foreach (var actor in actors)
        {
            if (!Live(actor)) continue;
            float distance=Math.Max(0,Vector3.Distance(player.Position,actor.Position)-actor.HitboxRadius);
            if (!(distance<=32)) continue;
            bool avoid=protectedMob(actor);
            bool claimed=actor.StatusFlags.HasFlag(StatusFlags.InCombat);
            bool ours=(claimed || combat) && (actor.TargetObjectId==player.GameObjectId ||
                actor.IsCasting && actor.CastTargetObjectId==player.GameObjectId);
            bool locked=combat && claimed && actor.GameObjectId==target &&
                actor.TargetObjectId is 0 or 0xE0000000;
            if (avoid || !ours && !locked) exclude.Add(actor.Position);
            if (!ours && !locked && (claimed || !allowPull)) continue;
            var candidate=new Candidate(actor.GameObjectId,distance,actor.CurrentHp,avoid,ours || locked,
                claimed || actor.CurrentHp!=actor.MaxHp || actor.TargetObjectId is not (0 or 0xE0000000),
                actor.IsCasting && actor.IsCastInterruptible);
            if (avoid) continue;
            uint line=ActionManager.GetActionInRangeOrLoS(11385,(NativeObject*)player.Address,(NativeObject*)actor.Address);
            if (Approach(candidate,preferredId,combat,allowPull,line)) ApproachId=actor.GameObjectId;
            if (MayFace(line)) candidates.Add(candidate);
        }
        ulong id=Select(candidates,combat,allowPull,preferredId,target);
        // AutoDuty may relinquish a pull as soon as Azure accepts the cast.
        // Keep the handoff until the cast completes or the enemy responds.
        if (id==0 && Pending(casting,castTarget,now-requestedAt,combat,
            player.IsCasting?player.CastActionId:0,player.CastTargetObjectId))
            return Wait("Confirming the dungeon action before returning navigation.");
        if (id==0) return ApproachId==0?Clear():new(Activity.Unavailable,"Approach the selected dungeon target.");
        ApproachId=0;
        var mob=actors.First(a=>a.GameObjectId==id);
        if (!Active)
        {
            owner=s.Player.ContentId;
            territory=s.Client.TerritoryType;
            started=damageAt=now;
        }
        if (target==id && previousHp>mob.CurrentHp || target!=id &&
            actors.Any(a=>a.GameObjectId==target && (a.IsDead || a.CurrentHp==0))) damageAt=now;
        previousHp=mob.CurrentHp;
        target=id;
        if (now-started>300000 || now-damageAt>45000)
            return Pause("No recent damage or the dungeon fight timed out. Check the encounter.");
        bool interrupt=mob.IsCasting && mob.IsCastInterruptible && !player.IsCasting &&
            am->BlueMageActions.Contains(ActionId(24)) &&
            am->GetActionStatus(ActionType.Action,ActionId(24),id)==0;
        if (combat && !navigation.PauseCombat())
            return Pause("Cannot confirm AutoDuty handed movement to Azure for combat.");
        bool moving=navigation.Moving();
        if (combat && moving && !evasion.OwnsPath())
            return Wait("Waiting for the dungeon route to release movement.");
        bool stable=motion.Sample(player.Position,now,moving || s.Condition.Any(BeingMoved,Jumping,Jumping61));
        if (combat && (!interrupt || moving) &&
            evasion.Avoid(actors,exclude,player.Position,now) is {} dodge) return dodge;
        if (now<nextAction || player.IsCasting || s.Condition[Casting] || am->AnimationLock>0 || am->ActionQueued)
            return Wait("Waiting for the current action to resolve.");
        var usable=new HashSet<int>();
        foreach (var (number,action) in p.ActionIds)
        {
            if (action==0 || ActionId(number)!=action || now<retry.GetValueOrDefault(number) ||
                !am->BlueMageActions.Contains(action) || am->IsRecastTimerActive(ActionType.Action,action)) continue;
            usable.Add(number);
        }
        bool Has(uint status)=>player.StatusList.Any(x=>x.StatusId==status);
        int hp=(int)(player.CurrentHp*100L/Math.Max(1u,player.MaxHp));
        if (!combat && hp<65 && !usable.Overlaps([58,13,108,73]))
            return Wait("Restoring HP before the dungeon pull.");
        bool durable=mob.MaxHp>player.MaxHp && mob.CurrentHp*100L>mob.MaxHp*35L;
        while (usable.Count>0)
        {
            int n=Pick(usable,hp,player.CurrentMp,Has(2498),Has(1719),
                mob.IsCasting && mob.IsCastInterruptible,durable,Has(1716));
            if (n==0) break;
            usable.Remove(n);
            uint action=ActionId(n);
            bool hostile=Single(n);
            if (s.Data.GetExcelSheet<ActionRow>().GetRowOrDefault(action) is not {} row ||
                row.IsPvP || row.TargetArea || !CanCast(action,row.Cast100ms,stable)) continue;
            if (hostile)
            {
                if (!row.CanTargetHostile || row.CastType!=1 || row.EffectRange!=0 ||
                    !ActionManager.CanUseActionOnTarget(am->GetAdjustedActionId(action),(NativeObject*)mob.Address)) continue;
                if (!Live(mob) || mob.GameObjectId!=target || protectedMob(mob)) return Clear();
            }
            else if (!row.CanTargetSelf) continue;
            ulong recipient=hostile?id:player.GameObjectId;
            // Facing is independent of movement ownership. AutoDuty can
            // stop on a waypoint with the intended enemy behind the player.
            if (hostile)
            {
                var point=mob.Position;
                am->AutoFaceTargetPosition(&point,id);
            }
            if (am->GetActionStatus(ActionType.Action,action,recipient)!=0) continue;
            nextAction=now+600;
            if (!am->UseAction(ActionType.Action,action,recipient))
            {
                retry[n]=now+1200;
                return Wait($"Checking alternatives to spell #{n}.");
            }
            casting=action;
            castTarget=hostile?id:0;
            requestedAt=now;
            if (n is 91 or 30 or 12) retry[n]=now+7000;
            var spell=p.Names.GetValueOrDefault(n,$"#{n}");
            return Wait(hostile?$"{spell} on {mob.Name.TextValue}.":$"Using {spell}.");
        }
        return Wait("Waiting for a safe single-target spell or heal.");
    }

    internal static bool CanCast(uint action,int cast100ms,bool stable)
    {
        if (stable || !StageMotion.NeedsStop(cast100ms)) return true;
        var am=ActionManager.Instance();
        if (am==null) return false;
        uint adjusted=am->GetAdjustedActionId(action);
        return adjusted!=0 && ActionManager.GetAdjustedCastTime(ActionType.Action,adjusted)==0;
    }

    internal static bool CanCast(Services s,uint action,bool stable)=>stable ||
        s.Data.GetExcelSheet<ActionRow>().GetRowOrDefault(action) is {} row &&
        CanCast(action,row.Cast100ms,stable);

    internal static bool Danger(Hazard h,Vector2 point)
    {
        if (h.Left<=0 || h.Radius is <=0 or >22) return false;
        var delta=point-h.Origin;
        var direction=new Vector2(MathF.Sin(h.Rotation),MathF.Cos(h.Rotation));
        float along=Vector2.Dot(direction,delta);
        float distance=delta.Length();
        return h.Shape switch
        {
            2 or 5=>distance<h.Radius+.9f,
            3=>distance<h.Radius+.9f && along>distance*.4f-.9f,
            4=>along>-.8f && along<h.Radius+.9f &&
                Math.Abs(delta.X*direction.Y-delta.Y*direction.X)<Math.Max(h.Width*.5f,1.5f)+.9f,
            _=>false
        };
    }

    // Take one short step, never a chase. Reject destinations approaching
    // idle packs or spell teachers, or covered by a second visible telegraph.
    internal static bool ClearOfPack(Vector2 here,Vector2 to,Vector2 other)
    {
        var edge=to-here;
        var nearest=here+edge*Math.Clamp(Vector2.Dot(other-here,edge)/Math.Max(.001f,edge.LengthSquared()),0,1);
        return Vector2.DistanceSquared(other,nearest)+.001f>=Math.Min(81,Vector2.DistanceSquared(other,here));
    }

    internal static Vector2? Sidestep(Vector2 here,Hazard[] attacks,Vector2[] avoid,
        Func<Vector2,bool>? walkable=null)
    {
        float left=attacks.Where(h=>Danger(h,here)).Select(h=>h.Left).DefaultIfEmpty(0).Min();
        for (int radius=2;radius<=Math.Min(6,(left-.35f)*5.2f);radius++)
        {
            for (int i=0;i<24;i++)
            {
                float angle=i*MathF.Tau/24;
                var p=here+radius*new Vector2(MathF.Sin(angle),MathF.Cos(angle));
                if (attacks.Any(h=>Danger(h,p))) continue;
                if (avoid.Any(other=>!ClearOfPack(here,p,other))) continue;
                if (walkable!=null && !walkable(p)) continue;
                return p;
            }
        }
        return null;
    }

}

internal sealed unsafe class DungeonEvasion(Services s)
{
    private static HuntResult Wait(string message)=>new(Activity.Running,message);
    private long moveAt,checkMoveAt;
    private Vector3? destination;
    private bool Navigator=>s.Pi.InstalledPlugins.Any(p=>p.IsLoaded && p.InternalName=="vnavmesh");
    private T Nav<T>(string endpoint)=>s.Pi.GetIpcSubscriber<T>("vnavmesh."+endpoint).InvokeFunc();
    internal bool OwnsPath()=>destination is {} end && Navigator &&
        Nav<List<Vector3>>("Path.ListWaypoints") is [var only] && end==only;

    internal void Halt()
    {
        var mine=destination;
        destination=null;
        if (mine is {} end && Navigator && Nav<List<Vector3>>("Path.ListWaypoints") is [var only] && end==only)
            s.Pi.GetIpcSubscriber<object>("vnavmesh.Path.Stop").InvokeAction();
    }

    internal HuntResult? Avoid(IBattleNpc[] actors,List<Vector3> exclude,Vector3 position,long now,
        Action? stopApproach=null)
    {
        if (destination==null && now<checkMoveAt) return null;
        checkMoveAt=now+200;
        var attacks=new List<Hazard>();
        foreach (var actor in actors)
        {
            if (actor.Address==0 || !actor.IsCasting || actor.CastActionId==0 || actor.StatusFlags.HasFlag(StatusFlags.Friend) ||
                Math.Abs(position.Y-actor.Position.Y)>4 ||
                Vector3.DistanceSquared(position,actor.Position)>40*40) continue;
            var row=s.Data.GetExcelSheet<ActionRow>().GetRowOrDefault(actor.CastActionId);
            if (row is not {} action || action.CastType is not (2 or 3 or 4 or 5) || action.EffectRange>22) continue;
            var info=((NativeActor*)actor.Address)->GetCastInfo();
            if (info==null || info->ActionId!=actor.CastActionId) continue;
            Vector2 origin=new(actor.Position.X,actor.Position.Z);
            if (action.CastType==2)
            {
                Vector2 center=new(info->TargetLocation.X,info->TargetLocation.Z);
                if (Vector2.DistanceSquared(origin,center)<=40*40) origin=center;
                else if (s.Objects.SearchById(actor.CastTargetObjectId) is {} victim)
                    origin=new(victim.Position.X,victim.Position.Z);
                else continue;
            }
            float radius=action.EffectRange+(action.CastType==2?0:actor.HitboxRadius);
            attacks.Add(new(action.CastType,origin,info->Rotation,radius,action.XAxisModifier,
                actor.TotalCastTime-actor.CurrentCastTime));
        }
        Vector2 here=new(position.X,position.Z);
        if (destination is {} end)
        {
            if (now-moveAt<1800 && Vector3.DistanceSquared(position,end)>.25f &&
                attacks.Any(h=>Danger(h,here)) && !attacks.Any(h=>Danger(h,new(end.X,end.Z))))
                return Wait("Stepping clear of an incoming attack.");
            Halt();
        }
        if (attacks.Count==0 || !attacks.Any(h=>Danger(h,here))) return null;
        stopApproach?.Invoke();
        if (!Navigator || !Nav<bool>("Nav.IsReady") ||
            Nav<bool>("Path.IsRunning") || Nav<bool>("SimpleMove.PathfindInProgress")) return null;
        // A wall blocking the first direction should not strand us on the
        // telegraph. Probe short alternatives with a bounded number of calls.
        int probes=0;
        var probe=s.Pi.GetIpcSubscriber<Vector3,float,bool,bool>("vnavmesh.Query.Mesh.IsPointOnMesh");
        bool Walkable(Vector2 point)
        {
            Vector3 end=new(point.X,position.Y,point.Y);
            int steps=(int)MathF.Ceiling(Vector3.Distance(end,position)*2);
            for (int i=1;i<=steps;i++)
                if (++probes>64 || !probe.InvokeFunc(Vector3.Lerp(position,end,(float)i/steps),.65f,false)) return false;
            return true;
        }
        var goal=Sidestep(here,attacks.ToArray(),exclude.Select(p=>new Vector2(p.X,p.Z)).ToArray(),Walkable);
        if (goal is not {} safe) return null;
        Vector3 to=new(safe.X,position.Y,safe.Y);
        destination=to;
        moveAt=now;
        s.Pi.GetIpcSubscriber<List<Vector3>,bool,object>("vnavmesh.Path.MoveTo").InvokeAction([to],false);
        return Wait("Moving out of a visible dungeon attack.");
    }
}
