using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using NativeActor=FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara;
using NativeObject=FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace SentinelAzure;

// Only the selected teaching encounter, after travel and other combat
// providers have relinquished control. The queue owns exits and retries.
internal sealed unsafe class DutyLesson(Services s,bool automaticRoute=false) : IDisposable
{
    private const uint MindBlast=987,Glower=45743;
    private readonly Hunter controller=new(s);
    private readonly StageMotion motion=new();
    private ulong owner,bossId;
    private uint dutyId,sequence;
    private bool observed,engaged,completed,watching,approaching;
    private int missiles;
    private readonly KillWindow kill=new();
    private long locked,missing,disengaged,nextAction,nextProbe,movingSince;
    private uint previousHp,largestHit;
    private Vector3? destination;
    private Vector3[]? waypoints;
    private Vector3 goal,origin;
    private Task<List<Vector3>>? query;
    private CancellationTokenSource? cancel;
    internal bool Active=>bossId!=0;

    internal static bool Supports(AzureSource source) => source.Kind=="Dungeon" && source.Unrestricted &&
        (source.Id,source.DutyId,source.TerritoryId,source.EnemyId) is
        ("41:d2:galvanththedominator",2,1037,73) or ("10:d5:coincounter",5,1331,1533);

    internal static bool Solo(bool unrestricted,bool synced,bool explorer,int party,bool alliance) =>
        unrestricted && !synced && !explorer && party is >=0 and <=1 && !alliance;

    // Encounter identities and effect geometry cross-checked with the game
    // sheets and awgil/ffxiv_bossmod D022GalvanthTheDominator, D122Coincounter.
    internal static bool Boss(uint duty,uint name,uint actor) =>
        (duty,name,actor) is (2,73,0x4C) or (5,1533,0x4B0D);
    internal static bool Add(uint duty,uint name,uint actor) =>
        duty==2 && (name,actor) is (456,0x7D) or (110,0x7E) or (111,0x7F);
    internal static bool Lesson(uint duty,uint action) =>
        (duty,action) is (2,MindBlast) or (5,Glower);
    internal static bool TeachingEffect(uint duty,ulong bound,ulong actor,uint current,uint previous,uint action,uint spell) =>
        bound is not (0 or 0xE0000000) && bound==actor && HuntRules.Later(current,previous) &&
        (Lesson(duty,action) || Lesson(duty,spell));

    internal static bool ConfirmDeath(uint duty,ulong bound,ulong actor,uint name,uint model,bool dead,uint hp) =>
        bound is not (0 or 0xE0000000) && actor==bound && Boss(duty,name,model) && dead && hp==0;

    // A despawn or an interrupted cast is never proof of a kill. Tam-Tara
    // completion can also identify the final boss during the victory cutscene.
    private void OnCompleted(Dalamud.Game.DutyState.IDutyStateEventArgs args)
    {
        if (Active && engaged && dutyId==2 && args.ContentFinderCondition.RowId==2 &&
            args.TerritoryType.RowId==1037) completed=true;
    }

    internal sealed class KillWindow
    {
        private Progress? last;
        private long since;
        private int scans;
        internal bool Confirmed=>last!=null;
        internal void Reset() { last=null; scans=0; }
        internal bool Ready(bool verified,Progress progress,long now,bool combat)
        {
            if (last==null)
            {
                if (!verified) return false;
                last=progress;
                since=now;
                return false;
            }
            if (combat || !progress.Valid || !progress.OnBlue || ReferenceEquals(progress,last)) return false;
            last=progress;
            return ++scans>=2 && now-since>=8000;
        }
    }

    private static HuntResult Wait(string text)=>new(Activity.Running,text);
    private static HuntResult Pause(string text)=>new(Activity.Paused,text);
    private static HuntResult Manual(string text)=>new(Activity.Unavailable,text);
    private bool Navigator=>s.Pi.InstalledPlugins.Any(p=>p.IsLoaded && p.InternalName=="vnavmesh");
    private T Nav<T>(string name)=>s.Pi.GetIpcSubscriber<T>("vnavmesh."+name).InvokeFunc();

