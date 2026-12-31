using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using NativeActor=FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara;
using NativeCharacter=FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using NativeObject=FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace SentinelAzure;

// One live actor, one spell and a fresh action response. The initial snapshot
// may contain an earlier cast, including one left over from a previous pull.
internal sealed class TeacherWatch(ulong actor,int number)
{
    internal ulong Actor=>actor;
    internal int Number=>number;
    internal bool Observed {get;private set;}
    internal bool Engaged {get;set;}
    internal bool Defeated {get;private set;}
    private uint sequence,newest;
    private readonly HashSet<ulong> eggs=[];
    private long calmSince;
    private int scans;
    private Progress? last;

    internal void Read(ulong from,uint seq,uint action,uint alternate,bool baseline,Func<uint,bool> teaches)
    {
        if (from!=actor || actor is 0 or 0xE0000000 || seq==0) return;
        if (!baseline && HuntRules.Effect(actor,from,seq,sequence,action,alternate,teaches))
            Observed=true;
        if (HuntRules.Later(seq,newest)) newest=seq;
    }

    // Advance after the whole sample. The newest event can appear before a
    // slightly older teaching action in the same incoming effect buffer.
    internal void EndSample()=>sequence=newest;

    internal bool CanFinish(ulong id,bool matches,bool alive,bool targetable,bool fighting) =>
        actor!=0 && id==actor && matches && Observed && Engaged && !Defeated && alive && targetable && fighting;

    internal static bool Egg(uint name,uint id)=>name==2267 && id is 0x8F7 or 0x8F8;
    internal void TriedEgg(ulong id)=>eggs.Add(id);

    // The Vangob starts using Drill Cannons below half health. A fixed
    // single 1000-HP step gives a strict upper bound independent of gear.
    internal static bool ChipVangob(uint hp,uint maximum,bool equipped,bool casting,bool clear) =>
        equipped && !casting && clear && hp>1000 && hp<=maximum && hp*2L>=maximum;
    internal static bool ReadyToFinish(bool first,bool? second,long delayLeft) =>
        first && second!=false && delayLeft<=0;

    internal static int Shot(ISet<int> equipped,uint mp,bool interruptAdd)
    {
        if (interruptAdd && equipped.Contains(24)) return 24;
        if (mp<1400 && equipped.Contains(17)) return 17;
        return equipped.Contains(63)?63:1;
    }

    // Lower values go first. Only exact encounter-specific adds can be hit
    // without a direct attack on the player. Never switch to another teacher.
    internal int Priority(ulong id,uint name,uint type,bool teacher,bool attacking,bool bossAlive)
    {
        if (teacher || id==actor || id is 0 or 0xE0000000) return -1;
        if (Egg(name,type))
            return number==4 && bossAlive && Engaged && !Observed && (eggs.Contains(id) || eggs.Count<2)
                ? eggs.Contains(id)?0:1 : -1;
        if (bossAlive && number==15 && (name,type) is (1550,0x3A3) or (2180,0x8D5))
            return -1; // Tonberry deaths increase the King's damage.
        if (number==19 && (name,type)==(2655,0xAF0)) return -1;
        if (Engaged && bossAlive && (number,name,type) is (45,1186,0xD0) or (47,2833,0xBAD)) return 0;
        if (number==28 && bossAlive && Engaged && Observed)
        {
            if ((name,type)==(1536,0x4B10)) return 0;
            if ((name,type)==(1535,0x4B0F)) return 1;
        }
        if (Engaged && bossAlive && (number,name,type) is
            (9,2266,0x8F0) or (9,2513,0x8F1) or (38,3092,0xDCB) or (19,2654,0xAE8) or (2,2654,0xAED)
            or (43,1383,0x428) or (16,427,0x112))
            return 0;
        return attacking?2:-1;
    }

