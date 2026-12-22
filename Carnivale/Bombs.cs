using System.Numerics;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;
using static SentinelAzure.BombRules;

namespace SentinelAzure;

// Stage 11 only. The queue verifies CFC 621, checks for combat controllers
// and owns duty entry, the completion event and exit. This controller never
// marks the challenge complete just because the enemy list went empty.
internal sealed partial class Bombs(Services services) : IDisposable
{
    private readonly Services s=services;
    private readonly Dictionary<ulong,GasBomb> seen=[];
    private int act;
    internal int Rejections;
    internal int ActNumber=>act;
    private long began,actAt,noBombs,damageAt,nextAction,channelAt,bristleAt;
    private bool centered,shifted,fired,usedFlurry;
    private readonly Dictionary<int,long> unavailable=[];

    internal static (int[][] Required,int[] Recommended) Spells(Progress p) =>
        ([[97,63,1,31],[97,63,1,50,33]],
            [97,31,63,50,44,104,102,124,103,47,79,43,20,100,12,109,90,9,60,53,122,118,17,24,58,1,33,13]);

    internal void Stop()
    {
        try { StopWalking(); }
        catch (Exception e) { s.Log.Warning(e,"Check movement after the Stage 11 stop."); }
        act=0;
        began=actAt=noBombs=damageAt=nextAction=channelAt=0;
        centered=shifted=fired=usedFlurry=false;
        bristleAt=0;
        unavailable.Clear();
        seen.Clear();
    }

    public void Dispose()=>Stop();

    private static HuntResult Wait(string text)=>new(Activity.Running,text);
    private static HuntResult Pause(string text)=>new(Activity.Paused,text);
    private HuntResult Action(string text)=>Wait($"Act {act} · {text}");

    internal HuntResult Tick(Progress progress,long now)
    {
        HuntResult result;
        try { result=Update(progress,now); }
        catch (Exception e)
        {
            s.Log.Warning(e,"Stage 11 game or movement read failed.");
            result=Pause("Stage 11 paused. Check the arena, spell set and navigation.");
        }
        if (result.State!=Activity.Running) Stop();
        return result;
    }

    private GasBomb Read(IBattleNpc mob,long now)
    {
        seen.TryGetValue(mob.GameObjectId,out var old);
        bool hit=old.Hp>mob.CurrentHp;
        if (hit) damageAt=now;
        var bomb=new GasBomb(mob.GameObjectId,new(mob.Position.X,mob.Position.Z),
            mob.HitboxRadius,mob.CurrentHp,
            Deadline(mob.IsCasting,mob.CastActionId,mob.TotalCastTime,mob.CurrentCastTime),
            mob.MaxHp,hit?now:old.LastHit,old.Pulls,
            mob.StatusList.Any(x=>x.StatusId==1714 && x.RemainingTime>3),
            mob.StatusList.Any(x=>x.StatusId==3712 && x.RemainingTime>3));
        seen[bomb.Id]=bomb;
        return bomb;
    }