    private void Halt()
    {
        var mine=destination;
        var sent=waypoints;
        destination=null;
        waypoints=null;
        approaching=false;
        query=null;
        cancel?.Cancel();
        cancel?.Dispose();
        cancel=null;
        if (mine.HasValue && Navigator && Nav<List<Vector3>>("Path.ListWaypoints") is {} remaining &&
            HuntRules.Owns(mine,remaining) && HuntPosition.Owned(sent,remaining))
            s.Pi.GetIpcSubscriber<object>("vnavmesh.Path.Stop").InvokeAction();
    }
    internal void Stop()
    {
        motion.Reset();
        try { Halt(); }
        catch (Exception e) { s.Log.Warning(e,"Could not confirm the end of dungeon movement."); }
        if (watching) s.Duty.DutyCompleted-=OnCompleted;
        owner=bossId=0;
        dutyId=sequence=previousHp=largestHit=0;
        observed=engaged=completed=watching=false;
        missiles=0;
        kill.Reset();
        locked=missing=disengaged=nextAction=nextProbe=movingSince=0;
    }
    public void Dispose() { Stop(); controller.Dispose(); }

    internal HuntResult Tick(PlannedSpell plan,Progress p,long now)
    {
        HuntResult result;
        try { result=Update(plan,p,now); }
        catch (Exception ex)
        {
            s.Log.Warning(ex,"Azure stopped the dungeon encounter.");
            result=Pause("Check the duty, combat controls and movement before resuming.");
        }
        if (result.State!=Activity.Running) Stop();
        return result;
    }

    private bool Live(IBattleNpc mob)=>mob.Address!=0 && mob.BattleNpcKind==BattleNpcSubKind.Combatant &&
        mob.GameObjectId is not (0 or 0xE0000000) && !mob.IsDead && mob.CurrentHp>0 &&
        (mob.IsTargetable || mob.GameObjectId==bossId);

