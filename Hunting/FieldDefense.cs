using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;
using static SentinelAzure.HuntRules;

namespace SentinelAzure;

internal static class FieldDefense
{
    internal static bool CanDefend(ulong mob,ulong teacher,ulong helper,bool hostile,bool attacking,
        bool claimed,ushort fate,int levelDelta,float gap) =>
        mob is not (0 or 0xE0000000) && mob!=teacher && mob!=helper && hostile && attacking &&
        !claimed && (fate is 0 or ushort.MaxValue) && levelDelta>=0 && gap<=24.5f;
}

internal sealed partial class Hunter
{
    private DungeonEvasion? fieldEvasion;
    private readonly StageMotion fieldMotion=new();
    private bool stable;
    private long addSince,autoWindow;
    private int stopsInWindow;

    private void ClearDefense()
    {
        fieldEvasion?.Halt();
        fieldMotion.Reset();
        stable=false;
        addSince=autoWindow=stopsInWindow=0;
    }

    private unsafe HuntResult? PreventAutos(long now)
    {
        var ui=UIState.Instance();
        if (ui==null) return Pause("Auto-attack state unavailable.");
        if (!ui->WeaponState.AutoAttackState.Get())
        {
            autoStops=0;
            return null;
        }
        if (now-autoWindow>10000) { autoWindow=now; stopsInWindow=0; }
        if (++autoStops>3 || ++stopsInWindow>6 || !ui->WeaponState.AutoAttackState.Set(false))
            return Pause("Auto-attack keeps restarting. Disable competing auto-attack controls before resuming.");
        return Running("Disabling auto-attack to protect the teacher.");
    }

    private void StopFieldApproach()
    {
        if (query!=null || endpoint.HasValue) Halt();
        aimStarted=0;
        stance=Stance.Hold;
        fieldMotion.Reset();
        stable=false;
    }

    private HuntResult? AvoidField(IPlayerCharacter local,IBattleNpc mob,long now)
    {
        if (!mob.IsCasting && fieldEvasion?.OwnsPath()!=true) return null;
        if (local.IsCasting || s.Condition[Casting] || now<actionAt || !s.Nav.Compatible) return null;
        var nearby=s.Objects.OfType<IBattleNpc>().Where(x=>x.Address!=0 && !x.IsDead &&
            !x.StatusFlags.HasFlag(StatusFlags.Friend) && Vector3.DistanceSquared(local.Position,x.Position)<=40*40).ToArray();
        var avoid=nearby.Where(x=>x.GameObjectId!=mobId && Live(x)).Select(x=>x.Position).ToList();
        fieldEvasion??=new(s);
        return fieldEvasion.Avoid(nearby,avoid,local.Position,now,StopFieldApproach);
    }

    // Preserve the selected teacher and address the add directly. Never
    // switch targets, use an area attack, add a DoT or interrupt the lesson.
    private HuntResult? Defend(IPlayerCharacter local,long now)
    {
        var add=s.Objects.OfType<IBattleNpc>().Where(x=>x.GameObjectId!=mobId && x.GameObjectId!=wamouraAlly &&
            Live(x) && x.StatusFlags.HasFlag(StatusFlags.InCombat) && Attacking(x,local))
            .MinBy(x=>x.CurrentHp);
        if (add==null) { addSince=0; return null; }
        if (addSince==0) addSince=now;
        if (query!=null || endpoint.HasValue) StopFieldApproach();
        if (fieldEvasion?.OwnsPath()==true) return Running("Avoiding an incoming attack.");
        if (now-addSince>45000) return Pause("An incidental attacker could not be cleared in 45 seconds.");
        if (s.Condition.Any(Mounted,InFlight) || s.Targets.Target?.GameObjectId!=mobId && selected)
            return Pause("Cannot defend while mounted or after a manual target change.");
        float gap=Vector3.Distance(local.Position,add.Position)-local.HitboxRadius-add.HitboxRadius;
        if (!FieldDefense.CanDefend(add.GameObjectId,mobId,wamouraAlly,!add.StatusFlags.HasFlag(StatusFlags.Friend),
            Attacking(add,local),OtherClaim(add,local),EventId(add),local.Level-add.Level,gap))
            return Pause("An attacking enemy is out of safe range, claimed, above level or in another event.");
        if (local.IsCasting || s.Condition[Casting] || now<actionAt) return Running("Holding the teacher while defending.");
        int hp=(int)(local.CurrentHp*100L/Math.Max(1u,local.MaxHp));
        var heal=FieldCombat.Restore(hp,local.CurrentMp,Equipped(PomCure),Equipped(WhiteWind),Equipped(FieldCombat.Rehydration));
        if (heal!=0 && Cast(heal,local.GameObjectId,now)) return Running("Healing before clearing the attacker.");
        if (hp<32) return Pause("Health is critical while defending the lesson.");
        uint hit=FieldCombat.Damage(true,local.CurrentMp,add.CurrentHp*100L>add.MaxHp*30L,
            id=>Cast(id,add.GameObjectId,now));
        return Running(hit==0 ? "Checking a clear shot on the incidental attacker." :
            $"Protecting the teacher. Using {FieldCombat.Name(hit)} on {add.Name.TextValue}.");
    }
}
