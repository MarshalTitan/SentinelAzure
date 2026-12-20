using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using NativeActor=FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace SentinelAzure;

// Only the selected teaching encounter. Travel through the dungeon, keys,
// earlier bosses, entry and exit remain with the player.
internal sealed unsafe class DutyLesson(Services s) : IDisposable
{
    private const uint MindBlast=987,Glower=45743;
    private readonly Hunter controller=new(s);
    private ulong owner,bossId;
    private uint dutyId,sequence;
    private bool observed,engaged;
    private long locked,missing,nextAction,nextProbe,movingSince;
    private uint previousHp,largestHit;
    private Vector3? destination;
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

    private static HuntResult Wait(string text)=>new(Activity.Running,text);
    private static HuntResult Pause(string text)=>new(Activity.Paused,text);
    private static HuntResult Manual(string text)=>new(Activity.Unavailable,text);
    private bool Navigator=>s.Pi.InstalledPlugins.Any(p=>p.IsLoaded && p.InternalName=="vnavmesh");
    private T Nav<T>(string name)=>s.Pi.GetIpcSubscriber<T>("vnavmesh."+name).InvokeFunc();

    private void Halt()
    {
        var mine=destination;
        destination=null;
        if (mine.HasValue && Navigator && HuntRules.Owns(mine,Nav<List<Vector3>>("Path.ListWaypoints")))
            s.Pi.GetIpcSubscriber<object>("vnavmesh.Path.Stop").InvokeAction();
    }
    internal void Stop()
    {
        try { Halt(); }
        catch (Exception e) { s.Log.Warning(e,"Could not confirm the end of dungeon movement."); }
        owner=bossId=0;
        dutyId=sequence=previousHp=largestHit=0;
        observed=engaged=false;
        locked=missing=nextAction=nextProbe=movingSince=0;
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
            if (!Active) return Wait($"Reach {source.Enemy} and clear other enemies manually.");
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
            if (Vector3.Distance(player.Position,boss.Position)>22 ||
                s.Condition[InCombat] && !boss.StatusFlags.HasFlag(StatusFlags.InCombat))
                return Wait($"Move within 22 yalms of {source.Enemy} after clearing the route.");
            if (!p.Equipped.Contains(1)) return Manual("Equip Water Cannon before entering the dungeon.");
            bossId=boss.GameObjectId;
            owner=s.Player.ContentId;
            dutyId=source.DutyId;
            locked=now;
            Observe(boss,player.Address,true);
        }
        if (boss.GameObjectId!=bossId || now-locked>240000)
            return Pause("The boss changed or the encounter timed out.");
        missing=0;
        Observe(boss,player.Address,false);
        if (now>=nextProbe)
        {
            nextProbe=now+600;
            if (controller.ControllerConflict() is {} conflict) return Pause(conflict);
            if (Navigator && (Nav<bool>("SimpleMove.PathfindInProgress") ||
                Nav<bool>("Path.IsRunning") && !HuntRules.Owns(destination,Nav<List<Vector3>>("Path.ListWaypoints"))))
                return Pause("Another movement route is active.");
        }
        var ui=UIState.Instance();
        var am=ActionManager.Instance();
        if (ui==null || am==null) return Pause("Cannot verify active combat actions.");
        if (ui->WeaponState.AutoAttackState.Get())
            return ui->WeaponState.AutoAttackState.Set(false) ? Wait("Disabling auto-attack.") :
                Pause("Disable auto-attack before learning this spell.");
        if (Avoid(player.Position,boss,now) is {} movement) return movement;
        if (now<nextAction || s.Condition[Casting] || am->ActionQueued || am->AnimationLock>0)
            return Wait($"Fighting {source.Enemy}. Checking the next cast.");