    private HuntResult Update(PlannedSpell plan,Progress p,long now)
    {
        var source=plan.Pick.Source;
        int spell=plan.Spell.Number;
        if (!Supports(source) || spell!=(source.DutyId==2?41:10)) return Manual("Unsupported dungeon encounter.");
        if (!p.Valid || !p.OnBlue || !s.Framework.IsInFrameworkUpdateThread || !s.Player.IsLoaded ||
            s.Player.ContentId==0 || s.Player.ClassJob.RowId!=36 || s.Client.IsPvP ||
            s.Objects.LocalPlayer is not {IsDead:false} player || Active && owner!=s.Player.ContentId)
            return Pause("Dungeon lesson interrupted. Check your character.");
        if (p.Learned.Contains(spell)) return new(Activity.Learned,$"Spell #{spell} confirmed in the spellbook.");
        if (s.Client.TerritoryType!=source.TerritoryId || s.Duty.ContentFinderCondition.RowId!=source.DutyId ||
            Active && dutyId!=source.DutyId) return Manual("Enter the selected dungeon first.");
        if (Active)
        {
            bool death=completed || s.Objects.SearchById(bossId) is IBattleNpc { Address:not 0 } corpse &&
                ConfirmDeath(dutyId,bossId,corpse.GameObjectId,corpse.NameId,corpse.BaseId,corpse.IsDead,corpse.CurrentHp);
            bool retry=kill.Ready(death,p,now,s.Condition[InCombat]);
            if (kill.Confirmed)
            {
                Halt();
                if (retry) return new(Activity.Attempt,observed ?
                    $"{source.Enemy} defeated after {plan.Spell.Name}. Spell still missing." :
                    $"{source.Enemy} defeated without a confirmed {plan.Spell.Name} effect.");
                return Wait($"Defeated {source.Enemy}. Checking the spellbook for {plan.Spell.Name}.");
            }
        }
        var finder=ContentsFinder.Instance();
        var queue=finder==null ? null : finder->GetQueueInfo();
        if (queue==null || !Solo(queue->PoppedContentIsUnrestrictedParty,
            queue->PoppedContentIsLevelSync || s.Player.IsLevelSynced,queue->PoppedContentIsExplorerMode,
            s.Party.Length,s.Party.IsAlliance))
            return Manual("Boss assistance requires a solo unrestricted duty with level sync disabled.");
        if (!s.Duty.IsDutyStarted || s.Condition.Any(BetweenAreas,BetweenAreas51,WatchingCutscene,
            WatchingCutscene78,OccupiedInCutSceneEvent,Occupied,OccupiedInQuestEvent,OccupiedInEvent))
            return Wait("Waiting for the dungeon to return control.");
        if (s.Condition[LoggingOut] || s.Gui.GetAddonByName("SelectYesno").IsVisible)
            return Pause("Finish the current interaction before resuming.");
        var mobs=s.Objects.OfType<IBattleNpc>().Where(Live).ToArray();
        var bosses=mobs.Where(m=>Boss(source.DutyId,m.NameId,m.BaseId)).ToArray();
        if (bosses.Length>1) return Pause("More than one matching boss detected.");
        var boss=bosses.SingleOrDefault();
        if (boss==null)
        {
            if (!Active) return Wait($"Waiting to reach {source.Enemy}.");
            Halt();
            if (missing==0) missing=now;
            return now-missing<9000 ? Wait("Waiting for the boss and spellbook update.") :
                Pause("Boss no longer available. Spell not verified in the spellbook.");
        }
        var adds=mobs.Where(m=>Add(source.DutyId,m.NameId,m.BaseId))
            .OrderBy(m=>m.NameId==456?0:1).ThenBy(m=>Vector3.DistanceSquared(player.Position,m.Position)).ToArray();
        bool extra=mobs.Any(m=>m!=boss && !Add(source.DutyId,m.NameId,m.BaseId) &&
            m.StatusFlags.HasFlag(StatusFlags.InCombat) && m.TargetObjectId==player.GameObjectId);
        if (extra) return Active ? Pause("Unexpected enemy in the boss encounter.") : Wait("Clear other enemies first.");
        if (!Active)
        {
            if (Vector3.Distance(player.Position,boss.Position)>(automaticRoute?25:22) ||
                s.Condition[InCombat] && !boss.StatusFlags.HasFlag(StatusFlags.InCombat))
                return Wait($"Move within 22 yalms of {source.Enemy} after clearing the route.");
            if (!p.Equipped.Contains(1)) return Manual("Equip Water Cannon before entering the dungeon.");
            bossId=boss.GameObjectId;
            owner=s.Player.ContentId;
            dutyId=source.DutyId;
            locked=now;
            if (dutyId==2)
            {
                s.Duty.DutyCompleted+=OnCompleted;
                watching=true;
            }
            Observe(boss,player.Address,true);
        }
        if (boss.GameObjectId!=bossId || now-locked>240000)
            return Pause("The boss changed or the encounter timed out.");
        missing=0;
        if (s.Condition[InCombat]) { engaged=true; disengaged=0; }
        else if (engaged)
        {
            // The combat flag may drop just before the corpse or duty result.
            Halt();
            if (disengaged==0) disengaged=now;
            return now-disengaged<4000 ? Wait("Checking the end of the boss encounter.") :
                Pause("The boss disengaged. Check the encounter before resuming.");
        }
        Observe(boss,player.Address,false);
        if (now>=nextProbe)
        {
            nextProbe=now+600;
            if (controller.ControllerConflict() is {} conflict) return Pause(conflict);
            if (Navigator && (Nav<bool>("SimpleMove.PathfindInProgress") ||
                Nav<bool>("Path.IsRunning") && !OwnsPath()))
                return Pause("Another movement route is active.");
        }
        var ui=UIState.Instance();
        var am=ActionManager.Instance();
        if (ui==null || am==null) return Pause("Cannot verify active combat actions.");
        if (ui->WeaponState.AutoAttackState.Get())
            return ui->WeaponState.AutoAttackState.Set(false) ? Wait("Disabling auto-attack.") :
                Pause("Disable auto-attack before learning this spell.");
        bool stable=motion.Sample(player.Position,now,destination.HasValue || query!=null ||
            s.Condition.Any(BeingMoved,Jumping,Jumping61));
        if (Avoid(player.Position,boss,now) is {} movement) return movement;
        if (now<nextAction || player.IsCasting || s.Condition[Casting] || am->ActionQueued || am->AnimationLock>0)
            return Wait($"Fighting {source.Enemy}. Checking the next cast.");

        bool Cast(uint id,IBattleNpc? enemy=null)
        {
            ulong target=enemy?.GameObjectId ?? player.GameObjectId;
            if (id==0 || id!=HuntRules.Addle && !am->BlueMageActions.Contains(id) ||
                !DungeonCombat.CanCast(s,id,stable)) return false;
            if (enemy!=null)
            {
                var adjusted=am->GetAdjustedActionId(id);
                if (!Live(enemy) || !enemy.IsTargetable || player.Address==0 ||
                    !ActionManager.CanUseActionOnTarget(adjusted,(NativeObject*)enemy.Address)) return false;
                if (s.Targets.Target?.GameObjectId!=target) s.Targets.Target=enemy;
                var aim=enemy.Position;
                am->AutoFaceTargetPosition(&aim,target);
                if (ActionManager.GetActionInRangeOrLoS(adjusted,(NativeObject*)player.Address,
                    (NativeObject*)enemy.Address) is not (0 or 565)) return false;
            }
            if (am->GetActionStatus(ActionType.Action,id,target)!=0 ||
                !am->UseAction(ActionType.Action,id,target)) return false;
            nextAction=now+2300;
            return true;
        }
        bool Shoot(IBattleNpc target,bool add)
        {
            if (!add && !observed) return false;
            if (!add && player.CurrentMp>=1400 && Cast(DungeonCombat.ActionId(100),target)) return true;
            int spell=TeacherWatch.Shot(p.Equipped,player.CurrentMp,add && target.IsCasting && target.IsCastInterruptible);
            return spell!=1 && Cast(DungeonCombat.ActionId(spell),target) || Cast(HuntRules.WaterCannon,target);
        }
        int hp=(int)(player.CurrentHp*100L/Math.Max(1u,player.MaxHp));
        if (hp<63)
        {
            foreach (int n in new[]{58,108,13})
                if (Cast(p.ActionIds.GetValueOrDefault(n))) return Wait("Restoring HP.");
            if (hp<32 && !stable) return Wait("Stopping to heal.");
            if (hp<32 && p.Equipped.Overlaps([58,108,13])) return Wait("Waiting for a safe heal.");
        }
        if (!s.Condition[InCombat])
        {
            if (now-locked>25000) return Pause("Approach and engage the boss before resuming.");
            if (Approach(player.Position,boss.Position,12,now) is {} move) return move;
            return Cast(HuntRules.Addle,boss) || Cast(p.ActionIds.GetValueOrDefault(20),boss) ?
                Wait("Engaging without damage.") : Wait("Engage the boss without killing it. Waiting for Addle.");
        }
        if (adds.Length>0)
        {
            if (Approach(player.Position,adds[0].Position,23,now) is {} move) return move;
            return Shoot(adds[0],true) ? Wait("Clearing Galvanth's adds.") :
                Wait("Move within casting range of the remaining adds.");
        }
        if (!boss.IsTargetable) return Wait("Waiting for the boss to become targetable.");
        if (observed)
        {
            if (Approach(player.Position,boss.Position,23,now) is {} move) return move;
            return Shoot(boss,false) ?
                Wait($"Confirmed {plan.Spell.Name}. Finishing the boss.") : Wait("Checking range and the next single-target spell.");
        }
        if (dutyId==2 && !boss.IsCasting)
        {
            if (previousHp>boss.CurrentHp) largestHit=Math.Max(largestHit,previousHp-boss.CurrentHp);
            previousHp=boss.CurrentHp;
            int number=Weaken(boss.CurrentHp,boss.MaxHp,largestHit,player.Level,p.Equipped.Contains(17),
                p.Equipped.Contains(24),p.Equipped.Contains(36),p.Equipped.Contains(35) && missiles<3);
            if (number>0 && Approach(player.Position,boss.Position,number==36?3.8f:17,now) is {} move) return move;
            if (number>0 && Cast(p.ActionIds.GetValueOrDefault(number),number==36 ? null : boss))
            {
                if (number==35) missiles++;
                // Allow the cast and health update to resolve before another
                // chip. 1000 Needles is a six-second, self-centred cast.
                nextAction=now+(number==36 ? 7200 : 3200);
                return Wait("Reducing Galvanth's HP to trigger Mind Blast.");
            }
            if (number<0) return Wait("Gently lower Galvanth below 45% HP. No safe weakening spell available.");
        }
        return Wait($"Holding damage until {plan.Spell.Name} resolves.");
    }

