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

    private HuntResult Cast(Intent intent,Battle frame,IPlayerCharacter player,Progress p,ActionManager* am,long now)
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
        var mode=TargetMode(row.TargetArea,row.CanTargetHostile,row.CanTargetSelf,target!=null,point.HasValue);
        if (mode==Aim.Invalid) return Defer(n,now,"This action needs a different target.");
        bool enemy=mode==Aim.Enemy;
        ulong targetId=mode==Aim.Ground?0xE0000000:enemy?target!.GameObjectId:player.GameObjectId;
        var location=player.Position;
        float range=ActionManager.GetActionRange(id);
        if (range<=0) range=row.Range;
        if (row.TargetArea)
        {
            if (point is not {} place || !InArena(place) || !InRange(frame.Pos,place,range))
                return Defer(n,now,"Ground target is out of range.");
            location=new(place.X,player.Position.Y,place.Y);
        }
        else if (enemy)
        {
            if (!InRange(frame.Pos,new(target!.Position.X,target.Position.Z),range,target.HitboxRadius+player.HitboxRadius) ||
                !ActionManager.CanUseActionOnTarget(id,(NativeObject*)target.Address) ||
                ActionManager.GetActionInRangeOrLoS(id,(NativeObject*)player.Address,(NativeObject*)target.Address)!=0)
                return Defer(n,now,"Rechecking enemy range and line of sight.");
        }
        else if (point is {} direction && row.EffectRange>0)
        {
            float radius=frame.Targets.FirstOrDefault(t=>Vector2.DistanceSquared(t.Pos,direction)<.1f)?.Radius??0;
            if (!InRange(frame.Pos,direction,row.EffectRange,radius+player.HitboxRadius))
                return Defer(n,now,"Rechecking the area attack's reach.");
        }
        if (am->GetActionStatus(ActionType.Action,id,targetId)!=0)
            return Defer(n,now,$"Waiting for a usable spell. #{n} is unavailable.");
        if (enemy && s.Targets.Target?.GameObjectId!=targetId) s.Targets.Target=target;
        if (!row.TargetArea && point is {} aim) Face(am,player,aim);
        bool accepted=row.TargetArea
            ? am->UseActionLocation(ActionType.Action,id,targetId,&location)
            : am->UseAction(ActionType.Action,id,targetId);
        if (!accepted) return Defer(n,now,$"The game rejected spell #{n}.");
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
