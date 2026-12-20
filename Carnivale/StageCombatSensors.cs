using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;
using ActionRow=Lumina.Excel.Sheets.Action;
using NativeActor=FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara;
using NativeCharacter=FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using NativeObject=FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using static SentinelAzure.StageCombatRules;

namespace SentinelAzure;

internal sealed unsafe partial class StageCombat
{
    private readonly Dictionary<uint,string> names=[];
    private static Dictionary<uint,float> Statuses(IBattleChara actor)
    {
        Dictionary<uint,float> result=[];
        foreach (var status in actor.StatusList)
            if (status.StatusId!=0) result[status.StatusId]=Math.Abs(status.RemainingTime);
        return result;
    }

    private string Name(IBattleNpc npc)
    {
        if (npc.NameId==0) return npc.Name.TextValue;
        if (!names.TryGetValue(npc.NameId,out var name))
        {
            var row=s.Data.GetExcelSheet<BNpcName>(Dalamud.Game.ClientLanguage.English).GetRowOrDefault(npc.NameId);
            name=row?.Singular.ExtractText()??npc.Name.TextValue;
            names[npc.NameId]=name;
        }
        return name;
    }

    private static bool Hostile(IBattleNpc npc) =>
        npc.Address!=0 && npc.GameObjectId is not (0 or 0xE0000000) && npc.IsTargetable &&
        !npc.IsDead && npc.CurrentHp>0 && npc.BattleNpcKind is BattleNpcSubKind.Combatant or BattleNpcSubKind.BNpcPart &&
        ActionManager.ClassifyTarget((NativeCharacter*)npc.Address)==ActionManager.TargetCategory.Enemy;

    private Foe[] Enemies(long now)
    {
        var list=new List<Foe>();
        var actions=s.Data.GetExcelSheet<ActionRow>(Dalamud.Game.ClientLanguage.English);
        foreach (var obj in s.Objects)
        {
            if (obj.Address==0 || obj.GameObjectId==0) continue;
            Vector2 pos=new(obj.Position.X,obj.Position.Z);
            if (!float.IsFinite(pos.X) || !float.IsFinite(pos.Y)) continue;
            if (obj.ObjectKind==ObjectKind.EventObj && Hazard(obj.BaseId))
            {
                if (((NativeObject*)obj.Address)->EventState!=7)
                    list.Add(new Foe { Id=obj.GameObjectId,BaseId=obj.BaseId,Pos=pos,Targetable=false,
                        Rotation=obj.Rotation,Name=obj.Name.TextValue,Radius=obj.HitboxRadius });
                continue;
            }
            if (obj is not IBattleNpc npc || npc.BattleNpcKind is BattleNpcSubKind.Pet or
                BattleNpcSubKind.Buddy or BattleNpcSubKind.NpcPartyMember) continue;
            uint cast=npc.IsCasting?npc.CastActionId:0;
            if ((npc.IsDead || npc.CurrentHp==0) && health.GetValueOrDefault(npc.GameObjectId)>0)
            {
                health[npc.GameObjectId]=0;
                damageAt=now;
            }
            // Dying jellies can still be casting. Untargetable helpers supply
            // the real geometry of telegraphs and must remain in the frame.
            if (cast==0 && (npc.IsDead || npc.CurrentHp==0 && npc.BaseId!=0x2726)) continue;
            var action=cast==0?null:actions.GetRowOrDefault(cast);
            Vector2? targetPoint=null;
            float rotation=npc.Rotation;
            if (cast!=0)
            {
                var actor=(NativeActor*)npc.Address;
                var info=actor->GetCastInfo();
                if (info!=null && info->ActionId==cast)
                {
                    var location=info->TargetLocation;
                    var point=new Vector2(location.X,location.Z);
                    if (InArena(point)) targetPoint=point;
                    // The actor's cast heading is distinct from the rotation
                    // stored with the target location and from visual facing.
                    rotation=CastHeading(actor->CastRotation,info->Rotation,rotation);
                }
            }
            if (targetPoint==null && cast!=0 && npc.CastTargetObjectId is not (0 or 0xE0000000) &&
                s.Objects.SearchById(npc.CastTargetObjectId) is {} victim)
                targetPoint=new(victim.Position.X,victim.Position.Z);
            list.Add(new Foe
            {
                Id=npc.GameObjectId,BaseId=npc.BaseId,NameId=npc.NameId,Name=Name(npc),
                Pos=pos,Radius=npc.HitboxRadius,Rotation=rotation,
                Hp=Percent(npc.CurrentHp,npc.MaxHp),CurrentHp=npc.CurrentHp,MaxHp=npc.MaxHp,
                Targetable=Hostile(npc),Cast=cast,CastName=action?.Name.ExtractText()??"",
                Interruptible=cast!=0 && npc.IsCastInterruptible,
                Left=cast==0?0:CastLeft(npc.BaseCastTime,npc.TotalCastTime,npc.CurrentCastTime,action?.Cast100ms??0),
                CastPos=targetPoint,CastTarget=cast==0?0:npc.CastTargetObjectId,
                Shape=action?.CastType??0,Range=action?.EffectRange??0,Width=action?.XAxisModifier??0,
                Status=Statuses(npc)
            });
        }
        return list.ToArray();
    }

    internal static float CastHeading(float cast,float target,float facing)=>
        float.IsFinite(cast)?cast:float.IsFinite(target)?target:facing;

    // TotalCastTime includes a visual offset. Use the actual enemy deadline
    // for interrupts. Keep the footprint until IsCasting clears, even on
    // the last frame, and tolerate a missing duration on the first sample.
    internal static float CastLeft(float duration,float display,float elapsed,int cast100ms)
    {
        static bool Valid(float value)=>float.IsFinite(value) && value>0;
        float total=Valid(duration)?duration:Valid(display)?display:cast100ms*.1f;
        return total<=0 ? 0 : Math.Max(.01f,total-(Valid(elapsed)?elapsed:0));
    }
}