    private unsafe HuntResult Update(Progress p,long now)
    {
        if (began==0) began=now;
        if (now-began>330000) return Pause("Stage 11 exceeded the combat time limit.");
        if (s.Condition.Any(BetweenAreas,BetweenAreas51,OccupiedInCutSceneEvent,WatchingCutscene,OccupiedInEvent))
        {
            StopWalking();
            return Wait("Waiting for the next act.");
        }
        if (!p.Valid || !p.OnBlue || !s.Client.IsLoggedIn || s.Client.IsPvP ||
            s.Client.TerritoryType!=Territory || s.Player.ClassJob.RowId!=36 ||
            !s.Condition.Any(BoundByDuty,BoundByDuty56,BoundByDuty95) ||
            s.Objects.LocalPlayer is not {Address:not 0} player || player.IsDead || player.CurrentHp==0)
            return Pause("Stage 11 requires a living Blue Mage in the correct arena.");
        var here=new Vector2(player.Position.X,player.Position.Z);
        if (!InArena(here)) return Pause("Unexpected arena position. Check Stage 11 before resuming.");
        var actors=s.Objects.OfType<IBattleNpc>().Where(x=>x.Address!=0 && Act(x.BaseId)>0 &&
            x.GameObjectId is not (0 or 0xE0000000) && x.IsTargetable && !x.IsDead && x.CurrentHp>0).ToArray();
        if (actors.Length==0)
        {
            StopWalking();
            if (noBombs==0) noBombs=now;
            if (now-noBombs>45000) return Pause("No targetable Stage 11 gas bombs. Check the duty result.");
            return Wait(act switch
            {
                1=>"Act 1 ended. Waiting for the second wave.",
                2=>"No remaining targets. Waiting for the duty result.",
                _=>"Waiting for Stage 11 gas bombs."
            });
        }
        noBombs=0;
        int wave=Act(actors[0].BaseId);
        if (actors.Length>wave*2 || actors.Any(x=>Act(x.BaseId)!=wave) || wave<act)
            return Pause("Unexpected Stage 11 target group. Check the current act.");
        if (act!=wave)
        {
            StopWalking();
            act=wave;
            actAt=damageAt=now;
            nextAction=channelAt=0;
            centered=shifted=fired=usedFlurry=false;
            bristleAt=0;
            unavailable.Clear();
            seen.Clear();
        }
        if (now-actAt>155000) return Pause($"Act {act} timed out. Check the spell set.");
        if (!s.Condition[InCombat] && !fired && actors.Length<act*2 && now-actAt<3000)
            return Action("Waiting for the full wave.");
        var bombs=actors.Select(x=>Read(x,now)).ToArray();
        if (bombs.Any(b=>!InArena(b.Position))) return Pause("A gas bomb is outside the arena.");
        if (now-damageAt>32000) return Pause("No confirmed damage for 32 seconds. Check range and line of sight.");
        var manager=ActionManager.Instance();
        if (manager==null) return Pause("The action manager is unavailable.");
        var equipped=Spells(p).Recommended.Where(n=>p.ActionIds.TryGetValue(n,out uint id) &&
            id!=0 && manager->BlueMageActions.Contains(id)).ToHashSet();
        if (!Usable(equipped))
            return Pause("Equip Hydro Pull, Sonic Boom, Water Cannon, or Sticky Tongue with Alpine Draft or The Ram's Voice.");

        // Moving or even changing facing cancels the channel. Wait for the
        // transformed button before requesting its finisher.
        float channel=player.StatusList.FirstOrDefault(x=>x.StatusId==Channel)?.RemainingTime??0;
        if (channel>0 || channelAt!=0 && now-channelAt<1200)
        {
            if (channelAt!=0 && channel is >0 and <=1.3f && manager->GetAdjustedActionId(Flurry)==Finish &&
                !manager->ActionQueued && manager->AnimationLock<=0 &&
                manager->GetActionStatus(ActionType.Action,Finish,player.GameObjectId)==0 &&
                manager->UseAction(ActionType.Action,Finish,player.GameObjectId))
            {
                channelAt=0;
                nextAction=now+900;
                return Action("Finishing Phantom Flurry.");
            }
            return Action("Holding still for Phantom Flurry.");
        }
        channelAt=0;
        if (s.Condition[Casting] || player.IsCasting || manager->ActionQueued || manager->AnimationLock>0)
            return Action("Waiting for the current action to resolve.");
        if (now<nextAction) return Action("Checking the bomb positions and cast timers.");
        var ready=equipped.Where(n=>now>=unavailable.GetValueOrDefault(n) &&
            !manager->IsRecastTimerActive(ActionType.Action,p.ActionIds[n])).ToHashSet();
        if (usedFlurry || equipped.Contains(97) || manager->GetAdjustedActionId(Flurry)!=Flurry) ready.Remove(103);
        bool boosted=player.StatusList.Any(x=>x.StatusId==Boost);
        if (bristleAt!=0 && now-bristleAt<5000) ready.Remove(12);
        int hp=(int)(player.CurrentHp*100L/Math.Max(1u,player.MaxHp));
        if (player.CurrentMp<1500) ready.Remove(13);
        if (player.CurrentMp<200) ready.Remove(58);
        var walking=Position(player,here,bombs,equipped,ready,now);
        if (walking!=null) return walking;
        if (ready.Count==0) return Action("Waiting for spell recasts.");
        equipped.RemoveWhere(n=>unavailable.GetValueOrDefault(n)>now);
        for (int retry=0;retry<5;retry++)
        {
            var shot=Choose(act,here,bombs,ready,hp,equipped,boosted,player.CurrentMp);
            if (shot.Number==0) break;
            bool ground=shot.Number==44;
            var target=ground ? 0xE0000000 : shot.Target==0 ? player.GameObjectId : shot.Target;
            uint id=p.ActionIds[shot.Number];
            if (manager->GetActionStatus(ActionType.Action,id,target)!=0)
            {
                unavailable[shot.Number]=now+450;
                ready.Remove(shot.Number);
                equipped.Remove(shot.Number);
                continue;
            }
            Vector3 point=default;
            if (shot.Target!=0)
            {
                var mob=actors.Single(x=>x.GameObjectId==shot.Target);
                point=mob.Position;
                if (!ground && s.Targets.Target?.GameObjectId!=shot.Target) s.Targets.Target=mob;
                if (shot.Number is 50 or 118) manager->AutoFaceTargetPosition(&point,mob.GameObjectId);
            }
            if (shot.Number is 103 or 109)
            {
                var face=player.Position+new Vector3(shot.Aim.X,0,shot.Aim.Y)*5;
                manager->AutoFaceTargetPosition(&face);
            }
            nextAction=now+550;
            bool sent=ground ? manager->UseActionLocation(ActionType.Action,id,target,&point)
                             : manager->UseAction(ActionType.Action,id,target);
            if (!sent)
            {
                unavailable[shot.Number]=now+1000;
                Rejections++;
                return Action($"Game rejected spell #{shot.Number}. Checking alternatives.");
            }
            fired=true;
            // The game's actual cast, animation lock and recast state above
            // determine when to weave an ability. Don't add a second GCD.
            nextAction=now+560;
            if (shot.Number==12) bristleAt=now;
            if (shot.Number==31)
            {
                var b=seen[shot.Target];
                seen[b.Id]=b with {Pulls=b.Pulls+1};
            }
            if (shot.Number==103) { channelAt=now; usedFlurry=true; }
            var name=p.Names.GetValueOrDefault(shot.Number,$"#{shot.Number}");
            return Action($"{name} · {bombs.Length} gas bomb(s) remaining.");
        }
        return Action("Check spell recasts and line of sight. Move to the center if out of range.");
    }
}