    // Galvanth casts near 45% HP. 1000 Needles shares a fixed 1000 damage
    // regardless of level. Missile halves current HP if the target permits it.
    internal static int Weaken(uint hp,uint max,uint largest,int level,bool drain,bool sardine,
        bool needles=false,bool missile=false)
    {
        if (max==0 || hp>max || hp*100L<max*45L) return 0;
        if (needles && hp>1000) return 36;
        if (missile && hp>2) return 35;
        if (hp<=largest*3L) return -1;
        return level<=32 && drain ? 17 : level<=50 && sardine ? 24 : -1;
    }

    private void Observe(IBattleNpc boss,nint player,bool baseline)
    {
        if (observed) return;
        var actor=(NativeActor*)boss.Address;
        var cast=actor->GetCastInfo();
        uint latest=sequence;
        void Check(ulong source,uint seq,uint action,uint spell)
        {
            if (source!=bossId || seq==0) return;
            if (!baseline && TeachingEffect(dutyId,bossId,source,seq,sequence,action,spell))
                observed=true;
            if (HuntRules.Later(seq,latest)) latest=seq;
        }
        if (cast!=null && cast->ResponseActionType==ActionType.Action)
            Check(bossId,cast->ResponseGlobalSequence,cast->ResponseActionId,cast->ResponseSpellId);
        // Both teaching attacks are self-centred. A successful dodge can
        // leave the player with no incoming effect at all.
        void ReadEffects(NativeActor* target)
        {
            var effect=target->GetActionEffectHandler();
            if (effect==null) return;
            foreach (ref var e in effect->IncomingEffects)
                if (e.ActionType==(byte)ActionType.Action)
                    Check(e.Source.Id,e.GlobalSequence,e.ActionId,e.SpellId);
        }
        ReadEffects(actor);
        ReadEffects((NativeActor*)player);
        sequence=latest;
    }

