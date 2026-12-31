using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using SentinelCore.Diagnostics;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace SentinelAzure;

internal sealed partial class Hunter
{
    internal bool OwnFieldFight(ulong character,string source) =>
        owner!=0 && owner==character && active==source && engaged && mobId!=0;
}

internal sealed partial class Feature
{
    private long fieldDeathAt;
    private bool fieldReturnSent;

    internal static bool MayReturn(bool armed,bool dead,bool ready,bool offered,bool sent,long elapsed) =>
        armed && dead && ready && !offered && !sent && elapsed is >=5000 and <90000;

    // Only a confirmed knockout during our own field engagement can arm this.
    // Use the same return operation as Sentinel Train. Never answer a dialog
    // or accept a raise on the player's behalf.
    private unsafe bool FieldRecovery(WorkOrder q,PlannedSpell plan,long now)
    {
        if (fieldDeathAt==0)
        {
            if (!fresh || !character.Preferences.DeathRecovery || !plan.Pick.Source.World ||
                services.Objects.LocalPlayer is not {IsDead:true,CurrentHp:0} ||
                !hunter.OwnFieldFight(owner,plan.Pick.Source.Id) || services.Client.TerritoryType!=plan.Pick.Source.TerritoryId)
                return false;
            fieldDeathAt=now;
            fieldReturnSent=false;
            hunter.Stop();
            signals?.Emit(SignalKind.Death,plan.Spell.Number);
            Record($"Defeated on #{plan.Spell.Number} · {plan.Pick.Source.Id}. Checking return to home point.");
        }
        if (!fresh) return true;
        if (now-fieldDeathAt>=90000 || !character.Preferences.DeathRecovery || !lease.IsHeld ||
            owner==0 || services.Player.ContentId!=owner || !progress.OnBlue || services.Client.IsPvP ||
            services.Party.Length>1 || services.Condition.Any(BoundByDuty,BoundByDuty56,BoundByDuty95,LoggingOut))
        {
            EndRun("Field recovery interrupted. Check your character and resume when ready.",false);
            return true;
        }
        if (services.Objects.LocalPlayer is not {} player) return true;
        if (!player.IsDead && player.CurrentHp>0)
        {
            if (services.Condition.Any(InCombat,BetweenAreas,BetweenAreas51,Unconscious)) return true;
            string reason=$"Recovered after defeat by {plan.Pick.Source.Enemy}. Rechecking alternative camps.";
            q.Reject(plan.Pick.Source.Id,reason,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),true);
            character.Deferrals++;
            signals?.Emit(SignalKind.Recovery,plan.Spell.Number);
            SaveLesson(plan,"Defeated in the field");
            active=null;
            fieldDeathAt=scanAt=0;
            nextDecision=now+3500;
            Record(reason);
            return true;
        }
        status="Defeated. Waiting for safe recovery or a raise.";
        if (fieldReturnSent || services.Condition.Any(InCombat,BetweenAreas,BetweenAreas51,WatchingCutscene) ||
            services.Client.TerritoryType!=plan.Pick.Source.TerritoryId ||
            services.Gui.GetAddonByName("SelectYesno").IsVisible ||
            services.Gui.GetAddonByName("ContentsFinderConfirm").IsVisible) return true;
        var agent=AgentRevive.Instance();
        var ui=UIState.Instance();
        if (agent==null || ui==null || agent->Revive!=&ui->Revive) return true;
        if (MayReturn(services.Framework.IsInFrameworkUpdateThread,player.IsDead && player.CurrentHp==0,
            agent->State==ReviveState.Revivable && ui->Revive.State==ReviveState.Revivable,
            agent->ResurrectionTimeLeft>0 || agent->ResurrectingPlayerId is not (0 or 0xE0000000),
            fieldReturnSent,now-fieldDeathAt))
        {
            fieldReturnSent=true;
            if (!GameMain.ExecuteCommand(200,8))
                EndRun("Home point return declined. Revive and resume manually.",false);
        }
        return true;
    }
}
