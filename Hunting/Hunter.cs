using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;
using static SentinelAzure.HuntRules;

namespace SentinelAzure;

// One bounded attempt. The queue owns retry limits and alternate sources.
internal sealed partial class Hunter(Services services) : IDisposable
{
    private readonly Services s=services;
    private string active="", enemyKey="";
    private uint zone,origin,mobName;
    private ulong owner,mobId;
    private long started,teleportAt,arrivedAt,missingAt,targetAt,killAt,probeAt,scanAt;
    private bool arrived,selected,teacherDefeated;
    internal string? CompanionMiss {get;private set;}
    internal int? CompanionLearned {get;private set;}
    private readonly Dictionary<uint,bool> enemyNames=[];

    internal bool Supports(AzureSource source) => CanHunt(source) || NearbySpawn(source);

    public void Dispose() => Stop();

    internal void Stop()
    {
        try { ClearDefense(); Halt(); }
        catch (Exception e) { s.Log.Warning("Azure could not confirm a route stop ({Reason}).",e.GetType().Name); }
        active=enemyKey=abilityKey="";
        owner=mobId=0;
        zone=origin=mobName=lastSequence=expectedId=0;
        started=teleportAt=arrivedAt=missingAt=targetAt=killAt=probeAt=scanAt=0;
        actionAt=pullAt=buffAt=engagedAt=queryAt=movedAt=nextRoute=waitingMesh=dismountAt=0;
        arrived=selected=engaged=observed=issuedAttack=waitingAddle=triedMount=awaitingMount=byAir=false;
        pullCount=shots=interruptions=autoStops=0;
        stance=Stance.Hold;
        positionAt=settleUntil=moves=0;
        ResetAim();
        ResetWamoura();
        ResetHinterlands();
        matches.Clear();
        lockedFate=0;
        companion=null;
        companionObserved=teacherDefeated=false;
        companionMatches.Clear();
        primaryAt=0;
        scanProof.Reset();
        enemyNames.Clear();
    }

    private static HuntResult Running(string msg) => new(Activity.Running,msg);
    private static HuntResult Pause(string msg) => new(Activity.Paused,msg);
    private static HuntResult Unavailable(string msg) => new(Activity.Unavailable,msg);
    private static HuntResult Blocked(string msg) => new(Activity.Blocked,msg);

    private string? Conflict()
    {
        if (ControllerConflict() is {} conflict) return conflict;
        if (Loaded("Lifestream") && Call<bool>("Lifestream.IsBusy")) return "Another trip is active in Lifestream.";
        if (OtherMovement()) return "Another controller has a navigation route.";
        return null;
    }

    // The arena movement and travel controllers track their own destinations.
    // Probe competing combat and quest providers without cancelling our path.
    internal string? ControllerConflict(bool ownAutoDuty=false)
    {
        if (Loaded("BossMod") && Loaded("BossModReborn")) return "Load only one BossMod provider.";
        if (Loaded("BossMod") && (Call<bool>("BossMod.Rotation.IsAutorotationActive") ||
            Call<bool>("BossMod.AI.IsEnabled") || Call<bool>("BossMod.Rotation.IsAutoTargetActive")))
            return "Disable BossMod AI, autorotation and auto-targeting before continuing.";
        if (Loaded("BossModReborn")) return "Unload BossMod Reborn. Exclusive control cannot be verified.";
        if ((Loaded("RotationSolver") || Loaded("RotationSolverReborn")) &&
            Call<bool>("RotationSolverReborn.AutorotationActive")) return "Turn off Rotation Solver autorotation before resuming.";
        if (Loaded("WrathCombo") && Call<bool>("WrathCombo.GetAutoRotationState"))
            return "Turn off Wrath Combo autorotation before resuming.";
        if (Loaded("Questionable") && Call<bool>("Questionable.IsRunning")) return "Pause Questionable first.";
        if (!ownAutoDuty && Loaded("AutoDuty") && !Call<bool>("AutoDuty.IsStopped")) return "Stop AutoDuty first.";
        return null;
    }