    internal void Death(ulong id,bool matches,bool dead,uint hp)
    {
        if (Engaged && actor==id && matches && dead && hp==0) Defeated=true;
    }

    internal void Completion(DungeonTeacher teacher,uint duty,uint territory)
    {
        // Restrict the cutscene fallback to identified final bosses.
        if (Engaged && Observed && teacher.Number==number && teacher.DutyId==duty &&
            teacher.TerritoryId==territory && (number,duty) is (2,20) or (9,17) or
            (15,10) or (27,14) or (28,5) or (33 or 34,12) or (37,28) or (50,36))
            Defeated=true;
    }

    internal Activity AfterFight(Progress p,long now,bool combat)
    {
        if (combat || !p.Valid || !p.OnBlue)
        {
            calmSince=0;
            scans=0;
            last=p;
            return Activity.Running;
        }
        if (p.Learned.Contains(number)) return Activity.Learned;
        if (!Defeated) return Activity.Running;
        if (calmSince==0)
        {
            calmSince=now;
            last=p;
        }
        else if (!ReferenceEquals(last,p))
        {
            last=p;
            if (++scans>=2 && now-calmSince>=6000) return Activity.Attempt;
        }
        return Activity.Running;
    }
}

internal static class TeacherApproach
{
    // A teaching spell may require melee. Once learned from the cast, only
    // move if we need a clear shot, leaving room for the teacher to move.
    internal static float Range(float preferred,bool observed)=>observed?23:preferred;
    internal static bool Needed(float gap,float range,bool clear)=>!clear || !(gap<=range);
    internal static Vector3? Goal(Vector3 here,Vector3 target,float radii,float range,bool clear,int attempt)
    {
        if (!(radii is >0 and <=18 && range is >=1 and <=23 &&
            Math.Abs(here.Y-target.Y)<=3 && Vector3.Distance(here,target)<=radii+31)) return null;
        var dir=here-target;
        dir.Y=0;
        if (dir.LengthSquared()<.01f) return null;
        dir=Vector3.Normalize(dir);
        float gap=Math.Max(.6f,range-.9f);
        float start=Vector3.Distance(here,target)-radii;
        if (start>24) return target+dir*(radii+18);
        if (!clear)
        {
            // A wall can block the spell even after reaching its range.
            // Try a closer waypoint, then a small lateral offset if needed.
            gap=Math.Min(gap,2);
            if (Vector3.Distance(here,target)<=radii+gap+1)
                dir=Vector3.Transform(dir,Quaternion.CreateFromAxisAngle(Vector3.UnitY,attempt%2==0?.75f:-.75f));
        }
        return target+dir*(radii+gap);
    }
    // A loaded, exact opening boss may be farther away than the normal
    // engagement radius. Follow only a short, validated prefix of the mesh
    // route, then re-read the actor and the path before moving farther.
    internal static List<Vector3>? Prefix(Vector3 here,Vector3 target,List<Vector3> path)
    {
        if (path.Count is 0 or >128 || !(Vector3.Distance(path[^1],target)<=3) ||
            !(Vector3.Distance(here,target) is >30 and <=75)) return null;
        var result=new List<Vector3>();
        var previous=here;
        float budget=15;
        foreach (var point in path)
        {
            float length=Vector3.Distance(previous,point);
            if (!float.IsFinite(length)) return null;
            if (length<.01f) continue;
            if (length>=budget)
            {
                result.Add(Vector3.Lerp(previous,point,budget/length));
                break;
            }
            result.Add(point);
            previous=point;
            budget-=length;
        }
        return result.Count!=0 && Vector3.Distance(result[^1],target)+5<Vector3.Distance(here,target) &&
            HuntPosition.ShortPath(here,result[^1],result) ? result : null;
    }
    internal static bool Safe(Vector3 here,Vector3 goal,List<Vector3> path,
        IEnumerable<(Vector3 Position,float Radius)> others)
    {
        if (!HuntPosition.ShortPath(here,goal,path) || Vector3.Distance(path[^1],goal)>.8f) return false;
        foreach (var (point,radius) in others)
        {
            var previous=here;
            foreach (var p in path)
            {
                if (!HuntPosition.Clear(previous,p,point,3+radius)) return false;
                previous=p;
            }
        }
        return true;
    }
    internal static bool Owns(Vector3[]? sent,List<Vector3> path)=>
        sent is {Length:>0} && HuntRules.Owns(sent[^1],path) && HuntPosition.Owned(sent,path);
}

