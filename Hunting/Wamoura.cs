using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using NativeEnemy=FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;
using static SentinelAzure.HuntRules;

namespace SentinelAzure;

internal static class WamouraRules
{
    internal const uint Teacher=9249, Sardine=11423;
    internal static bool Helper(uint id)=>id is 3510 or 3509;
    internal static bool ValidPair(uint territory,uint teacher,uint helper,ulong first,ulong second,float distance) =>
        territory==401 && teacher==Teacher && Helper(helper) &&
        first is not (0 or 0xE0000000) && second is not (0 or 0xE0000000) && first!=second && distance is >=0 and <=36;
    internal static uint Trigger(bool verified,bool missile,bool sardine,long hp,long max,int shots) =>
        verified || hp<2 || max<=0 || hp>max || hp*100<max*65 || shots>=5 ? 0 :
            missile ? Missile : sardine && shots<3 ? Sardine : 0;
    internal static ulong Finish(bool verified,bool teacherOurs,bool helperOurs,bool helperDown,ulong teacher,ulong helper) =>
        !verified || !teacherOurs ? 0 : helperDown ? teacher : helperOurs ? helper : 0;
}

// The healer needs another hurt enemy. Keep both alive until the healer
// actually resolves Exuviation. Finish the ally first to avoid leaving combat
// active when the Blue Magic unlock is delivered.
// https://ffxiv.consolegameswiki.com/wiki/Exuviation
// https://eorzeantavern.com/blue-mage-spells/exuviation/
internal sealed partial class Hunter
{
    private ulong wamouraAlly;
    private uint allyName;
    private bool allyDown,allyHit,allyPulled,allyDebuffed;
    private long allyAt;

    private void ResetWamoura()
    {
        wamouraAlly=allyName=0;
        allyAt=0;
        allyDown=allyHit=allyPulled=allyDebuffed=false;
    }

    // Healing events can be recorded on the recipient alone. Ignore stale
    // events already present at selection and casts from other actors.
    private unsafe void ObserveAlly(IBattleNpc ally,bool baseline)
    {
        var handler=((NativeEnemy*)ally.Address)->GetActionEffectHandler();
        if (handler==null) return;
        uint newest=lastSequence;
        foreach (ref var effect in handler->IncomingEffects)
        {
            if (effect.ActionType!=(byte)ActionType.Action || effect.Source.Id!=mobId) continue;
            if (!baseline && Effect(mobId,effect.Source.Id,effect.GlobalSequence,lastSequence,
                effect.ActionId,effect.SpellId,MatchEffect)) observed=true;
            if (Later(effect.GlobalSequence,newest)) newest=effect.GlobalSequence;
        }
        lastSequence=newest;
    }

    private static unsafe bool PairEnemy(IBattleNpc mob,IPlayerCharacter local,bool pulling=false)
    {
        if (!Live(mob) || mob.Level>local.Level || mob.StatusFlags.HasFlag(StatusFlags.Friend)) return false;
        var actor=(NativeEnemy*)mob.Address;
        if (actor->FateId!=0) return false;
        if (Attacking(mob,local)) return true;
        // Sticky Tongue briefly stuns a target. A targetless actor must not
        // authorize a finisher while its aggro state is still arriving.
        if (pulling && mob.TargetObjectId is 0 or 0xE0000000 &&
            (actor->CombatTaggerId.Id is 0 or 0xE0000000 || actor->CombatTaggerId.Id==local.GameObjectId ||
                actor->CombatTaggerId.Id==local.EntityId)) return true;
        return !mob.StatusFlags.HasFlag(StatusFlags.InCombat) && mob.CurrentHp==mob.MaxHp &&
            mob.TargetObjectId is 0 or 0xE0000000 &&
            (actor->CombatTagType==0 || actor->CombatTaggerId.Id is 0 or 0xE0000000);
    }