    private uint ResolveZone(AzureSource source)
    {
        if (source.TerritoryId!=0) return source.TerritoryId;
        string key=Key(source.Location);
        var ids=s.Data.GetExcelSheet<TerritoryType>(Dalamud.Game.ClientLanguage.English)
            .Where(t=>t.Map.RowId>0 && t.PlaceName.RowId!=0 &&
                Key(t.PlaceName.Value.Name.ExtractText())==key && t.TerritoryIntendedUse.RowId==1)
            .Select(t=>t.RowId).Distinct().Take(2).ToArray();
        return ids.Length==1?ids[0]:0;
    }

    private bool Matches(IBattleNpc npc,AzureSource source)
    {
        if (source.EnemyId!=0) return npc.NameId==source.EnemyId;
        if (npc.NameId==0 || enemyKey.Length==0) return false;
        if (enemyNames.TryGetValue(npc.NameId,out bool match)) return match;
        var row=s.Data.GetExcelSheet<BNpcName>(Dalamud.Game.ClientLanguage.English).GetRowOrDefault(npc.NameId);
        return enemyNames[npc.NameId]=row.HasValue && Key(row.Value.Singular.ExtractText())==enemyKey;
    }

    private static bool Live(IBattleNpc m) =>
        m.Address!=0 && m.BattleNpcKind==BattleNpcSubKind.Combatant && !m.IsDead &&
        m.CurrentHp>0 && m.IsTargetable && m.GameObjectId is not (0 or 0xE0000000);

    private IBattleNpc? Find(AzureSource source,IPlayerCharacter local,bool combat,int number)
    {
        return s.Objects.OfType<IBattleNpc>().Where(x=>Live(x) && Matches(x,source) &&
            Vector3.DistanceSquared(local.Position,x.Position)<=105*105 &&
            (combat ? Attacking(x,local) : !x.StatusFlags.HasFlag(StatusFlags.InCombat) &&
                x.CurrentHp==x.MaxHp && x.TargetObjectId is 0 or 0xE0000000) &&
            ValidFieldActor(source,x,local,true))
            .MinBy(x=>
            {
                float distance=Vector3.Distance(local.Position,x.Position)-local.HitboxRadius-x.HitboxRadius;
                // For a ranged opener, choose a different enemy if one can
                // already be tagged from the required distance.
                return !combat && AtRange(number) && distance<8 ? 110f : distance;
            });
    }

    internal HuntResult Tick(AzureSpell spell,AzureSource source,Progress progress,bool allowTeleport,int maxGil,
        IReadOnlyCollection<int>? requested=null)
    {
        HuntResult result;
        try
        {
            result=Update(spell,source,progress,allowTeleport,maxGil,Environment.TickCount64,requested);
            if (result.State is Activity.Blocked or Activity.Attempt or Activity.Unavailable &&
                s.Condition[InCombat])
                result=Pause("Combat is still active. "+result.Message);
        }
        catch (Exception ex)
        {
            s.Log.Warning("Azure hunt paused on a game or IPC read ({Reason}).",ex.GetType().Name);
            result=Pause("Game or provider check failed. Verify the Plugins page and resume when safe.");
        }
        (CompanionMiss,CompanionLearned)=FieldSources.Review(result.State,companion,progress,
            companionObserved,teacherDefeated && observed && issuedAttack,scanProof.Fresh);
        if (result.State!=Activity.Running) Stop();
        return result;
    }