    private static Vector2 Center(uint duty)=>duty==2 ? new(-52.765f,-12.789f) : new(-149.88f,-141.28f);
    private static Vector2 Flat(Vector3 point)=>new(point.X,point.Z);
    private bool OwnsPath()
    {
        var remaining=Nav<List<Vector3>>("Path.ListWaypoints");
        return HuntRules.Owns(destination,remaining) && HuntPosition.Owned(waypoints,remaining);
    }

    // For an approach from the entrance, use a checked mesh route into the
    // arena. The final position must still reach the intended actor.
    internal static Vector3? ApproachGoal(uint duty,Vector3 here,Vector3 actor,float range)
    {
        var center=Center(duty);
        var towards=Flat(here)-Flat(actor);
        if (duty is not (2 or 5) || !(towards.Length()>range) || range<2 ||
            !(Vector2.Distance(Flat(here),center)<=26) || !(Math.Abs(here.Y-actor.Y)<=3)) return null;
        var aim=Flat(actor)+Vector2.Normalize(towards)*(range*.7f);
        if (Vector2.Distance(aim,center)>14)
            aim=center+Vector2.Normalize(aim-center)*14;
        if (!(Vector2.Distance(aim,Flat(actor))<=range-.5f)) return null;
        return new(aim.X,actor.Y,aim.Y);
    }

    internal static bool ShortRoute(uint duty,Vector3 here,Vector3 goal,List<Vector3> points) =>
        duty is 2 or 5 && HuntPosition.ShortPath(here,goal,points) &&
        Vector2.Distance(Flat(points[^1]),Center(duty))<=15 &&
        points.All(point=>Vector2.Distance(Flat(point),Center(duty))<=26);

