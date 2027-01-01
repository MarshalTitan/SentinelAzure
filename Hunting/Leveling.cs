using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Lumina.Excel.Sheets;
using NativeEnemy=FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;
using static SentinelAzure.HuntRules;

namespace SentinelAzure;

internal sealed partial class Hunter
{
    private LevelCamp? camp;
    private AzureSource? levelSite;
    private readonly Dictionary<LevelCamp,long> restedCamps=[];
    private int openingLevel,openingXp,campFailures;
    private long recoveryAt;

    internal void StopLeveling()
    {
        if (camp!=null) ResetEncounter();
        restedCamps.Clear();
        campFailures=0;
    }

    private void ResetEncounter()
    {
        Stop();
        camp=null;
        levelSite=null;
        openingLevel=openingXp=0;
        recoveryAt=0;
    }

    // One call advances travel, a pull or verification, never more than one
    // kill. The queue gets control between kills for repairs and quest unlocks.
    internal HuntResult LevelTick(Progress p,bool allowTeleport,int maxGil,long now)
    {
        HuntResult result;
        try
        {
            result=LevelUpdate(p,allowTeleport,maxGil,now);
            if (result.State is Activity.Unavailable or Activity.Blocked)
            {
                if (s.Condition[InCombat]) result=Pause("Resolve combat before continuing. "+result.Message);
                else if (camp!=null && ++campFailures<5)
                {
                    restedCamps[camp]=now+120000;
                    ResetEncounter();
                    return Running(result.Message+" Checking another camp.");
                }
                else result=Unavailable(result.Message);
            }
        }
        catch (Exception e)
        {
            s.Log.Warning(e,"Azure paused solo leveling.");
            result=Pause("Check game data and travel providers before resuming leveling.");
        }
        if (result.State is Activity.Learned or Activity.Attempt)
        {
            ResetEncounter();
            campFailures=0;
        }
        else if (result.State!=Activity.Running) StopLeveling();
        return result;
    }