    private unsafe HuntResult Update(AzureSpell spell,AzureSource site,Progress p,bool allowTeleport,int maxGil,long now,
        IReadOnlyCollection<int>? requested)
    {
        var flags=s.Condition;
        if (started==0) started=now;
        if (now-started>420000) return Unavailable("This source exceeded the seven-minute travel and combat limit.");
        if (flags[LoggingOut]) return Pause("Signed out during spell farming.");
        if (active!="" && active!=site.Id) return Pause("The active source changed. Review the route.");
        if (flags[BetweenAreas] || flags[BetweenAreas51] || !s.Client.IsLoggedIn || !s.Player.IsLoaded ||
            s.Objects.LocalPlayer is not {Address:not 0} local || !p.Valid || s.Client.TerritoryType==0)
        {
            if (endpoint.HasValue || query!=null) Halt();
            if (missingAt==0) missingAt=now;
            return now-missingAt>100000 ? Pause("The character did not finish loading.") : Running("Waiting for the zone and character.");
        }
        missingAt=0;
        if (s.Player.ContentId==0 || owner!=0 && owner!=s.Player.ContentId)
            return Pause("Character changed during the hunt.");
        if (local.IsDead || local.CurrentHp==0) return Pause("Defeated. Revive and resume when ready.");
        if (!p.OnBlue || s.Player.ClassJob.RowId!=36 || s.Client.IsPvP || s.Player.IsLevelSynced ||
            flags[BoundByDuty] || flags[BoundByDuty56] || flags[BoundByDuty95] || flags[RolePlaying])
            return Pause("Field hunting requires an unsynced Blue Mage outside duties and PvP.");
        if (flags[Occupied] || flags[TradeOpen] || flags[OccupiedInEvent] || flags[OccupiedInCutSceneEvent] || flags[WatchingCutscene] ||
            flags[OccupiedInQuestEvent] || flags[Crafting] || flags[Gathering] || flags[OccupiedSummoningBell] ||
            flags[RidingPillion] || flags[Swimming] || flags[Diving] || s.Gui.GetAddonByName("SelectYesno").IsVisible ||
            s.Gui.GetAddonByName("ContentsFinderConfirm").IsVisible)
            return Pause("Finish the current activity or confirmation and resume the hunt.");
        bool combat=flags[InCombat];
        bool learned=p.Learned.Contains(spell.Number);
        if (learned)
        {
            // The unlock can arrive a few frames before the combat flag clears.
            if (!combat && (!companionObserved || !issuedAttack))
                return new(Activity.Learned,"Spellbook confirmed "+spell.Name+".");
            if (killAt==0) { Halt(); fieldEvasion?.Halt(); killAt=now; }
            if (!teacherDefeated && s.Objects.SearchById(mobId) is IBattleNpc dead &&
                dead.Address!=0 && dead.NameId==mobName && dead.IsDead && dead.CurrentHp==0)
                teacherDefeated=true;
            return CheckLearning(spell.Number,combat,true,now,p);
        }
        if (s.Party.Length>1 || s.Party.IsAlliance) return Pause("Leave the party before solo spell learning.");
        var ui=UIState.Instance();
        if (ui==null) return Pause("Game UI is unavailable.");
        if (ui->Buddy.CompanionInfo.TimeLeft>0) return Pause("Dismiss your companion to avoid an early kill.");
        if (p.Durability==0) return Pause("Repair gear before hunting.");
        if (active=="")
        {
            if (!Supports(site)) return Blocked("This source needs a different learning strategy.");
            if (combat) return Pause("Resolve current combat before starting a hunt.");
            if (site.Level>local.Level) return Blocked("This target is above the current Blue Mage level.");
            if (!Equipped(WaterCannon)) return Blocked("Equip Water Cannon before hunting.");
            if (Threshold(spell.Number)>0 && !Equipped(Missile) && !Equipped(HuntPosition.TailScrew))
                return Blocked("Equip Missile or Tail Screw for controlled enemy HP reduction.");
            if (spell.Number==57 && !Equipped(Bristle)) return Blocked("Equip Bristle for Eerie Soundwave.");
            owner=s.Player.ContentId;
            active=site.Id;
            zone=ResolveZone(site);
            origin=s.Client.TerritoryType;
            if (zone==0) return Blocked("The field territory is missing or ambiguous.");
            enemyKey=Key(site.Enemy);
            abilityKey=Key(string.IsNullOrWhiteSpace(site.Ability)?spell.Name:site.Ability);
            expectedId=site.ActionId;
            companion=FieldSources.Companion(spell.Number,site,p,requested);
            if (expectedId==0 && abilityKey.Length==0) return Blocked("No verifiable enemy ability.");
        }
        if (flags[Mounting] || flags[Mounting71] || flags[MountOrOrnamentTransition] ||
            flags[Jumping] || flags[Jumping61] || flags[BeingMoved]) return Running("Waiting for movement to settle.");
        if (!flags[Mounted]) dismountAt=0;
        if (now>=probeAt && (teleportAt==0 || arrived))
        {
            probeAt=now+650;
            if (Conflict() is { } reason) return Pause(reason);
        }
        if (s.Client.TerritoryType!=zone) return Travel(site,allowTeleport,maxGil,now);
        if (!arrived && Hinterlands.Poroggo(site) && EnterHinterlands(now) is {} transit) return transit;
        if (!arrived)
        {
            if (origin!=zone && teleportAt==0) return Pause("An unexpected zone change interrupted the hunt.");
            if (teleportAt!=0 && Loaded("Lifestream") && Call<bool>("Lifestream.IsBusy"))
                return now-teleportAt>90000 ? Pause("Arrival could not be verified.") : Running("Waiting for Lifestream to finish.");
            arrived=true;
            probeAt=dismountAt=0;
            return Running("Arrived in "+site.Location+". Checking enemies.");
        }
        if (killAt!=0) return CheckLearning(spell.Number,combat,learned,now,p);
        if (mobId==0 && FieldRecovery(now,combat) is {} travelRecovery) return travelRecovery;
        stable=fieldMotion.Sample(local.Position,now,endpoint.HasValue || query!=null ||
            fieldEvasion?.OwnsPath()==true || flags[Mounted] || flags[InFlight]);
        int trigger=companion==null ? spell.Number : FieldSources.PositionSpell(spell.Number,observed,companionObserved,
            engaged ? now-engagedAt : 0);
        if (spell.Number==73) return Wamoura(site,local,combat,now);
        if (mobId==0)
        {
            if (scanAt>now && !combat && !RouteChanged) return Running("Searching for "+site.Enemy+".");
            scanAt=now+350;
            var candidate=Find(site,local,combat,trigger);
            if (candidate==null)
            {
                if (combat) return Pause("Unexpected combat. Resolve it before resuming.");
                if (site.Kind=="Fate") return Unavailable("The verified local spawn is no longer available.");
                var point=MapPoint(site);
                if (point is { } goal && Horizontal(local.Position,goal)>30f)
                    return Navigate(local.Position,goal,false,now);
                Halt();
                if (flags[Mounted]) return Dismount(now);
                if (arrivedAt==0) arrivedAt=now;
                if (now-arrivedAt>45000) return Unavailable("No eligible "+site.Enemy+" after 45 seconds.");
                return Running(point==null?"Approach "+site.Enemy+" in "+site.Location+".":"Waiting for an unclaimed "+site.Enemy+".");
            }
            Halt();
            targetAt=now;
            mobName=candidate.NameId;
            mobId=candidate.GameObjectId;
            lockedFate=EventId(candidate);
            Observe(candidate,local,true);
            return Running("Found "+site.Enemy+".");
        }
        if (s.Objects.SearchById(mobId) is not IBattleNpc mob || mob.Address==0 || mob.NameId!=mobName)
            return Unavailable("Target disappeared without a confirmed defeat.");
        bool targetingUs=mob.TargetObjectId==local.GameObjectId || mob.TargetObjectId==local.EntityId;
        if (!observed || companion!=null && !companionObserved)
        {
            Observe(mob,local,!engaged && !targetingUs && !(combat && pullCount>0));
            if (observed && primaryAt==0) primaryAt=now;
        }
        if (mob.IsDead || mob.CurrentHp==0)
        {
            Halt();
            fieldEvasion?.Halt();
            if (!engaged) return Unavailable("The enemy was defeated before engagement.");
            teacherDefeated=true;
            killAt=now;
            return Running("Checking the spellbook after the defeat.");
        }
        // Addle has a 90-second recast. Allow one full cooldown between
        // enemies for characters with no other safe ranged pull.
        if (!engaged && now-targetAt>(waitingAddle?105000:60000))
            return Unavailable("Engagement timed out. Check range and pulling spells.");
        if (!ValidFieldActor(site,mob,local,false))
            return Unavailable("The target, event or ownership changed before the spell was verified.");
        if (!combat && mob.StatusFlags.HasFlag(StatusFlags.InCombat))
        {
            if (endpoint.HasValue || query!=null) Halt();
            stance=Stance.Hold;
            return targetingUs || now<pullAt ? Running("Confirming the pull.") : Unavailable("Another player engaged this enemy.");
        }
        if (!combat && !targetingUs && mob.TargetObjectId is not (0 or 0xE0000000))
            return Unavailable("Another player has the enemy's attention.");
        if (selected && s.Targets.Target?.GameObjectId!=mobId)
            return Pause("The selected target changed during the hunt.");
        if (FieldRecovery(now,combat) is {} approachRecovery) return approachRecovery;
        if (selected && PreventAutos(now) is {} autos) return autos;
        if (combat && !flags[Mounted] && !flags[InFlight])
        {
            if (targetingUs && !engaged) { engaged=true; engagedAt=now; }
            if (engaged && AvoidField(local,mob,now) is {} evade) return evade;
            if (Defend(local,now) is {} defense) return defense;
        }
        if (engaged && !targetingUs && (mob.TargetObjectId==mob.GameObjectId || mob.TargetObjectId==mob.EntityId))
        {
            if (endpoint.HasValue || query!=null) StopFieldApproach();
            return now-engagedAt>120000 ? Pause("The teacher did not return to combat.") :
                Running("Waiting for the teacher’s self-cast to finish.");
        }
        var distance=Vector3.Distance(local.Position,mob.Position)-mob.HitboxRadius-local.HitboxRadius;
        bool retryPull=!combat && !engaged && pullCount>adjustedPull && pullCount<3 && now>=pullAt &&
            mob.CurrentHp==mob.MaxHp;
        if (RecoverAim(local,mob,trigger,combat,targetingUs,now,retryPull) is {} correction)
            return correction;
        if (stance==Stance.Hold && !combat && !engaged && (distance>20 || flags[InFlight] && Math.Abs(local.Position.Y-mob.Position.Y)>3f))
            return Navigate(local.Position,mob.Position,true,now);
        if (stance==Stance.Hold && (endpoint.HasValue || query!=null)) { Halt(); return Running("Stopping movement near the target."); }
        if (flags[Mounted]) return Dismount(now);
        if (flags[InFlight]) return Running("Waiting to land.");
        if (!combat && !engaged && (local.CurrentHp*100L<local.MaxHp*75L || local.CurrentMp<1000))
            return Running("Recovering HP and MP before the pull.");
        bool waitSecond=companion!=null && observed && !companionObserved &&
            (FieldSources.WaitForSecond(observed,companionObserved,now-primaryAt,now-engagedAt) ||
                mob.IsCasting && MatchCompanion(mob.CastActionId));
        if (Position(mob,local,trigger,distance,combat,targetingUs,now,waitSecond) is {} moving) return moving;
        return Combat(mob,local,spell,distance,now,trigger,waitSecond);
    }

    private readonly FieldScanProof scanProof=new();

    private HuntResult CheckLearning(int number,bool combat,bool learned,long now,Progress progress)
    {
        bool fresh=scanProof.Sample(progress,combat);
        var outcome=AfterKill(learned,combat,now-killAt,VerifiedFight(number,observed,issuedAttack,pullCount));
        if (outcome==Activity.Learned && teacherDefeated && companionObserved && !fresh && now-killAt<5000)
            return Running("Primary spell learned. Verifying the second lesson.");
        if (outcome==Activity.Attempt && !fresh)
            return now-killAt>15000 ? Unavailable("The spellbook did not refresh after the defeat.") :
                Running("Waiting for two new spellbook scans after combat.");
        return new(outcome,outcome switch
        {
            Activity.Learned=>"Spellbook confirmed the new spell.",
            Activity.Attempt=>"Enemy ability and defeat verified. The spell is still missing.",
            Activity.Unavailable=>observed ? "Teacher defeated without a verified finishing attack." :
                "Teacher defeated before its required action was confirmed.",
            Activity.Paused=>"Combat is still active after the defeat.",
            _=>"Waiting for the spellbook to update."
        });
    }
}