    private HuntResult? Approach(Vector3 here,Vector3 target,float range,long now)
    {
        if (Vector2.Distance(Flat(here),Flat(target))<=range)
        {
            if (query!=null) Halt();
            return null;
        }
        if (!Navigator || !Nav<bool>("Nav.IsReady")) return Wait("Move closer to the encounter or enable vnavmesh.");
        if (Nav<bool>("SimpleMove.PathfindInProgress") || Nav<bool>("Path.IsRunning"))
            return Pause("Another navigation route is running.");
        if (ApproachGoal(dutyId,here,target,range) is not {} aim)
            return Wait("Move closer to the middle of the arena.");
        if (query==null)
        {
            origin=here;
            goal=aim;
            movingSince=now;
            cancel=new();
            query=s.Pi.GetIpcSubscriber<Vector3,Vector3,bool,CancellationToken,Task<List<Vector3>>>("vnavmesh.Nav.PathfindCancelable")
                .InvokeFunc(here,goal,false,cancel.Token);
            _=query.ContinueWith(t=>{ _=t.Exception; },CancellationToken.None,TaskContinuationOptions.OnlyOnFaulted,TaskScheduler.Default);
            return Wait("Checking the route into casting range.");
        }
        if (now-movingSince>4500) return Pause("Dungeon positioning timed out.");
        if (!query.IsCompleted) return Wait("Checking the route into casting range.");
        if (!query.IsCompletedSuccessfully) return Pause("Dungeon positioning unavailable.");
        var route=query.Result;
        query=null;
        cancel?.Dispose();
        cancel=null;
        if (Vector3.Distance(origin,here)>2 || Vector3.Distance(goal,aim)>1) return Wait("Rechecking the moving target.");
        if (route==null || !ShortRoute(dutyId,here,goal,route)) return Pause("No short, safe path into the arena.");
        return Move(route,true,now);
    }

    private HuntResult Move(List<Vector3> route,bool approach,long now)
    {
        destination=route[^1];
        waypoints=route.ToArray();
        approaching=approach;
        movingSince=now;
        s.Pi.GetIpcSubscriber<List<Vector3>,bool,object>("vnavmesh.Path.MoveTo").InvokeAction(route,false);
        return Wait(approach ? "Moving into casting range." : "Moving clear of the boss attack.");
    }

    internal static bool Danger(uint action,Vector2 relative,float rotation)
    {
        float distance=relative.Length();
        float along=Vector2.Dot(relative,new(MathF.Sin(rotation),MathF.Cos(rotation)));
        return action switch
        {
            MindBlast=>distance<11,
            Glower=>along>=-1 && along<22 && Math.Abs(relative.X*MathF.Cos(rotation)-relative.Y*MathF.Sin(rotation))<4.5f,
            45744 or 45745=>distance<11 && along>=.35f*distance,
            45746=>distance<13,
            45747=>distance is >7 and <20 && along>=-.8f*distance,
            _=>false
        };
    }

    // Both endpoints must be inside a conservative central disk of open
    // arena floor. Outside it, never steer through dungeon walls or pools.
    internal static Vector2? Sidestep(uint action,Vector2 here,Vector2 boss,float rotation,float left)
    {
        Vector2 center=Center(action==MindBlast ? 2u : 5u);
        if (Vector2.Distance(here,center)>15 || !Danger(action,here-boss,rotation)) return null;
        for (int r=2;r<=Math.Min(13,5*(left-.4f));r++)
            for (int i=0;i<24;i++)
            {
                var point=here+new Vector2(MathF.Sin(i*MathF.PI/12),MathF.Cos(i*MathF.PI/12))*r;
                if (Vector2.Distance(point,center)<=15 && !Danger(action,point-boss,rotation)) return point;
            }
        return null;
    }

    private HuntResult? Avoid(Vector3 pos,IBattleNpc mob,long now)
    {
        uint action=mob.IsCasting ? mob.CastActionId : 0;
        Vector2 here=new(pos.X,pos.Z),boss=new(mob.Position.X,mob.Position.Z);
        bool danger=Danger(action,here-boss,mob.Rotation);
        if (danger && query!=null) Halt();
        if (destination is {} end)
        {
            if (approaching && (danger || Danger(action,Flat(end)-boss,mob.Rotation)) ||
                !approaching && action==0 || Vector3.Distance(pos,end)<.55f ||
                now-movingSince>(approaching?6000:3200) || !Navigator || !Nav<bool>("Path.IsRunning"))
                Halt();
            else return Wait(approaching ? "Moving into casting range." : "Moving clear of the boss attack.");
        }
        if (!danger) return null;
        if (Navigator && Nav<bool>("Nav.IsReady") && !Nav<bool>("Path.IsRunning") &&
            !Nav<bool>("SimpleMove.PathfindInProgress") &&
            Sidestep(action,here,boss,mob.Rotation,mob.TotalCastTime-mob.CurrentCastTime) is {} safe)
        {
            return Move([new(safe.X,pos.Y,safe.Y)],false,now);
        }
        return Wait("Move clear of the telegraph. Holding casts.");
    }
}