    private HuntResult FindPair(AzureSource site,IPlayerCharacter local,bool combat,long now)
    {
        if (now<scanAt && !combat) return Running("Looking for a Wamoura pair.");
        scanAt=now+350;
        var nearby=s.Objects.OfType<IBattleNpc>().Where(x=>
            (x.NameId==WamouraRules.Teacher || WamouraRules.Helper(x.NameId)) &&
            PairEnemy(x,local) && Vector3.DistanceSquared(local.Position,x.Position)<105*105).ToArray();
        var pair=(from teacher in nearby where teacher.NameId==WamouraRules.Teacher
            from ally in nearby where WamouraRules.ValidPair(zone,teacher.NameId,ally.NameId,teacher.GameObjectId,
                ally.GameObjectId,Vector3.Distance(teacher.Position,ally.Position))
            where !combat || Attacking(teacher,local) || Attacking(ally,local)
            orderby Vector3.Distance(local.Position,(teacher.Position+ally.Position)/2)+
                Vector3.Distance(teacher.Position,ally.Position)*.6f
            select (teacher,ally)).FirstOrDefault();
        if (pair.teacher==null)
        {
            if (combat) return Pause("Unexpected combat while searching for a Wamoura pair.");
            if (MapPoint(site) is {} point && Horizontal(local.Position,point)>25)
                return Navigate(local.Position,point,false,now);
            Halt();
            if (s.Condition[Mounted]) return Dismount(now);
            if (arrivedAt==0) arrivedAt=now;
            return now-arrivedAt>45000 ? Unavailable("No unclaimed Abalathian Wamoura and nearby ally.") :
                Running("Waiting for an Abalathian Wamoura near a Window Wamouracampa or Window Wamoura.");
        }
        Halt();
        mobId=pair.teacher.GameObjectId;
        mobName=pair.teacher.NameId;
        wamouraAlly=pair.ally.GameObjectId;
        allyName=pair.ally.NameId;
        targetAt=now;
        Observe(pair.teacher,local,true);
        ObserveAlly(pair.ally,true);
        return Running("Found an Abalathian Wamoura and "+pair.ally.Name.TextValue+".");
    }