// AutoDuty has relinquished the route. Only a short, verified approach to
// the locked teacher is allowed. The dungeon driver owns entry and exit.
internal sealed unsafe class TeacherEncounter(Services s) : IDisposable
{
    private readonly Hunter controller=new(s);
    private readonly StageMotion motion=new();
    private readonly DungeonEvasion evasion=new(s);
    private TeacherWatch? watch,second;
    private long settleUntil;
    internal bool Synced {get;set;}
    internal bool OwnedPause {get;set;}
    internal DungeonTeacher? Companion {get;set;}
    private readonly HashSet<int> witnessed=[];
    internal bool Witnessed(int number)=>witnessed.Contains(number);
    private ulong owner;
    private string sourceId="";
    private long started,missing,disengaged,nextCast,nextProbe;
    private int autoStops;
    private DungeonTeacher? boundTeacher;
    internal bool Active=>watch!=null;
    private Task<List<Vector3>>? query;
    private CancellationTokenSource? cancel;
    private Vector3[]? sent;
    private Vector3 origin,goal,anchor;
    private long movingAt;
    private int approaches;
    private bool continuing,openingStep;
    private bool Moving=>query!=null || sent!=null;
    private bool Navigator=>s.Nav.Compatible;
    private bool ForeignRoute()=>s.Nav.Busy && !s.Nav.Owns ||
        s.Nav.Owns && !evasion.OwnsPath() &&
        !TeacherApproach.Owns(sent,s.Nav.Waypoints.ToList());

    private void Halt()
    {
        var mine=sent;
        sent=null;
        query=null;
        cancel?.Cancel();
        cancel?.Dispose();
        cancel=null;
        if (mine!=null && Navigator && s.Nav.Owns &&
            TeacherApproach.Owns(mine,s.Nav.Waypoints.ToList()))
            s.Nav.Stop();
    }