    private unsafe HuntResult LevelUpdate(Progress p,bool allowTeleport,int maxGil,long now)
    {
        var flags=s.Condition;
        if (flags[LoggingOut]) return Pause("Logging out during leveling.");
        if (flags.Any(BetweenAreas,BetweenAreas51) || !s.Client.IsLoggedIn || !s.Player.IsLoaded ||
            s.Objects.LocalPlayer is not {Address:not 0} local || !p.Valid || s.Client.TerritoryType==0 ||
            p.Territory!=s.Client.TerritoryType)
        {
            if (query!=null || endpoint.HasValue) Halt();
            if (missingAt==0) missingAt=now;
            return now-missingAt>100000 ? Pause("Leveling timed out waiting for the new zone.") :
                Running("Waiting for the field and character data.");
        }
        missingAt=0;
        bool combat=flags[InCombat];
        if (s.Player.ContentId==0 || owner!=0 && s.Player.ContentId!=owner ||
            !p.OnBlue || s.Player.ClassJob.RowId!=36 || local.IsDead || local.CurrentHp==0 || p.Durability==0)
            return Pause("Check Blue Mage, HP and equipment before resuming leveling.");
        if (s.Client.IsPvP || s.Player.IsLevelSynced || s.Party.Length>1 || s.Party.IsAlliance ||
            flags.Any(BoundByDuty,BoundByDuty56,BoundByDuty95,InDutyQueue,RolePlaying))
            return Pause("Solo leveling requires an unsynced Blue Mage outside parties, duties and PvP.");
        if (flags.Any(Occupied,TradeOpen,OccupiedInEvent,OccupiedInCutSceneEvent,WatchingCutscene,WatchingCutscene78,
            OccupiedInQuestEvent,Crafting,Gathering,OccupiedSummoningBell,RidingPillion,Swimming,Diving) ||
            s.Gui.GetAddonByName("SelectYesno").IsVisible || s.Gui.GetAddonByName("ContentsFinderConfirm").IsVisible)
            return Pause("Finish the current activity or confirmation before leveling.");
        if (camp==null)
        {
            if (active!="" || combat) return Pause("Finish the current hunt or encounter before leveling.");
            if (p.MaxLevel<1 || local.Level<1 || local.Level>=p.MaxLevel) return Unavailable("Check the current Blue Mage level cap.");
            if (!p.Learned.Contains(1) || !Equipped(WaterCannon)) return Pause("Equip Water Cannon to begin solo leveling.");
            var chosen=LevelRoutes.Choose(local.Level,p.Territory,p.MapPosition,p.TeleportGil,
                allowTeleport && Loaded("Lifestream"),maxGil,c=>restedCamps.GetValueOrDefault(c)<=now);
            if (chosen==null) return Unavailable($"No reachable camp for BLU {local.Level}. Check attunements, fares and the local field.");
            camp=chosen;
            active="leveling";
            owner=s.Player.ContentId;
            started=now;
            origin=p.Territory;
            zone=chosen.Zone;
            var area=s.Data.GetExcelSheet<TerritoryType>().GetRow(zone);
            if (area.TerritoryIntendedUse.RowId!=1) return Unavailable("The planned camp is not an open field.");
            levelSite=new AzureSource
            {
                Kind="World",TerritoryId=zone,Location=area.PlaceName.Value.Name.ExtractText(),
                X=chosen.X,Y=chosen.Y,Level=chosen.Level,EnemyId=chosen.Enemy,
                Enemy=s.Data.GetExcelSheet<BNpcName>().GetRow(chosen.Enemy).Singular.ExtractText()
            };
        }
        if (active!="leveling" || levelSite==null) return Pause("The leveling route changed. Resume to replan.");
        var site=levelSite;
        if (now-started>420000) return Unavailable("This camp timed out.");
        if (flags.Any(Mounting,Mounting71,MountOrOrnamentTransition,Jumping,Jumping61,BeingMoved))
            return Running("Waiting for movement to settle.");
        if (!flags[Mounted]) dismountAt=0;
        if (now>=probeAt && (teleportAt==0 || arrived))
        {
            probeAt=now+600;
            if (Conflict() is {} conflict) return Pause(conflict);
        }
        if (p.Territory!=zone) return Travel(site,allowTeleport,maxGil,now);
        if (!arrived)
        {
            if (origin!=zone && teleportAt==0) return Pause("Unexpected territory change during leveling.");
            if (teleportAt!=0 && Loaded("Lifestream") && Call<bool>("Lifestream.IsBusy"))
                return now-teleportAt>90000 ? Pause("Teleport not confirmed.") : Running("Waiting for Lifestream.");
            arrived=true;
            probeAt=dismountAt=0;
            scanAt=s.Nav.Optimization is {Enabled:true,ResumeAfterTeleport:true} ? now : now+700;
            return Running($"BLU {local.Level} · {site.Location} · {site.Enemy} ({site.X}, {site.Y}).");
        }
        if (killAt!=0) return CheckExperience(local,combat,now);
        if (mobId==0)
        {
            if (FieldRecovery(now,combat) is {} travelRecovery) return travelRecovery;
            if (scanAt>now && !combat && !RouteChanged) return Running("Searching for "+site.Enemy+".");
            scanAt=now+350;
            var candidate=s.Objects.OfType<IBattleNpc>()
                .Where(x=>Live(x) && x.NameId==site.EnemyId && Eligible(x,local,combat) &&
                    Vector3.DistanceSquared(x.Position,local.Position)<=100*100)
                .MinBy(x=>Vector3.Distance(local.Position,x.Position)+3*(local.Level-x.Level));
            if (candidate==null)
            {
                if (combat) return Pause("Unexpected enemy during travel. Resolve combat before resuming.");
                if (MapPoint(site) is not {} point) return Unavailable("Cannot verify the camp's map.");
                if (Horizontal(local.Position,point)>28) return Navigate(local.Position,point,false,now);
                Halt();
                if (flags[Mounted]) return Dismount(now);
                if (arrivedAt==0) arrivedAt=now;
                return now-arrivedAt>45000 ? Unavailable("No eligible "+site.Enemy+" after 45 seconds.") :
                    Running($"Waiting for an unclaimed {site.Enemy} near ({site.X}, {site.Y}).");
            }
            Halt();
            mobName=candidate.NameId;
            mobId=candidate.GameObjectId;
            targetAt=now;
            return Running($"Approaching Lv. {candidate.Level} {site.Enemy}.");
        }
        if (s.Objects.SearchById(mobId) is not IBattleNpc mob || mob.Address==0 || mob.NameId!=mobName)
            return Unavailable("The leveling target disappeared without a verified defeat.");
        if (mob.IsDead || mob.CurrentHp==0)
        {
            Halt();
            if (!issuedAttack) return Unavailable("Target was defeated before our attack.");
            killAt=now;
            return Running("Checking Blue Mage XP after the defeat.");
        }
        if (!Live(mob) || !LevelRoutes.InBand(local.Level,mob.Level) || ((NativeEnemy*)mob.Address)->FateId!=0)
            return Unavailable("Leveling target is no longer eligible.");
        if (combat && s.Objects.OfType<IBattleNpc>().Any(x=>x.GameObjectId!=mobId && Live(x) &&
            x.StatusFlags.HasFlag(StatusFlags.InCombat) && Attacking(x,local)))
            return Pause("Additional enemy detected. Resolve combat before continuing.");
        bool ours=Attacking(mob,local);
        if (!combat && !issuedAttack && !Eligible(mob,local,false))
            return Unavailable("Another player engaged the target.");
        if (combat && !ours)
            return issuedAttack && now-pullAt<4000 ? Running("Confirming the enemy target.") :
                Pause("Cannot confirm ownership of this encounter.");
        if (engaged && !combat) return Unavailable("The enemy disengaged.");
        if (ours && combat && !engaged) { engaged=true; engagedAt=now; }
        if (!combat && issuedAttack)
        {
            if (now-pullAt<6500) return Running("Checking the opening attack.");
            if (pullCount>=3 || !Eligible(mob,local,false) || mob.CurrentHp!=mob.MaxHp)
                return Unavailable("The opening attack did not engage an unclaimed target.");
            issuedAttack=false;
        }
        if (!combat && now-targetAt>65000) return Unavailable("Could not reach the target in time.");
        if (FieldRecovery(now,combat) is {} approachRecovery) return approachRecovery;
        float distance=Vector3.Distance(local.Position,mob.Position)-local.HitboxRadius-mob.HitboxRadius;
        if (combat && ours && distance>24.5f) BlockedShot(now);
        if (RecoverAim(local,mob,0,combat,ours,now,!combat && pullCount>adjustedPull) is {} correction)
            return correction;
        if (!combat && (distance>20 || flags[InFlight] && Math.Abs(local.Position.Y-mob.Position.Y)>3f))
            return Navigate(local.Position,mob.Position,true,now);
        if (endpoint.HasValue || query!=null) { Halt(); return Running("Stopping in casting range."); }
        if (flags[Mounted]) return Dismount(now);
        if (flags[InFlight]) return Running("Waiting to land.");
        return LevelCombat(local,mob,distance,now);
    }

