using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using NativeActor=FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara;
using NativeObject=FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using ActionRow=Lumina.Excel.Sheets.Action;
using static SentinelAzure.HuntRules;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace SentinelAzure;

internal sealed partial class Hunter
{
    private uint lastSequence, expectedId;
    private readonly Dictionary<uint,bool> matches=[],companionMatches=[];
    private AzureSource? companion;
    private bool companionObserved;
    private long primaryAt;
    private string abilityKey="";
    private bool observed, engaged, issuedAttack, waitingAddle;
    private long engagedAt, actionAt, pullAt, buffAt;
    private int pullCount, shots, autoStops;

    private bool MatchEffect(uint id)=>MatchesAction(id,expectedId,abilityKey,matches);
    private bool MatchCompanion(uint id)=>companion is {} other &&
        MatchesAction(id,other.ActionId,Key(other.Ability),companionMatches);

    private bool MatchesAction(uint id,uint expected,string key,Dictionary<uint,bool> cache)
    {
        if (id==0) return false;
        if (expected!=0) return id==expected;
        if (key.Length==0) return false;
        if (cache.TryGetValue(id,out bool match)) return match;
        var row=s.Data.GetExcelSheet<ActionRow>(Dalamud.Game.ClientLanguage.English).GetRowOrDefault(id);
        return cache[id]=row.HasValue && Key(row.Value.Name.ExtractText())==key;
    }

    // An action starting and disappearing can mean it was interrupted. Use
    // fresh server action responses from the locked actor or incoming effects
    // attributed to that actor. No packet hooks and no cast-duration guesses.
    private unsafe void Observe(IBattleNpc enemy,IPlayerCharacter player,bool baseline)
    {
        uint newest=lastSequence;
        var actor=(NativeActor*)enemy.Address;
        var cast=actor->GetCastInfo();
        if (cast!=null && cast->ResponseActionType==ActionType.Action)
            Check(enemy.GameObjectId,cast->ResponseGlobalSequence,cast->ResponseActionId,cast->ResponseSpellId);
        ReadEffects(actor);
        ReadEffects((NativeActor*)player.Address);
        lastSequence=newest;
        void ReadEffects(NativeActor* from)
        {
            var handler=from->GetActionEffectHandler();
            if (handler==null) return;
            foreach (ref var e in handler->IncomingEffects)
                if (e.ActionType==(byte)ActionType.Action)
                    Check(e.Source.Id,e.GlobalSequence,e.ActionId,e.SpellId);
        }
        void Check(ulong actorId,uint seq,uint action,uint spellId)
        {
            if (actorId!=mobId || seq==0) return;
            if (!baseline && !observed && Effect(mobId,actorId,seq,lastSequence,action,spellId,MatchEffect))
                observed=true;
            if (!baseline && companion!=null && !companionObserved &&
                Effect(mobId,actorId,seq,lastSequence,action,spellId,MatchCompanion))
                companionObserved=true;
            if (Later(seq,newest)) newest=seq;
        }
    }

    private static unsafe bool Equipped(uint id)
    {
        var am=ActionManager.Instance();
        return am!=null && am->BlueMageActions.Contains(id);
    }

    private unsafe bool Cast(uint id,ulong target,long now)
    {
        // Addle is a caster role action. Only blue magic uses spellbook slots.
        if (id==0 || now<actionAt || s.Condition[Casting] || id!=Addle && !Equipped(id)) return false;
        var am=ActionManager.Instance();
        if (am==null || am->ActionQueued || am->AnimationLock>0 ||
            am->IsRecastTimerActive(ActionType.Action,id) ||
            s.Objects.LocalPlayer is not {Address:not 0} local) return false;
        if (active!="leveling" && (local.IsCasting || !DungeonCombat.CanCast(s,id,stable))) return false;
        bool enemy=target!=local.GameObjectId;
        if (enemy)
        {
            if (s.Objects.SearchById(target) is not IBattleNpc mob || !Live(mob)) return false;
            var adjusted=am->GetAdjustedActionId(id);
            var actor=(NativeObject*)mob.Address;
            if (!ActionManager.CanUseActionOnTarget(adjusted,actor)) return false;
            var position=mob.Position;
            am->AutoFaceTargetPosition(&position,target);
            float gap=System.Numerics.Vector3.Distance(local.Position,position)-local.HitboxRadius-mob.HitboxRadius;
            var line=ActionManager.GetActionInRangeOrLoS(adjusted,(NativeObject*)local.Address,actor);
            if (!FieldCombat.CanAim(gap,(int)line))
            {
                if (target==mobId) BlockedShot(now);
                return false;
            }
        }
        var status=am->GetActionStatus(ActionType.Action,id,target);
        if (status!=0)
        {
            if (enemy && target==mobId && FieldCombat.Obstructed(status)) BlockedShot(now);
            return false;
        }
        actionAt=now+1000;
        if (!am->UseAction(ActionType.Action,id,target))
        {
            if (enemy && target==mobId) BlockedShot(now);
            return false;
        }
        if (enemy) blockedAt=blockedLast=0;
        actionAt=now+2550;
        return true;
    }

