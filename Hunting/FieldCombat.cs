using System.Numerics;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;
using static SentinelAzure.HuntRules;

namespace SentinelAzure;

internal static class FieldCombat
{
    internal const uint BloodDrain=11395, SonicBoom=18308, MatraMagic=23285, Rehydration=34566;

    // Single-target, no knockback. The caller supplies a cast attempt so a
    // long cooldown never prevents a usable cheaper attack on the same tick.
    internal static uint Damage(bool authorized,uint mp,bool durable,Func<uint,bool> cast)
    {
        if (!authorized || mp<100) return 0;
        if (mp<1400 && cast(BloodDrain)) return BloodDrain;
        if (durable && mp>=400 && cast(MatraMagic)) return MatraMagic;
        if (mp>=200 && cast(SonicBoom)) return SonicBoom;
        if (cast(WaterCannon)) return WaterCannon;
        return mp>=1400 && cast(BloodDrain) ? BloodDrain : 0;
    }

    internal static string Name(uint action)=>action switch
    {
        BloodDrain=>"Blood Drain", SonicBoom=>"Sonic Boom", MatraMagic=>"Matra Magic",
        WaterCannon=>"Water Cannon", _=>"attack"
    };

    internal static uint Restore(int hp,uint mp,bool pom,bool wind,bool rehydration)
    {
        uint faster=Heal(hp,mp,pom,wind);
        return faster==0 && rehydration && hp is >0 and <=65 && mp>=200 ? Rehydration : faster;
    }

    // 565 can be emitted before the server sees the character turn. Actual
    // reach, target permission and GetActionStatus are checked independently.
    internal static bool CanAim(float gap,int rangeStatus)=>gap<=24.5f && rangeStatus is 0 or 565;
    internal static bool Obstructed(uint status)=>status is 562 or 565 or 566 or 597 or 598 or 599;
    internal static bool Persistent(long first,long last,long now)=>
        first>0 && last-first>=1200 && now-last is >=0 and <=3000;

    internal static Vector3 Goal(Vector3 here,Vector3 enemy,float radii,int spell,bool observed,int side)
    {
        var offset=here-enemy;
        offset.Y=0;
        var unit=offset.LengthSquared()<.001f ? Vector3.UnitZ : Vector3.Normalize(offset);
        var tangent=new Vector3(-unit.Z,0,unit.X);
        // Never break a learning spell's near/far trigger to clear a sightline.
        float gap=!observed && spell is 32 or 62 ? 1.8f : !observed && AtRange(spell) ? 13 : 9;
        return enemy+Vector3.Normalize(unit+tangent*(side==0?.55f:-.85f))*(gap+radii);
    }
}

internal sealed partial class Hunter
{
    private long blockedAt,blockedLast,aimStarted;
    private int aimMoves,adjustedPull;
    private Vector3 aimEnemy;

    private void ResetAim()
    {
        blockedAt=blockedLast=aimStarted=0;
        aimMoves=adjustedPull=0;
    }

    private void BlockedShot(long now)
    {
        if (blockedAt==0 || now-blockedLast>3000) blockedAt=now;
        blockedLast=now;
    }

    private HuntResult? RecoverAim(IPlayerCharacter player,IBattleNpc enemy,int spell,bool combat,
        bool ours,long now,bool failedPull=false)
    {
        bool moving=aimStarted!=0;
        bool blocked=FieldCombat.Persistent(blockedAt,blockedLast,now);
        if (!moving && !failedPull && !blocked) return null;
        if (selected && s.Targets.Target?.GameObjectId!=mobId)
            return Pause("The target changed while checking the casting position.");
        if (stance!=Stance.Hold || combat && !ours || engaged && !combat ||
            enemy.IsCasting || player.IsCasting || s.Condition.Any(Casting,Mounted,InFlight) ||
            player.CurrentHp*100L<=player.MaxHp*65L || now<actionAt)
        {
            if (moving) { Halt(); aimStarted=0; }
            return null;
        }
        if (!moving)
        {
            if (query!=null || endpoint!=null) return null;
            if (aimMoves>=2 || !Loaded("vnavmesh"))
                return Unavailable("Cannot reach this enemy with a clear shot. Check terrain or choose another source.");
            if (OtherMovement()) return Pause("Another controller is moving the character.");
            aimEnemy=enemy.Position;
            anchor=FieldCombat.Goal(player.Position,aimEnemy,player.HitboxRadius+enemy.HitboxRadius,
                spell,observed,aimMoves++);
            aimStarted=now;
            adjustedPull=pullCount;
            blockedAt=blockedLast=0;
        }
        if (now-aimStarted>8500) return Unavailable("Could not reach an alternate casting position.");
        if (Vector3.Distance(player.Position,anchor)<=1.8f || Vector3.Distance(enemy.Position,aimEnemy)>4)
        {
            Halt();
            aimStarted=0;
            actionAt=now+550;
            return Running("Checking range and line of sight from the new position.");
        }
        if (endpoint.HasValue)
        {
            if (!Loaded("vnavmesh")) return Pause("Navigation became unavailable.");
            var path=Call<List<Vector3>>("vnavmesh.Path.ListWaypoints");
            if (!HuntRules.Owns(endpoint,path) || !HuntPosition.Owned(positionRoute,path) ||
                !PathClear(player.Position,path))
            {
                Halt();
                aimStarted=0;
                return Running("Rechecking nearby enemies and the casting position.");
            }
        }
        return Navigate(player.Position,anchor,true,now,true);
    }
}