    private HuntResult? Approach(Vector3 here,float radii,float range,bool clear,IBattleNpc boss,
        IBattleNpc[] mobs,long now)
    {
        if (!TeacherApproach.Needed(Vector3.Distance(here,boss.Position)-radii,range,clear))
            return Moving ? Wait("Stopping in range of the teacher.") : null;
        if (mobs.Any(x=>x.IsCasting && Vector3.Distance(x.Position,here)<32))
            return Wait("Holding the approach while the enemy casts.");
        if (!Navigator || !s.Nav.IsReady) return Pause("A ready MappingTheRealm is needed to approach the teacher.");
        if (ForeignRoute()) return Pause("Another route took over during the teacher approach.");
        if (Moving && now-movingAt>8500) return Pause("The short approach to the teacher timed out.");
        if (Moving && Vector3.Distance(boss.Position,anchor)>2) return Wait("Rechecking the moving teacher.");
        var others=mobs.Where(x=>x.GameObjectId!=boss.GameObjectId && x.IsTargetable &&
            !x.StatusFlags.HasFlag(StatusFlags.Friend) && !TeacherWatch.Egg(x.NameId,x.BaseId))
            .Select(x=>(x.Position,x.HitboxRadius));
        if (sent!=null)
        {
            if (!s.Nav.Owns) return Wait("Checking range after the teacher approach.");
            var path=s.Nav.Waypoints.ToList();
            if (!TeacherApproach.Owns(sent,path)) return Pause("The approach path changed ownership.");
            if (!TeacherApproach.Safe(here,goal,path,others)) return Wait("An enemy crossed the approach.");
            continuing=true;
            return Wait("Moving into learning range.");
        }
        if (query==null)
        {
            if (++approaches>6) return Pause("Unable to secure a clear approach to the selected teacher.");
            openingStep=boundTeacher?.DutyId is 56 or 74 or 77 or 93 or 112 &&
                Vector3.Distance(here,boss.Position)>radii+30 && !s.Condition[InCombat];
            var destination=openingStep ? boss.Position :
                TeacherApproach.Goal(here,boss.Position,radii,range,clear,approaches);
            if (destination is not {} aim) return Pause("The teacher is outside the safe approach area.");
            movingAt=now;
            origin=here;
            goal=aim;
            anchor=boss.Position;
            cancel=new();
            query=s.Nav.Calculate(here,goal,false,cancel.Token);
            _=query.ContinueWith(t=>{ _=t.Exception; },CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted,TaskScheduler.Default);
        }
        if (now-movingAt>4000) return Pause("The route to the teacher could not be verified in time.");
        if (!query.IsCompleted)
        {
            continuing=true;
            return Wait("Checking the approach to the teacher.");
        }
        if (!query.IsCompletedSuccessfully || query.Result is not {} route || Vector3.Distance(here,origin)>2)
            return Pause("No confirmed path to the selected teacher.");
        if (openingStep)
        {
            if (TeacherApproach.Prefix(here,goal,route) is not {} prefix)
                return Pause("No safe approach to the opening boss.");
            goal=prefix[^1];
            route=prefix;
        }
        if (!TeacherApproach.Safe(here,goal,route,others))
            return Pause("No short clear path to the selected teacher.");
        query=null;
        cancel?.Dispose();
        cancel=null;
        sent=route.ToArray();
        continuing=true;
        if (!s.Nav.Follow(route,false)) return Pause("MTR could not start movement. "+s.Nav.Status);
        return Wait(clear?"Approaching the selected teacher.":"Moving into line of sight.");
    }

    private void OnCompleted(Dalamud.Game.DutyState.IDutyStateEventArgs args)
    {
        if (boundTeacher is {} t) watch?.Completion(t,args.ContentFinderCondition.RowId,args.TerritoryType.RowId);
    }

    internal void Stop()
    {
        motion.Reset();
        try { Halt(); evasion.Halt(); }
        catch (Exception ex) { s.Log.Warning(ex,"Unable to verify the end of the teacher approach."); }
        approaches=0;
        if (boundTeacher!=null) s.Duty.DutyCompleted-=OnCompleted;
        boundTeacher=null;
        watch=second=null;
        settleUntil=0;
        owner=0;
        sourceId="";
        started=missing=disengaged=nextCast=nextProbe=0;
        autoStops=0;
    }
    public void Dispose() { Stop(); controller.Dispose(); }

    private static HuntResult Wait(string message)=>new(Activity.Running,message);
    private static HuntResult Pause(string message)=>new(Activity.Paused,message);

    internal HuntResult Tick(PlannedSpell plan,Progress p,long now)
    {
        HuntResult result;
        try
        {
            // Every branch other than an explicitly continued approach must
            // relinquish the path, including death, casting or a combat add.
            continuing=false;
            result=Update(plan,p,now);
            if (!continuing && Moving) Halt();
        }
        catch (Exception ex)
        {
            s.Log.Warning(ex,"Azure stopped the selected dungeon encounter.");
            result=Pause("Unable to verify the dungeon or its combat controls.");
        }
        if (result.State!=Activity.Running) Stop();
        return result;
    }

    private static bool Live(IBattleNpc npc) => npc.Address!=0 && npc.GameObjectId is not (0 or 0xE0000000) &&
        !npc.IsDead && npc.CurrentHp>0 && npc.BattleNpcKind is BattleNpcSubKind.Combatant or BattleNpcSubKind.BNpcPart;