    private unsafe HuntResult Combat(IBattleNpc mob,IPlayerCharacter local,AzureSpell spell,float distance,long now,
        int trigger,bool waitSecond)
    {
        if (!selected && PreventAutos(now) is {} autos) return autos;
        if (s.Targets.Target?.GameObjectId!=mobId)
        {
            if (selected) return Pause("The selected target changed during the hunt.");
            s.Targets.Target=mob;
            selected=true;
            return Running("Selecting "+mob.Name.TextValue+".");
        }
        selected=true;
        bool ours=mob.TargetObjectId==local.GameObjectId || mob.TargetObjectId==local.EntityId;
        if (s.Condition[InCombat] && ours && !engaged)
        {
            engaged=true;
            engagedAt=now;
        }
        if (engaged && !s.Condition[InCombat]) return Unavailable("The enemy disengaged. Rechecking the route.");
        if (engaged && !ours && mob.TargetObjectId is not (0 or 0xE0000000))
            return Pause("This enemy is targeting another player.");
        bool busy=mob.IsCasting;
        int relativeLevel=local.Level-mob.Level;
        if (!engaged)
        {
            if (s.Condition[InCombat]) return Running("Confirming enemy ownership.");
            if (busy || now<pullAt) return Running("Waiting for the enemy response.");
            if (AtRange(trigger) && distance<8)
                return Running("Waiting for a safe ranged approach.");
            var am=ActionManager.Instance();
            bool addle=local.Level>=8 && am!=null && !am->IsRecastTimerActive(ActionType.Action,Addle);
            uint id=Pull(busy,Equipped(StickyTongue),Equipped(Missile),relativeLevel,mob.CurrentHp,mob.MaxHp,trigger,addle);
            if (mob.CurrentHp>0 && mob.CurrentHp==mob.MaxHp && am!=null)
                id=HuntPosition.Pull(id,Equipped(HuntPosition.OffGuard) &&
                    !am->IsRecastTimerActive(ActionType.Action,HuntPosition.OffGuard),trigger);
            if (id==0 && local.Level>=8 && am!=null && am->IsRecastTimerActive(ActionType.Action,Addle))
            {
                waitingAddle=true;
                return Running("Waiting for Addle to recharge. You can also tag the enemy without killing it.");
            }
            if (id==0) return Running("Draw this target's attention without killing it. Azure will watch for "+spell.Name+".");
            if (pullCount>=3) return Unavailable("Three pulls failed. Check line of sight or choose a different source.");
            if (!Cast(id,mobId,now)) return Running("Waiting for a safe pull. Check range and line of sight.");
            pullAt=now+5000;
            pullCount++;
            return Running(id switch
            {
                StickyTongue=>"Pulling with Sticky Tongue.",
                Addle=>"Tagging with Addle without dealing damage.",
                HuntPosition.OffGuard=>"Tagging with Off-guard without dealing damage.",
                _=>"Pulling with Missile at full enemy HP."
            });
        }
        if (now-engagedAt>120000) return Pause("Fight timed out. Resolve the encounter before resuming.");
        int hp=(int)(local.CurrentHp*100L/Math.Max(1u,local.MaxHp));
        if (hp<=65)
        {
            var heal=FieldCombat.Restore(hp,local.CurrentMp,Equipped(PomCure),Equipped(WhiteWind),
                Equipped(FieldCombat.Rehydration));
            if (heal!=0 && Cast(heal,local.GameObjectId,now)) return Running("Healing before continuing the encounter.");
            if (hp<32 && heal==0) return Pause("Health is critical and no heal is available. Take control.");
            if (heal!=0) return Running("Waiting for the healing action.");
        }
        if (local.CurrentMp<100) return Running("Waiting for MP recovery.");
        if (!observed)
        {
            if (now-engagedAt>75000) return Pause("No confirmed "+spell.Name+" effect. Finish this fight manually or check special conditions.");
            if (busy) return Running(spell.Number switch
            {
                21 or 36 or 99=>"Move clear of the attack. Waiting for "+spell.Name+".",
                8=>"Stay alive while the bee uses Final Sting.",
                _=>"Watching the enemy cast. Holding damage."
            });
            uint weaken=HuntPosition.Weaken(spell.Number,mob.CurrentHp,mob.MaxHp,shots,relativeLevel,
                Equipped(Missile),Equipped(HuntPosition.TailScrew),Equipped(HuntPosition.Sardine));
            if (ours && weaken!=0 && now>=pullAt && Cast(weaken,mobId,now))
            {
                shots++;
                pullAt=now+4200;
                return Running(weaken switch
                {
                    HuntPosition.Sardine=>"One light hit to trigger Rehydration. Holding further damage.",
                    HuntPosition.TailScrew=>"Using Tail Screw to reach the required enemy HP.",
                    _=>"Using Missile to reach the required enemy HP."
                });
            }
            if (spell.Number==57 && now>=buffAt && Cast(Bristle,local.GameObjectId,now))
            {
                buffAt=now+10000;
                return Running("Bristle applied. Waiting for Eerie Soundwave.");
            }
            if (spell.Number==108 && mob.CurrentHp==mob.MaxHp && weaken==0 && now>=pullAt)
                return Pause("No safe wound for Rehydration. Check Missile, Tail Screw or Flying Sardine.");
            return Running($"Waiting for {spell.Name}. Holding damage.");
        }
        if (waitSecond && companion is {} other)
            return Running($"Confirmed {spell.Name}. Holding damage for {other.Ability} on the same teacher.");
        if (SelfSacrifice(spell.Number)) return Running("Waiting for the enemy's final action to resolve.");
        if (!MayFinish(observed,ours,!mob.IsDead && mob.CurrentHp>0 && mob.IsTargetable,
            now>=actionAt && !s.Condition[Casting],distance))
            return Running($"Confirmed {spell.Name}. Waiting for a clear shot.");
        var hit=FieldCombat.Damage(observed && ours,local.CurrentMp,mob.CurrentHp*100L>mob.MaxHp*30L,
            id=>Cast(id,mobId,now));
        if (hit==0) return Running("Waiting for a clear single-target attack.");
        issuedAttack=true;
        return Running($"Confirmed {spell.Name}. Finishing with {FieldCombat.Name(hit)}.");
    }
}