        bool Cast(uint id,IBattleNpc? enemy=null)
        {
            ulong target=enemy?.GameObjectId ?? player.GameObjectId;
            if (id==0 || id!=HuntRules.Addle && !am->BlueMageActions.Contains(id) ||
                am->GetActionStatus(ActionType.Action,id,target)!=0) return false;
            if (enemy!=null)
            {
                if (s.Targets.Target?.GameObjectId!=target) s.Targets.Target=enemy;
                var aim=enemy.Position;
                am->AutoFaceTargetPosition(&aim,target);
            }
            if (!am->UseAction(ActionType.Action,id,target)) return false;
            nextAction=now+2300;
            return true;
        }
        int hp=(int)(player.CurrentHp*100L/Math.Max(1u,player.MaxHp));
        if (hp<63)
        {
            foreach (int n in new[]{58,108,13})
                if (Cast(p.ActionIds.GetValueOrDefault(n))) return Wait("Restoring HP.");
            if (hp<32) return Pause("Low HP without a usable heal. Take control.");
        }
        if (s.Condition[InCombat]) engaged=true;
        else if (engaged) return Pause("The boss disengaged. Check the encounter before resuming.");
        else if (now-locked>25000) return Pause("Approach and engage the boss before resuming.");
        else return Cast(HuntRules.Addle,boss) || Cast(p.ActionIds.GetValueOrDefault(20),boss) ?
            Wait("Engaging without damage.") : Wait("Engage the boss without killing it. Waiting for Addle.");
        if (adds.Length>0)
            return Cast(HuntRules.WaterCannon,adds[0]) ? Wait("Clearing Galvanth's adds.") :
                Wait("Move within casting range of the remaining adds.");
        if (!boss.IsTargetable) return Wait("Waiting for the boss to become targetable.");
        if (observed) return Cast(HuntRules.WaterCannon,boss) ?
            Wait($"Confirmed {plan.Spell.Name}. Finishing the boss.") : Wait("Move within Water Cannon range.");
        if (dutyId==2 && !boss.IsCasting)
        {
            if (previousHp>boss.CurrentHp) largestHit=Math.Max(largestHit,previousHp-boss.CurrentHp);
            previousHp=boss.CurrentHp;
            int number=Weaken(boss.CurrentHp,boss.MaxHp,largestHit,player.Level,p.Equipped.Contains(17),
                p.Equipped.Contains(24));
            if (number>0 && Cast(p.ActionIds.GetValueOrDefault(number),boss))
            {
                // Blood Drain takes two seconds to cast. Allow time for the
                // health update before deciding if another hit is safe.
                nextAction=now+3200;
                return Wait("Reducing Galvanth's HP to trigger Mind Blast.");
            }
            if (number<0) return Wait("Gently lower Galvanth below 45% HP. No safe weakening spell available.");
        }
        return Wait($"Holding damage until {plan.Spell.Name} resolves.");
    }

    // Galvanth casts near 45% HP. Avoid full-strength attacks. At high
    // levels even a weak spell can finish him, so request manual weakening.
    internal static int Weaken(uint hp,uint max,uint largest,int level,bool drain,bool sardine)
    {
        if (max==0 || hp*100L<max*45L) return 0;
        if (hp<=largest*3L) return -1;
        return level<=32 && drain ? 17 : level<=50 && sardine ? 24 : -1;
    }

    private void Observe(IBattleNpc boss,nint player,bool baseline)
    {
        if (observed) return;
        var actor=(NativeActor*)boss.Address;
        var cast=actor->GetCastInfo();
        uint latest=sequence;
        void Check(uint seq,uint action,uint spell)
        {
            if (!baseline && HuntRules.Later(seq,sequence) && (Lesson(dutyId,action) || Lesson(dutyId,spell)))
                observed=true;
            if (HuntRules.Later(seq,latest)) latest=seq;
        }
        if (cast!=null && cast->ResponseActionType==ActionType.Action)
            Check(cast->ResponseGlobalSequence,cast->ResponseActionId,cast->ResponseSpellId);
        var effect=((NativeActor*)player)->GetActionEffectHandler();
        if (effect!=null)
            foreach (ref var e in effect->IncomingEffects)
                if (e.Source.Id==bossId && e.ActionType==(byte)ActionType.Action)
                    Check(e.GlobalSequence,e.ActionId,e.SpellId);
        sequence=latest;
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
        Vector2 center=action==MindBlast ? new(-52.765f,-12.789f) : new(-149.88f,-141.28f);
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
        if (destination is {} end)
        {
            if (now-movingSince>3200 || action==0 || Vector3.Distance(pos,end)<.55f)
                Halt();
            else return Wait("Moving clear of the boss attack.");
        }
        if (!Danger(action,here-boss,mob.Rotation)) return null;
        if (Navigator && Nav<bool>("Nav.IsReady") && !Nav<bool>("Path.IsRunning") &&
            !Nav<bool>("SimpleMove.PathfindInProgress") &&
            Sidestep(action,here,boss,mob.Rotation,mob.TotalCastTime-mob.CurrentCastTime) is {} safe)
        {
            destination=new(safe.X,pos.Y,safe.Y);
            movingSince=now;
            s.Pi.GetIpcSubscriber<List<Vector3>,bool,object>("vnavmesh.Path.MoveTo")
                .InvokeAction([destination.Value],false);
            return Wait("Moving clear of the boss attack.");
        }
        return Wait("Move clear of the telegraph. Holding casts.");
    }
}