    private static void Observe(TeacherWatch fight,DungeonTeacher lesson,IBattleNpc teacher,nint player,bool baseline)
    {
        if (fight.Observed || teacher.GameObjectId!=fight.Actor) return;
        var actor=(NativeActor*)teacher.Address;
        var cast=actor->GetCastInfo();
        if (cast!=null && cast->ResponseActionType==ActionType.Action)
            fight.Read(teacher.GameObjectId,cast->ResponseGlobalSequence,cast->ResponseActionId,
                cast->ResponseSpellId,baseline,lesson.Teaches);
        ReadEffects(actor);
        ReadEffects((NativeActor*)player);
        fight.EndSample();
        void ReadEffects(NativeActor* recipient)
        {
            var handler=recipient->GetActionEffectHandler();
            if (handler==null) return;
            foreach (ref var e in handler->IncomingEffects)
                if (e.ActionType==(byte)ActionType.Action)
                    fight.Read(e.Source.Id,e.GlobalSequence,e.ActionId,e.SpellId,baseline,lesson.Teaches);
        }
    }

    private HuntResult Update(PlannedSpell plan,Progress p,long now)
    {
        var source=plan.Pick.Source;
        int number=plan.Spell.Number;
        if (DungeonTeachers.Find(source) is not {Automatic:true} lesson || number is 10 or 41 ||
            lesson.Number!=number || lesson.SourceId!=source.Id || !source.Unrestricted ||
            lesson.TerritoryId!=source.TerritoryId || lesson.DutyId!=source.DutyId)
            return new(Activity.Unavailable,"No verified automatic encounter for this source.");
        if (!s.Framework.IsInFrameworkUpdateThread || !p.Valid || !p.OnBlue || !s.Player.IsLoaded ||
            !s.Client.IsLoggedIn || s.Player.ClassJob.RowId!=36 || s.Player.ContentId==0 || s.Client.IsPvP ||
            s.Objects.LocalPlayer is not {IsDead:false,Address:not 0,CurrentHp:>0} player ||
            started!=0 && (owner!=s.Player.ContentId || sourceId!=source.Id))
            return Pause("The character or selected spell changed.");
        if (s.Client.TerritoryType!=lesson.TerritoryId || s.Duty.ContentFinderCondition.RowId!=lesson.DutyId)
            return Pause("The selected teacher is in a different duty.");
        if (now-started>210000 && started!=0) return Pause("Encounter timed out. Check the teacher and its mechanics.");
        bool combat=s.Condition[InCombat];
        if (p.Learned.Contains(number) && !combat) return new(Activity.Learned,$"Spell #{number} confirmed in the spellbook.");
        if (watch is {} bound)
        {
            if (s.Objects.SearchById(bound.Actor) is IBattleNpc {Address:not 0} corpse)
                bound.Death(corpse.GameObjectId,lesson.Matches(corpse.NameId,corpse.BaseId),corpse.IsDead,corpse.CurrentHp);
            if (bound.AfterFight(p,now,combat)==Activity.Attempt)
                return new(Activity.Attempt,$"Defeated {source.Enemy}. {plan.Spell.Name} is still missing.");
            if (bound.Defeated && !combat) return Wait("Checking the spellbook after the confirmed defeat.");
        }
        if (!DungeonExit.Solo(s,Synced) || s.Condition[DutyRecorderPlayback])
            return Pause("This lesson requires the verified solo unrestricted duty and selected sync settings.");
        if (started==0)
        {
            started=now;
            owner=s.Player.ContentId;
            sourceId=source.Id;
        }
        if (s.Condition[LoggingOut] || s.Gui.GetAddonByName("SelectYesno").IsVisible)
            return Pause("Resolve the current interaction before continuing.");
        if (!s.Duty.IsDutyStarted || s.Condition.Any(BetweenAreas,BetweenAreas51,WatchingCutscene,
            WatchingCutscene78,OccupiedInCutSceneEvent,Occupied,OccupiedInQuestEvent,OccupiedInEvent))
            return Wait("Waiting for the dungeon to return control.");
        if (now>=nextProbe)
        {
            nextProbe=now+500;
            if (controller.ControllerConflict(OwnedPause) is {} conflict) return Pause(conflict);
            if (Navigator && ForeignRoute())
                return Pause("Another movement route is active at the teacher.");
        }
        var ui=UIState.Instance();
        var am=ActionManager.Instance();
        if (ui==null || am==null || !p.Equipped.Contains(1) || !am->BlueMageActions.Contains(HuntRules.WaterCannon))
            return Pause("Water Cannon and working combat controls are required.");
        if (ui->WeaponState.AutoAttackState.Get())
            return ++autoStops<=3 && ui->WeaponState.AutoAttackState.Set(false)
                ? Wait("Disabling auto-attack.") : Pause("Auto-attack is still active.");
        if (watch is not {Observed:true} && player.StatusList.Any(x=>x.StatusId is 1720 or 1724 or 3631))
            return Wait("Waiting for the damage shield to expire before engaging the teacher.");

        float Gap(IBattleNpc n)=>Vector3.Distance(player.Position,n.Position)-player.HitboxRadius-n.HitboxRadius;
        bool Matches(IBattleNpc n)=>lesson.Matches(n.NameId,n.BaseId);
        bool Attacking(IBattleNpc n)=>n.TargetObjectId==player.GameObjectId || n.TargetObjectId==player.EntityId ||
            n.IsCasting && n.CastTargetObjectId==player.GameObjectId;
        var mobs=s.Objects.OfType<IBattleNpc>().Where(Live).ToArray();
        if (watch==null)
        {
            float maximum=DungeonTeachers.Arena(source) ? 70 : 30.5f;
            var candidates=mobs.Where(n=>Matches(n) && n.IsTargetable && Gap(n)<=maximum).Take(2).ToArray();
            if (candidates.Length>1) return Pause("Multiple matching teachers are in range. Select an isolated encounter.");
            if (candidates.Length==0) return now-started<12000 ? Wait("Locating the selected teacher.") :
                new(Activity.Unavailable,"The selected teacher is no longer in range.");
            var target=candidates[0];
            watch=new(target.GameObjectId,number);
            s.Duty.DutyCompleted+=OnCompleted;
            boundTeacher=lesson;
            Observe(watch,lesson,target,player.Address,true);
            if (Companion is {} companion)
            {
                if (!companion.Automatic || companion.DutyId!=lesson.DutyId ||
                    companion.TerritoryId!=lesson.TerritoryId || !companion.Matches(target.NameId,target.BaseId))
                    return Pause("The grouped spells no longer share a verified teacher.");
                second=new(target.GameObjectId,companion.Number);
                Observe(second,companion,target,player.Address,true);
            }
        }
        var fight=watch;
        var boss=mobs.FirstOrDefault(n=>n.GameObjectId==fight.Actor);
        if (boss!=null)
        {
            if (!Matches(boss)) return Pause("The locked enemy identity changed.");
            missing=0;
            Observe(fight,lesson,boss,player.Address,false);
            if (fight.Observed && witnessed.Add(number) && number==45)
                settleUntil=now+3500; // Ifrit's delayed helper explosion follows the visual.
            if (second!=null && Companion is {} companion)
            {
                Observe(second,companion,boss,player.Address,false);
                if (second.Observed) witnessed.Add(companion.Number);
            }
            if (combat && (Attacking(boss) || boss.StatusFlags.HasFlag(StatusFlags.InCombat)))
            {
                fight.Engaged=true;
                if (second!=null) second.Engaged=true;
            }
            if (!combat && fight.Engaged)
            {
                if (disengaged==0) disengaged=now;
                return now-disengaged<5000 ? Wait("Checking the teacher after combat ended.") :
                    Pause("The selected teacher disengaged without a confirmed defeat.");
            }
            disengaged=0;
        }
        else
        {
            if (missing==0) missing=now;
            if (now-missing>45000) return Pause("Combat has not ended. Check the remaining enemies.");
            if (!fight.Defeated && !combat && now-missing>9000)
                return Pause("The locked teacher disappeared without a confirmed defeat or spellbook update.");
            if (!combat) return Wait("Waiting for the spellbook to update.");
        }

        // Sample the teaching action above even when a dodge preempts the
        // rotation. Avoid idle packs and never interrupt the teacher itself.
        bool stable=motion.Sample(player.Position,now,Moving || evasion.OwnsPath() ||
            s.Condition.Any(BeingMoved,Jumping,Jumping61));
        if (combat && evasion.Avoid(s.Objects.OfType<IBattleNpc>().ToArray(),
            mobs.Where(m=>m.GameObjectId!=fight.Actor && !Attacking(m) && m.IsTargetable &&
                !m.StatusFlags.HasFlag(StatusFlags.Friend)).Select(m=>m.Position).ToList(),
            player.Position,now,Halt) is {} dodge) return dodge;
        if (now<nextCast || player.IsCasting || s.Condition[Casting] || am->ActionQueued || am->AnimationLock>0)
            return Wait("Waiting for the current action.");
        bool Cast(uint id,IBattleNpc? enemy=null)
        {
            ulong target=enemy?.GameObjectId??player.GameObjectId;
            if (Moving || id==0 || id!=HuntRules.Addle && !am->BlueMageActions.Contains(id) ||
                !DungeonCombat.CanCast(s,id,stable)) return false;
            if (enemy!=null)
            {
                var adjusted=am->GetAdjustedActionId(id);
                if (!Live(enemy) || !enemy.IsTargetable || !(Gap(enemy)<=24.5f) ||
                    enemy.StatusFlags.HasFlag(StatusFlags.Friend) ||
                    ActionManager.ClassifyTarget((NativeCharacter*)enemy.Address)!=ActionManager.TargetCategory.Enemy ||
                    !ActionManager.CanUseActionOnTarget(adjusted,(NativeObject*)enemy.Address) ||
                    !DungeonCombat.MayFace(ActionManager.GetActionInRangeOrLoS(adjusted,
                        (NativeObject*)player.Address,(NativeObject*)enemy.Address)))
                    return false;
                if (s.Targets.Target?.GameObjectId!=target) s.Targets.Target=enemy;
                var point=enemy.Position;
                am->AutoFaceTargetPosition(&point,target);
            }
            if (am->GetActionStatus(ActionType.Action,id,target)!=0 || !am->UseAction(ActionType.Action,id,target)) return false;
            nextCast=now+2200;
            return true;
        }
        bool Shoot(IBattleNpc target,bool add)
        {
            if (!add && fight.Observed && player.CurrentMp>=1400 &&
                Cast(DungeonCombat.ActionId(100),target)) return true;
            int n=TeacherWatch.Shot(p.Equipped,player.CurrentMp,add && target.IsCasting && target.IsCastInterruptible);
            return n!=1 && Cast(DungeonCombat.ActionId(n),target) || Cast(HuntRules.WaterCannon,target);
        }

        int hp=(int)(player.CurrentHp*100L/Math.Max(1u,player.MaxHp));
        if (number==40 && player.StatusList.Any(x=>x.StatusId==569))
            return Cast(DungeonCombat.ActionId(73)) ? Wait("Removing Slime before Tail Screw.") :
                Wait("Waiting for Exuviation to remove Slime.");
        if (hp<=65)
        {
            if (Moving && (hp<32 || p.Equipped.Overlaps([58,108,13])))
                return Wait("Stopping the approach to restore HP.");
            foreach (int n in new[]{58,108,13})
                if (p.Equipped.Contains(n) && Cast(DungeonCombat.ActionId(n))) return Wait("Restoring HP.");
            if (hp<32 && !stable) return Wait("Stopping to heal.");
            if (hp<32 && p.Equipped.Overlaps([58,108,13])) return Wait("Waiting for a safe heal.");
        }
        if (combat)
        {
            // Zu must teach Sonic Boom before breaking eggs for Flying Frenzy.
            var tactics=fight.Observed && second is {Observed:false} ? second : fight;
            var add=mobs.Where(x=>x.IsTargetable && Gap(x)<=24.5f)
                .Select(x=>(Npc:x,Rank:tactics.Priority(x.GameObjectId,x.NameId,x.BaseId,Matches(x),Attacking(x),boss!=null)))
                .Where(x=>x.Rank>=0).OrderBy(x=>x.Rank).ThenBy(x=>Gap(x.Npc)).Select(x=>x.Npc).FirstOrDefault();
            if (add!=null)
            {
                if (!Shoot(add,true)) return Wait("Waiting for a clear shot at the add.");
                if (TeacherWatch.Egg(add.NameId,add.BaseId)) tactics.TriedEgg(add.GameObjectId);
                return Wait("Clearing "+add.Name.TextValue+" with a single-target spell.");
            }
        }
        if (boss==null) return Wait("Waiting for the remaining attackers or a returning teacher.");
        if (!fight.Engaged && now-started>30000) return Pause("Unable to engage the selected teacher safely.");
        if (boss.IsTargetable && !fight.Defeated && (!combat || fight.Engaged))
        {
            var check=ActionManager.GetActionInRangeOrLoS(am->GetAdjustedActionId(HuntRules.WaterCannon),
                (NativeObject*)player.Address,(NativeObject*)boss.Address);
            float range=fight.Observed && second is {Observed:false} && Companion is {} other
                ? other.PreferredRange : TeacherApproach.Range(lesson.PreferredRange,fight.Observed);
            if (Approach(player.Position,player.HitboxRadius+boss.HitboxRadius,range,
                DungeonCombat.MayFace(check),boss,mobs,now) is {} move) return move;
        }
        if (!fight.Engaged)
        {
            if (combat || !boss.IsTargetable || boss.IsCasting) return Wait("Confirming the teacher's engagement.");
            return Cast(HuntRules.Addle,boss) || Cast(HuntPosition.OffGuard,boss)
                ? Wait("Engaging the teacher without damage.") : Wait("Waiting for Addle or Off-guard.");
        }
        if (number==5 && !fight.Observed && boss.IsTargetable && Gap(boss)<=3.8f &&
            TeacherWatch.ChipVangob(boss.CurrentHp,boss.MaxHp,p.Equipped.Contains(36),boss.IsCasting,
                !mobs.Any(x=>x.GameObjectId!=boss.GameObjectId && x.IsTargetable && Gap(x)<6)) &&
            Cast(p.ActionIds.GetValueOrDefault(36)))
        {
            nextCast=now+7200;
            return Wait("Lowering the Vangob below half HP with 1000 Needles.");
        }
        if (TeacherWatch.ReadyToFinish(fight.Observed,second?.Observed,settleUntil-now) &&
            fight.CanFinish(boss.GameObjectId,Matches(boss),Live(boss),boss.IsTargetable,combat))
            return Shoot(boss,false) ? Wait($"Confirmed {plan.Spell.Name}. Finishing the teacher.")
                : Wait("Waiting for a clear shot at the teacher.");
        var waiting=fight.Observed && second is {Observed:false} ? Companion! : lesson;
        if (now-started>120000) return Pause($"No confirmed effect for #{waiting.Number}. Check the encounter setup.");
        return Wait($"Holding damage for #{waiting.Number}. {waiting.Setup}");
    }
}