    private static bool Attacking(IBattleNpc enemy,IPlayerCharacter local) =>
        enemy.TargetObjectId==local.GameObjectId || enemy.TargetObjectId==local.EntityId;

    private static unsafe bool Eligible(IBattleNpc enemy,IPlayerCharacter local,bool combat)
    {
        var actor=(NativeEnemy*)enemy.Address;
        if (actor==null || actor->FateId!=0 || enemy.StatusFlags.HasFlag(StatusFlags.Friend)) return false;
        if (combat) return Attacking(enemy,local) && LevelRoutes.InBand(local.Level,enemy.Level);
        return LevelRoutes.OpenTarget(local.Level,enemy.Level,actor->FateId,
            actor->CombatTagType!=0 && actor->CombatTaggerId.Id is not (0 or 0xE0000000),
            enemy.StatusFlags.HasFlag(StatusFlags.InCombat),enemy.CurrentHp==enemy.MaxHp,
            enemy.TargetObjectId,enemy.StatusFlags.HasFlag(StatusFlags.Friend));
    }

    private HuntResult LevelCombat(IPlayerCharacter local,IBattleNpc mob,float distance,long now)
    {
        if (s.Targets.Target?.GameObjectId!=mobId)
        {
            if (selected) return Pause("The selected leveling target changed.");
            s.Targets.Target=mob;
            selected=true;
            return Running("Selecting "+mob.Name.TextValue+".");
        }
        selected=true;
        int hp=(int)(local.CurrentHp*100L/Math.Max(1u,local.MaxHp));
        if (!engaged && (hp<85 || local.CurrentMp<1000))
        {
            if (recoveryAt==0) recoveryAt=now;
            return now-recoveryAt>45000 ? Pause("HP or MP did not recover. Check your gear.") :
                Running("Recovering HP and MP before the next pull.");
        }
        if (engaged && now-engagedAt>120000) return Pause("Fight timed out. Check your equipment and resolve combat.");
        if (engaged && hp<=65)
        {
            uint heal=FieldCombat.Restore(hp,local.CurrentMp,Equipped(PomCure),Equipped(WhiteWind),
                Equipped(FieldCombat.Rehydration));
            if (heal!=0 && Cast(heal,local.GameObjectId,now)) return Running("Healing during leveling.");
            if (hp<32 && heal==0) return Pause("Critical HP without an available heal. Take control.");
            if (heal!=0) return Running("Waiting for the healing action.");
        }
        if (distance>24.5f) return Running("Waiting for the enemy to come within range.");
        if (!Equipped(WaterCannon)) return Pause("Water Cannon was removed from the active set.");
        if (!issuedAttack)
        {
            openingLevel=local.Level;
            openingXp=s.Player.GetClassJobExperience(s.Player.ClassJob.Value);
            if (openingXp<0) return Pause("Blue Mage XP is unavailable.");
        }
        uint hit=FieldCombat.Damage(true,local.CurrentMp,mob.CurrentHp*100L>mob.MaxHp*30L,id=>Cast(id,mobId,now));
        if (hit==0) return Running("Waiting for a clear single-target attack.");
        if (!issuedAttack) pullCount++;
        issuedAttack=true;
        pullAt=now;
        return Running($"BLU {openingLevel} · {FieldCombat.Name(hit)} on Lv. {mob.Level} {mob.Name.TextValue}.");
    }

    private HuntResult CheckExperience(IPlayerCharacter local,bool combat,long now)
    {
        int xp=s.Player.GetClassJobExperience(s.Player.ClassJob.Value);
        var state=LevelRoutes.Outcome(openingLevel,openingXp,local.Level,xp,issuedAttack,killAt!=0,combat,now-killAt);
        return new(state,state switch
        {
            Activity.Learned=>$"Blue Mage reached level {local.Level}.",
            Activity.Attempt=>$"Defeated {levelSite!.Enemy} · +{xp-openingXp:N0} XP.",
            Activity.Paused=>"Combat or XP data changed after the kill. Check your character.",
            Activity.Unavailable=>"Defeat recorded without a verified Blue Mage XP gain.",
            _=>"Waiting for Blue Mage XP and the end of combat."
        });
    }
}