    private unsafe HuntResult Wamoura(AzureSource site,IPlayerCharacter local,bool combat,long now)
    {
        if (site.Id!="73:t401:abalathianwamoura" || zone!=401 || site.EnemyId!=WamouraRules.Teacher)
            return Blocked("This source needs another Exuviation strategy.");
        if (!Equipped(StickyTongue) || !Equipped(Missile) && !Equipped(WamouraRules.Sardine))
            return Blocked("Equip Sticky Tongue and either Missile or Flying Sardine for Exuviation.");
        if (mobId==0) return FindPair(site,local,combat,now);
        if (s.Objects.SearchById(mobId) is not IBattleNpc teacher || teacher.Address==0 || teacher.NameId!=mobName)
            return Unavailable("The Abalathian Wamoura disappeared.");
        if (teacher.IsDead || teacher.CurrentHp==0)
        {
            Halt();
            if (!issuedAttack || !observed || !allyDown) return Unavailable("The teacher died before the learning sequence finished.");
            killAt=now;
            return Running("Checking the spellbook for Exuviation.");
        }
        IBattleNpc? ally=null;
        if (!allyDown)
        {
            ally=s.Objects.SearchById(wamouraAlly) as IBattleNpc;
            if (ally==null || ally.Address==0 || ally.NameId!=allyName)
                return Unavailable("The Wamoura's ally disappeared.");
            if (ally.IsDead || ally.CurrentHp==0)
            {
                if (!observed) return Unavailable("The ally died before Exuviation resolved.");
                allyDown=true;
                ally=null;
            }
        }
        // The teacher can briefly target itself or its ally to heal. Do not
        // interrupt that cast with another Sticky Tongue or lose its effect.
        bool healing=engaged && combat && Live(teacher) && ((NativeEnemy*)teacher.Address)->FateId==0 &&
            (teacher.TargetObjectId==wamouraAlly || teacher.TargetObjectId==mobId ||
                teacher.TargetObjectId is 0 or 0xE0000000);
        if (!healing && !PairEnemy(teacher,local,now<pullAt) || ally!=null && !PairEnemy(ally,local,now<allyAt))
            return Unavailable("A Wamoura target was taken or is no longer eligible.");
        if (combat && s.Objects.OfType<IBattleNpc>().Any(x=>x.GameObjectId!=mobId && x.GameObjectId!=wamouraAlly &&
            Live(x) && Attacking(x,local))) return Pause("An unrelated enemy joined the Wamoura fight.");
        bool ours=Attacking(teacher,local), partner=ally!=null && Attacking(ally,local);
        if (!observed)
        {
            Observe(teacher,local,!ours && !engaged);
            if (!observed && ally!=null) ObserveAlly(ally,!ours && !engaged);
        }
        if (combat && ours && !engaged) { engaged=true; engagedAt=now; }
        if (engaged && !combat) return Unavailable("The Wamoura disengaged.");
        if (now-targetAt>150000) return Unavailable("Wamoura encounter timed out.");
        float Range(IBattleNpc mob)=>Vector3.Distance(local.Position,mob.Position)-local.HitboxRadius-mob.HitboxRadius;
        if (!combat && pullCount==0 && ally!=null &&
            (Range(teacher)>21 || Range(ally)>21 || s.Condition[InFlight] && MathF.Abs(teacher.Position.Y-local.Position.Y)>3))
            return Navigate(local.Position,(teacher.Position+ally.Position)/2,true,now);
        if (endpoint.HasValue || query!=null) { Halt(); return Running("Stopping between the Wamoura pair."); }
        if (s.Condition[Mounted]) return Dismount(now);
        if (s.Condition[InFlight]) return Running("Waiting to land.");
        var ui=UIState.Instance();
        if (ui==null) return Pause("Cannot check auto-attack status.");
        if (ui->WeaponState.AutoAttackState.Get())
        {
            if (++autoStops>3 || !ui->WeaponState.AutoAttackState.Set(false)) return Pause("Disable auto-attack to learn Exuviation.");
            return Running("Disabling auto-attack to preserve both enemies.");
        }
        autoStops=0;
        if (!selected)
        {
            s.Targets.Target=teacher;
            selected=true;
            return Running("Targeting the Abalathian Wamoura.");
        }
        if (s.Targets.Target?.GameObjectId!=mobId) return Pause("Target changed during the Wamoura encounter.");
        int hp=(int)(local.CurrentHp*100L/Math.Max(1u,local.MaxHp));
        if (!combat && (hp<90 || local.CurrentMp<2000)) return Running("Recovering before the paired pull.");
        if (combat && hp<=65)
        {
            uint heal=Heal(hp,local.CurrentMp,Equipped(PomCure),Equipped(WhiteWind));
            if (heal!=0 && Cast(heal,local.GameObjectId,now)) return Running("Healing during the paired pull.");
            if (hp<32 && heal==0) return Pause("Critical HP during the paired pull. Take control.");
            if (heal!=0) return Running("Waiting for healing.");
        }
        if (healing) return Running("Waiting for the Wamoura to finish healing and return to combat.");
        if (!ours)
        {
            if (pullCount>=3 && now>=pullAt) return Unavailable("Could not engage the Abalathian Wamoura.");
            if (Range(teacher)<=24 && now>=pullAt && Cast(StickyTongue,mobId,now))
            { pullCount++; pullAt=now+4500; }
            return Running("Drawing in the Abalathian Wamoura without damage.");
        }
        if (!observed && ally!=null)
        {
            if (now-engagedAt>65000 && engaged) return Pause("No confirmed Exuviation. Resolve the paired fight before resuming.");
            if (Range(ally)>24.5f) return Pause("The ally moved out of range. Resolve the fight before resuming.");
            if (now<allyAt) return Running("Watching for Exuviation.");
            if (!allyPulled && Vector3.Distance(teacher.Position,ally.Position)>5 &&
                Cast(StickyTongue,wamouraAlly,now))
            {
                allyPulled=true;
                allyAt=now+2700;
                return Running("Pulling the ally into healing range.");
            }
            var id=WamouraRules.Trigger(observed,Equipped(Missile),Equipped(WamouraRules.Sardine),ally.CurrentHp,ally.MaxHp,shots);
            if (id!=0 && Cast(id,wamouraAlly,now))
            {
                allyHit=true;
                shots++;
                allyAt=now+4100;
                return Running("Wounding the ally to trigger Exuviation.");
            }
            if (allyHit && !allyDebuffed && partner && Cast(Addle,wamouraAlly,now))
            { allyDebuffed=true; return Running("Applying Addle to the ally for Exuviation."); }
            return Running("Waiting for the Abalathian Wamoura to heal its ally.");
        }
        ulong next=WamouraRules.Finish(observed,ours,partner,allyDown,mobId,wamouraAlly);
        if (next==0) return Pause("Exuviation confirmed. Cannot verify ownership of both enemies.");
        if (Cast(WaterCannon,next,now) && next==mobId) issuedAttack=true;
        return Running(allyDown ? "Exuviation confirmed. Finishing the teacher." : "Exuviation confirmed. Finishing the ally first.");
    }
}
