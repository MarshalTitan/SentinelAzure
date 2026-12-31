using System.Numerics;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace SentinelAzure;

internal sealed partial class Hunter
{
    private Stance stance;
    private Vector3 anchor;
    private long positionAt,settleUntil;
    private int moves;

    private bool PathClear(Vector3 here,IReadOnlyList<Vector3> path)
    {
        if (!HuntPosition.ShortPath(here,anchor,path)) return false;
        foreach (var npc in s.Objects.OfType<IBattleNpc>())
        {
            if (npc.Address==0 || npc.IsDead || npc.GameObjectId==mobId) continue;
            if (npc.IsCasting && Horizontal(npc.Position,here)<40) return false;
            if (!Live(npc)) continue;
            var prev=here;
            foreach (var p in path)
            {
                if (!HuntPosition.Clear(prev,p,npc.Position,5+Math.Max(0,npc.HitboxRadius))) return false;
                prev=p;
            }
        }
        return true;
    }

    private HuntResult? Position(IBattleNpc mob,IPlayerCharacter local,int number,float distance,
        bool combat,bool ours,long now,bool waitSecond)
    {
        bool claimed=mob.TargetObjectId is not (0 or 0xE0000000) && !ours;
        if (claimed) return combat ? Pause("The enemy has another target.") : Unavailable("Enemy already claimed.");
        if (selected && s.Targets.Target?.GameObjectId!=mobId)
            return Pause("The selected target changed during positioning.");
        bool ready=now>=actionAt && !mob.IsCasting && !local.IsCasting && !s.Condition[Casting] &&
            !s.Condition[Mounted] && !s.Condition[InFlight] && local.CurrentHp*100L>local.MaxHp*65L &&
            (combat ? engaged && ours : !engaged && now>=pullAt && mob.CurrentHp==mob.MaxHp);
        var next=ready ? HuntPosition.Need(number,observed && !waitSecond,engaged,distance,stance) : Stance.Hold;
        if (stance!=Stance.Hold && (next!=stance || now-positionAt>8000))
        {
            Halt();
            stance=Stance.Hold;
            settleUntil=now+900;
            return Running("Stopping at the learning position.");
        }
        if (next==Stance.Hold) return null;
        if (now<settleUntil) return Running("Checking the enemy's position.");
        if (OtherMovement()) return Pause("Another controller is moving the character.");
        if (stance==Stance.Hold)
        {
            if (++moves>7) return Pause("Enemy kept moving. Check positioning before resuming.");
            stance=next;
            positionAt=now;
            anchor=HuntPosition.Goal(local.Position,mob.Position,mob.HitboxRadius+local.HitboxRadius,stance);
        }
        if (endpoint.HasValue)
        {
            if (!s.Nav.Compatible) return Pause("Navigation became unavailable.");
            var path=s.Nav.Waypoints;
            if (path.Count==0 || !HuntRules.Owns(endpoint,path) ||
                !HuntPosition.Owned(positionRoute,path) || !PathClear(local.Position,path))
            {
                Halt();
                stance=Stance.Hold;
                settleUntil=now+1000;
                return Running("Rechecking the short approach and nearby enemies.");
            }
        }
        return Navigate(local.Position,anchor,true,now,true);
    }
}
