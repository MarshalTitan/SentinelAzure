using System.Numerics;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using NativeObject=FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using ActionRow=Lumina.Excel.Sheets.Action;
using static SentinelAzure.StageCombatRules;

namespace SentinelAzure;

internal sealed unsafe partial class StageCombat
{
    private static bool Face(ActionManager* am,IPlayerCharacter player,Vector2 point)
    {
        var delta=point-new Vector2(player.Position.X,player.Position.Z);
        if (!float.IsFinite(delta.LengthSquared()) || delta.LengthSquared()<.001f) return false;
        var position=new Vector3(point.X,player.Position.Y,point.Y);
        am->AutoFaceTargetPosition(&position);
        return true;
    }

    private HuntResult Cast(Intent intent,Battle frame,IPlayerCharacter player,Progress p,ActionManager* am,long now,bool still)
    {
        int n=intent.Spell;
        if (n<=0 || !frame.Equipped.Contains(n) || !p.ActionIds.TryGetValue(n,out uint id) ||
            id==0 || !am->BlueMageActions.Contains(id) ||
            s.Data.GetExcelSheet<ActionRow>().GetRowOrDefault(id) is not {} row || row.IsPvP)
            return Pause($"Active Blue Magic spell #{n} could not be verified.");
        if (!frame.Can(n)) return Running($"Waiting for spell #{n}.");
        IBattleNpc? target=null;
        if (intent.Target!=0 && intent.Target!=player.GameObjectId)
        {
            if (frame.Targets.FirstOrDefault(e=>e.Id==intent.Target) is not {} selected ||
                s.Objects.SearchById(intent.Target) is not IBattleNpc current ||
                current.BaseId!=selected.BaseId || !Hostile(current))
                return Running("Rechecking the selected enemy.");
            target=current;
        }
        var point=intent.Point;
        if (point==null && target!=null) point=new(target.Position.X,target.Position.Z);
        var foe=target!=null ? frame.Targets.FirstOrDefault(x=>x.Id==target.GameObjectId) :
            point is {} center ? frame.Targets.FirstOrDefault(x=>Vector2.DistanceSquared(x.Pos,center)<.1f) : null;
        HuntResult Denied(string why)
        {
            string message=foe==null?$"#{n} - {why}":StageEngage.Describe(frame,foe,n,why);
            engage.Remember(foe?.Id??0,n,now,message);
            return Defer(n,now,message);
        }
        HuntResult Approach(float reach,bool sight,string reason)
        {
            if (foe==null || n==7) return Denied(reason);
            var recovery=engage.Begin(frame,foe,n,reach,sight,reason);
            if (recovery.Kind==Play.Pause) return Pause(recovery.Reason);
            if (recovery.Kind==Play.Move && recovery.Point is {} endpoint)
                return Walk(player.Position,endpoint,recovery.Reason,now);
            engage.Remember(foe.Id,n,now,recovery.Reason);
            return Defer(n,now,recovery.Reason);
        }
        var mode=TargetMode(row.TargetArea,row.CanTargetHostile,row.CanTargetSelf,target!=null,point.HasValue);
        if (mode==Aim.Invalid) return Denied("This action needs a different target.");
        bool enemy=mode==Aim.Enemy;
        ulong targetId=mode==Aim.Ground?0xE0000000:enemy?target!.GameObjectId:player.GameObjectId;
        var location=player.Position;
        uint adjusted=am->GetAdjustedActionId(id);
        if (adjusted==0) return Denied("The adjusted action could not be verified.");
        float range=ActionManager.GetActionRange(adjusted);
        if (range<=0) range=row.Range;
        if (range<=0 && (enemy || row.TargetArea)) range=Tactics.Reach(n);
        if ((enemy || row.TargetArea) && (range<=0 || !float.IsFinite(range)))
            return Denied("The spell's range could not be verified.");
        if (row.TargetArea)
        {
            if (point is not {} place || !InArena(place)) return Denied("Invalid ground position.");
            if (!InRange(frame.Pos,place,range))
                return Approach(range,false,$"ground target beyond {range:0.#}y");
            location=new(place.X,player.Position.Y,place.Y);
        }
        else if (enemy)
        {
            var mob=target!;
            float reach=range+mob.HitboxRadius;
            if (!InRange(frame.Pos,new(mob.Position.X,mob.Position.Z),range,mob.HitboxRadius+player.HitboxRadius))
                return Approach(reach,false,$"beyond {range:0.#}y range");
            if (s.Targets.Target?.GameObjectId!=targetId) s.Targets.Target=mob;
            var facing=mob.Position;
            am->AutoFaceTargetPosition(&facing,targetId);
            var actor=(NativeObject*)mob.Address;
            uint code=ActionManager.GetActionInRangeOrLoS(adjusted,(NativeObject*)player.Address,actor);
            if (StageEngage.TooFar(code)) return Approach(reach,false,$"out of range ({code})");
            if (!ActionManager.CanUseActionOnTarget(adjusted,actor))
                return Denied($"Cannot use action {adjusted} on this target (range check {code}).");
            if (!StageEngage.FacingAllowed(code))
                return Approach(reach,true,$"range or sight check {code}");
        }
        else if (point is {} direction && row.EffectRange>0)
        {
            float radius=foe?.Radius??0;
            if (!InRange(frame.Pos,direction,row.EffectRange,radius+player.HitboxRadius))
                return Approach(row.EffectRange+radius,false,$"outside {row.EffectRange}y area attack");
        }
        if (!enemy && !row.TargetArea && point is {} aim) Face(am,player,aim);
        bool hardcast=StageMotion.NeedsStop(row.Cast100ms) &&
            ActionManager.GetAdjustedCastTime(ActionType.Action,adjusted)!=0;
        if (hardcast && !still) return Running($"Stopping before casting #{n}.");
        uint status=am->GetActionStatus(ActionType.Action,id,targetId);
        if (enemy && StageEngage.TooFar(status))
            return Approach(range+target!.HitboxRadius,false,$"out of range ({status})");
        if (status!=0) return Denied($"Game action status {status}.");
        bool accepted=row.TargetArea
            ? am->UseActionLocation(ActionType.Action,id,targetId,&location)
            : am->UseAction(ActionType.Action,id,targetId);
        if (!accepted) { Rejections++; return Denied("The game rejected the action request."); }
        engage.Reset();
        defense.Requested(hardcast,now);
        requested=id;
        requestedNumber=n;
        lastRequest=lastUse[n]=now;
        nextCommand=now+575;
        return Running(intent.Reason);
    }

    private HuntResult Defer(int n,long now,string message)
    {
        rejected[n]=now+750;
        return Running(message);
    }
}
