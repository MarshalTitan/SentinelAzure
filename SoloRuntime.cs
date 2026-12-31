using SentinelCore.Diagnostics;

namespace SentinelAzure;

internal sealed partial class Feature
{
    private PlannedSpell? LiveLesson => expedition?.Plan ?? active ?? challenge?.Hunt ?? manualPlan;
    private long lastSoloChange,lastObservation,totemWaiting,soloPlanAt;
    private int collectingTotem;
    private bool idleReported;
    private (uint Zone,int Spell,int Learned,int X,int Z,uint Hp,ulong Target,uint TargetHp,bool Casting) observation;
    private PlannedSpell[]? soloScan;
    private WorkOrder? scannedQueue;

    // Only dispatched for a verified offer in the correct free shop or an
    // item that the game links to the selected spell in the player's bags.
    private HuntResult TotemStep(PlannedSpell lesson,long now)
    {
        int n=lesson.Spell.Number;
        if (collectingTotem!=0 || !progress.Totems.Contains(n) && !progress.Learned.Contains(n) &&
            reader.CanClaim(n))
        {
            collectingTotem=n;
            var claimResult=reader.Claim(n);
            if (claimResult.State==Activity.Running) return claimResult;
            collectingTotem=0;
            if (claimResult.State!=Activity.Learned) return claimResult;
            scanAt=0;
            totemWaiting=now;
            return new(Activity.Running,claimResult.Message);
        }
        if (services.Gui.GetAddonByName("FreeShop").IsVisible)
        {
            if (totemWaiting==0) totemWaiting=now;
            if (now-totemWaiting>90000) return new(Activity.Paused,"Close the totem shop, then resume.");
            return new(Activity.Running,"Close the free shop to use the verified totem.");
        }
        totemWaiting=0;
        return reader.UseTotem(n);
    }

    internal static SignalKind FaultKind(string message)
    {
        bool Has(string part)=>message.Contains(part,StringComparison.OrdinalIgnoreCase);
        if (Has("teleport") || Has("Lifestream")) return SignalKind.TeleportFailed;
        if (Has("navigation") || Has("waypoint") || Has("path") || Has("mesh")) return SignalKind.NavigationFailed;
        if (Has("defeat") || Has("wipe") || Has("dead")) return SignalKind.Death;
        if (Has("conflict") || Has("rotation") || Has("controller")) return SignalKind.ControllerFailed;
        if (Has("prerequisite") || Has("plugin") || Has("provider")) return SignalKind.DependencyFailed;
        if (Has("timed out") || Has("timeout")) return SignalKind.TimedOut;
        if (Has("interrupt")) return SignalKind.Interrupted;
        if (Has("duty") || Has("register") || Has("exit")) return SignalKind.WorkflowFailed;
        return SignalKind.ActionFailed;
    }

    private void ReportFault(string reason,int number)
    {
        // Rewind accepts only bounded numeric values. Leave the actionable
        // reason and source in the character's own history.
        signals?.Emit(FaultKind(reason),Math.Clamp(number,0,100000));
    }

    private void ObserveSolo(long now)
    {
        if (!running || character.Queue is not {} order || now-lastObservation<1000 ||
            services.Objects.LocalPlayer is not {} player) return;
        lastObservation=now;
        if (LiveLesson is not {} lesson)
        {
            lastSoloChange=now;
            idleReported=false;
            return;
        }
        var actor=services.Targets.Target;
        uint hp=actor is Dalamud.Game.ClientState.Objects.Types.IBattleChara battle ? battle.CurrentHp : 0;
        var sample=(progress.Territory,lesson.Spell.Number,progress.Learned.Count,
            (int)player.Position.X,(int)player.Position.Z,player.CurrentHp,actor?.GameObjectId??0,hp,player.IsCasting);
        if (sample!=observation)
        {
            if (sample.Item2!=observation.Spell)
                signals?.Emit(SignalKind.TargetChanged,lesson.Spell.Number);
            observation=sample;
            lastSoloChange=now;
            idleReported=false;
        }
        else if (!idleReported && now-lastSoloChange>=60000)
        {
            idleReported=true;
            signals?.Emit(SignalKind.Stuck,lesson.Spell.Number);
            character.Record($"No observed progress for 60s · #{lesson.Spell.Number} · {lesson.Pick.Source.Id} · " +
                $"attempt {SoloPlan.Attempts(lesson.Spell,order)+1} · {status}");
            Changed();
        }
    }

    private void RefreshSoloPlan(long now)
    {
        if (settings.Page!=14 || now<soloPlanAt && scannedQueue==character.Queue) return;
        scannedQueue=character.Queue;
        var order=scannedQueue is { SoloRun:true } ? scannedQueue : new WorkOrder {Mode=RunMode.Solo};
        var goal=order.Mode switch { RunMode.World=>Goal.OpenWorld, RunMode.Totems=>Goal.Totems, _=>Goal.RemainingSpells };
        soloScan=Objectives.Plan(Context,character,order,goal);
        soloPlanAt=now+3000;
    }
}
