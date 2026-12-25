using System.Numerics;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace SentinelAzure;

// A registration, one traversal and one verified encounter. Re-entry always
// goes through the shared planner so learned spells, pins and limits apply.
internal sealed unsafe class DungeonRun(Services s,Hunter hunter,DutyNavigation nav,DungeonEntry entry,
    PlannedSpell plan,ulong owner,long started)
{
    private enum Phase { Queue, Arrive, Navigate, Handoff, Teach, Recover, Leave }
    private Phase phase;
    private readonly DungeonCombat trash=new(s);
    private readonly DungeonExit exit=new(s);
    private readonly DutyLesson quest=new(s,automaticRoute:true);
    private readonly TeacherEncounter teacher=new(s);
    private readonly DungeonTeacher lesson=DungeonTeachers.Find(plan.Pick.Source)!;
    private readonly ReturnCheck check=new();
    private readonly DungeonRecovery recovery=new(s,plan.Pick.Source,owner);
    private long since,probeAt,lastMove;
    private long preparing,buffAt;
    private Vector3 spot;
    private bool learned,verifiedKill;
    internal bool Recovering=>recovery.Returning || phase is Phase.Recover or Phase.Leave ||
        phase!=Phase.Queue && s.Objects.LocalPlayer is {IsDead:true};
    internal bool VerifiedKill=>verifiedKill;
    internal bool Wiped=>recovery.Wiped;
    internal PlannedSpell Plan=>plan;
    private AzureSource Site=>plan.Pick.Source;
    private static HuntResult Wait(string message)=>new(Activity.Running,message);
    private static HuntResult Pause(string message)=>new(Activity.Paused,message);

    internal static string? Eligibility(Progress p,AzureSource site,DungeonTeacher row,bool equip)
    {
        if (!p.Valid || !p.OnBlue || p.PartySize>1 || !row.Automatic || DungeonTeachers.Find(site)!=row ||
            !p.Duties.GetValueOrDefault(site.DutyId) ||
            p.Rules.GetValueOrDefault(site.DutyId) is not {Undersized:true,HighEnd:false,Alliance:false,Capacity:4} ||
            !p.DutyLevels.TryGetValue(site.DutyId,out int level) || p.Level<level)
            return "Requires an unlocked, unrestricted solo dungeon and the required Blue Mage level.";
        var kit=equip?p.Learned:p.Equipped;
        if (!kit.Contains(1)) return "Equip Water Cannon or enable automatic sets.";
        if (p.Level-level<10 && (!kit.Contains(91) || !kit.Contains(30) || !kit.Overlaps([13,58,108])))
            return "Near the duty level, bring Basic Instinct, Mighty Guard and a heal.";
        if (row.Number==41 && !kit.Overlaps([36,35]) &&
            !(p.Level<=32 && kit.Contains(17) || p.Level<=50 && kit.Contains(24)))
            return "Bring 1000 Needles or Missile to weaken Galvanth safely.";
        return null;
    }

    internal static void Account(WorkOrder q,Character character,PlannedSpell target,Activity result,
        bool verifiedKill=true,bool wiped=false)
    {
        string key=target.Pick.Source.Id;
        if (result==Activity.Learned)
        {
            q.SkippedQuests.Clear();
            q.Completed++;
            character.Acquired++;
            q.Problems.Remove(key);
        }
        else if (result==Activity.Attempt)
        {
            q.Count(key);
            q.Problems[key]=!character.Preferences.RepeatDungeonsUntilLearned && q.Attempts[key]>=character.Preferences.MaxAttempts ?
                "Dungeon attempt limit reached." : wiped ? "Defeated. Retrying the dungeon." :
                "Spell still missing after the dungeon.";
        }
        else return;
        if (verifiedKill || result==Activity.Learned) character.Kills++;
    }

    internal sealed class ReturnCheck
    {
        private Progress? last;
        private long first;
        internal Activity Read(Progress p,int spell,bool confirmed,bool sent,bool outside,bool restored,long now)
        {
            if (!sent || !outside || !restored || !p.Valid || !p.OnBlue || p.Territory==0) return Activity.Running;
            if (last==null || last.Territory!=p.Territory) { last=p; first=now; return Activity.Running; }
            if (ReferenceEquals(last,p) || now-first<1500) return Activity.Running;
            if (p.Learned.Contains(spell)) return Activity.Learned;
            return confirmed ? Activity.Paused : Activity.Attempt;
        }
    }

    internal bool Stop()
    {
        recovery.Stop();
        entry.Reset();
        trash.Dispose();
        quest.Dispose();
        teacher.Dispose();
        return !nav.Owned || nav.Stop();
    }

    private bool Protected(IBattleNpc npc)=>lesson.Matches(npc.NameId,npc.BaseId);

    internal static int Prepare(ISet<int> equipped,bool instinct,bool guard) =>
        !instinct && equipped.Contains(91) ? 91 : !guard && equipped.Contains(30) ? 30 : 0;

    internal static bool Reachable(DungeonTeacher row,uint name,uint model,bool targetable,bool alive,
        float distance,float radii,bool combat,bool engaged,bool selected=false) =>
        row.Matches(name,model) && targetable && alive && (!combat || engaged) &&
        (row.Number is 10 or 41 ? distance<=(selected?25:20) : distance-radii<=(selected?30:20));

    private void Advance(Phase value,long now)
    {
        phase=value;
        since=now;
        probeAt=0;
    }

    internal HuntResult Tick(Progress p,long now)
    {
        if (!p.Valid || !p.OnBlue || owner==0 || owner!=s.Player.ContentId || s.Player.ClassJob.RowId!=36 ||
            s.Client.IsPvP || s.Party.Length>1 || s.Party.IsAlliance ||
            s.Condition.Any(LoggingOut,DutyRecorderPlayback,ParticipatingInCrossWorldPartyOrAlliance) ||
            s.Objects.LocalPlayer is not {Address:not 0} player)
            return Pause("Check your character, party and duty. Azure stopped the solo route.");
        if (now-started>2400000 && !Recovering) return Pause("The dungeon route timed out.");
        bool bound=s.Condition.Any(BoundByDuty,BoundByDuty56,BoundByDuty95);
        uint duty=s.Duty.ContentFinderCondition.RowId;
        bool same=s.Client.TerritoryType==Site.TerritoryId && duty==Site.DutyId;
        bool dead=player.IsDead || player.CurrentHp==0 || s.Condition[Unconscious];
        if (dead && same && bound) recovery.ObserveDeath();
        if (recovery.Returning && phase is not (Phase.Recover or Phase.Leave))
        {
            // AutoDuty can also react to death. Relinquish the owned session
            // immediately and stop issuing combat commands before any return.
            trash.Stop();
            quest.Stop();
            teacher.Stop();
            if (nav.Owned && !nav.Stop()) return Pause("Check AutoDuty before retrying the dungeon.");
            learned=p.Learned.Contains(lesson.Number);
            Advance(Phase.Recover,now);
        }
        if (phase is Phase.Leave or Phase.Recover && !same)
        {
            bool expected=exit.Sent || recovery.Returning;
            if (!expected || duty!=0 && duty!=Site.DutyId || now-since>100000)
                return Pause("The dungeon changed before Azure could verify the return.");
            bool outside=!dead && !bound && duty==0 && !s.Duty.IsDutyStarted && !s.Condition[InCombat] &&
                s.Client.TerritoryType!=Site.TerritoryId && s.Client.TerritoryType==p.Territory;
            return check.Read(p,lesson.Number,learned,expected,outside,outside && entry.Restore(owner),now) switch
            {
                Activity.Learned=>new(Activity.Learned,"Learned. Verified after returning from the dungeon."),
                Activity.Attempt=>new(Activity.Attempt,(Wiped?"Defeated. ":"Dungeon visit finished. ")+
                    "Spell still missing. Checking the next attempt."),
                Activity.Paused=>Pause("Spellbook changed after leaving. Check the spell and resume."),
                _=>Wait("Verifying the spellbook and restoring Duty Finder settings.")
            };
        }
        if (dead && !recovery.Returning) return Pause("Defeated outside the registered dungeon. Check the character.");
        if (now>=probeAt)
        {
            probeAt=now+500;
            if (nav.Owned && !nav.StillOwned()) return Pause("AutoDuty stopped or its settings changed. Check the path.");
            if (hunter.ControllerConflict(nav.Owned) is {} conflict) return Pause(conflict);
        }
        if (phase==Phase.Queue)
        {
            if (!entry.Accepted)
            {
                if (!p.Equipped.Contains(1) || p.Learned.Contains(lesson.Number))
                    return Pause("The selected spell or equipped set changed before entry.");
                return entry.Tick(Site,owner,now);
            }
            if (!same || !bound)
                return now-started>165000 || duty!=0 && duty!=Site.DutyId ?
                    Pause("Could not verify entry into the selected dungeon.") : Wait("Waiting for the selected dungeon.");
            Advance(Phase.Arrive,now);
        }
        if (!same || !bound)
            return (exit.Sent || recovery.Returning) && now-since<75000 ? Wait("Leaving the dungeon.") :
                Pause("Unexpected duty change. Check the selected route.");
        if (dead) return Wait(recovery.Revive(now));
        if (phase==Phase.Recover)
        {
            learned|=p.Learned.Contains(lesson.Number);
            if (s.Condition[InCombat] || player.IsCasting || now-since<3500 ||
                s.Condition.Any(WatchingCutscene,WatchingCutscene78,OccupiedInCutSceneEvent))
                return Wait(Wiped?"Waiting for revival and the encounter reset.":"Dungeon complete. Checking the spellbook.");
            Advance(Phase.Leave,now);
        }
        if (phase==Phase.Leave) return exit.Tick(Site,owner,now);

        if (!DungeonExit.Solo(s))
            return Pause("Cannot confirm a solo unrestricted dungeon with level sync off.");
        recovery.Watch();
        var ui=UIState.Instance();
        if (ui==null || ui->WeaponState.AutoAttackState.Get() && !ui->WeaponState.AutoAttackState.Set(false))
            return Pause("Disable auto-attack to protect the spell teacher.");
        if (phase==Phase.Arrive)
        {
            if (now-since>150000) return Pause("Dungeon start timed out. Check MTR and AutoDuty’s vnavmesh dependency.");
            if (!s.Duty.IsDutyStarted || s.Condition.Any(WatchingCutscene,WatchingCutscene78,OccupiedInCutSceneEvent) ||
                !nav.Mesh()) return Wait("Waiting for the duty start and navigation mesh.");
            if (player.StatusList.Any(x=>x.StatusId is 1720 or 1724 or 3631))
                return Wait("Waiting for the damage shield to expire before moving.");
            if (!s.Condition[InCombat])
            {
                if (preparing==0) preparing=now;
                int spell=Prepare(p.Equipped,player.StatusList.Any(x=>x.StatusId==2498),
                    player.StatusList.Any(x=>x.StatusId==1719));
                if (player.IsCasting || now<buffAt) return Wait("Confirming solo buffs before moving.");
                if (spell!=0 && now-preparing<12000)
                {
                    var am=ActionManager.Instance();
                    uint action=DungeonCombat.ActionId(spell);
                    if (am!=null && am->BlueMageActions.Contains(action) && am->AnimationLock<=0 &&
                        am->GetActionStatus(ActionType.Action,action,player.GameObjectId)==0 &&
                        am->UseAction(ActionType.Action,action,player.GameObjectId)) buffAt=now+2000;
                    return Wait(spell==91?"Preparing Basic Instinct.":"Preparing Mighty Guard.");
                }
            }
            if (nav.Begin(Site.TerritoryId) is {} reason) return Pause(reason);
            Advance(Phase.Navigate,now);
            lastMove=now;
            spot=player.Position;
            return Wait("AutoDuty started. Azure is watching for "+Site.Enemy+".");
        }
        if (phase==Phase.Navigate)
        {
            bool combat=s.Condition[InCombat];
            // AutoDuty can stop near a selected boss at up to 30 yalms.
            // A protected target must go directly to the no-damage approach.
            ulong selectedId=s.Targets.Target?.GameObjectId??0;
            if (s.Objects.OfType<IBattleNpc>().Any(m=>m.Address!=0 && Reachable(lesson,m.NameId,m.BaseId,
                m.IsTargetable,!m.IsDead && m.CurrentHp>0,Vector3.Distance(player.Position,m.Position),
                player.HitboxRadius+m.HitboxRadius,combat,m.TargetObjectId==player.GameObjectId ||
                m.StatusFlags.HasFlag(Dalamud.Game.ClientState.Objects.Enums.StatusFlags.InCombat),
                m.GameObjectId==selectedId && !nav.Moving())))
            {
                if (!nav.Stop()) return Pause("Unable to confirm AutoDuty stopped at the teacher.");
                trash.Stop();
                Advance(Phase.Handoff,now);
            }
            else
            {
                if (Vector3.Distance(spot,player.Position)>1.5f || combat && trash.Active)
                { lastMove=now; spot=player.Position; }
                if (now-lastMove>75000) return Pause("No path or combat progress. Check the AutoDuty route to "+Site.Enemy+".");
                if (nav.Approaching)
                {
                    var approach=nav.Approach(0,Protected,now);
                    return approach.State==Activity.Unavailable ? Wait(approach.Message) : approach;
                }
                bool moving=nav.Moving();
                ulong target=s.Targets.Target is IBattleNpc selected && !Protected(selected) ? selected.GameObjectId : 0;
                var result=trash.Tick(p,now,Protected,!moving && (target!=0 || now-lastMove>2500),target,nav);
                if (result.State!=Activity.Unavailable) return result;
                if (!nav.ResumeCombatRoute()) return Pause("Cannot confirm AutoDuty ownership after combat.");
                if (trash.ApproachId!=0)
                {
                    var step=nav.Approach(trash.ApproachId,Protected,now);
                    if (step.State!=Activity.Unavailable) return step;
                }
                return Wait($"AutoDuty · Traveling to {Site.Enemy}. Azure controls combat.");
            }
        }
        if (phase==Phase.Handoff)
        {
            if (now-since>12000) return Pause("Check movement or casting at the dungeon teacher.");
            if (!nav.Idle() || nav.Moving() || player.IsCasting || now-since<300)
                return Wait("Confirming navigation and previous casts have stopped.");
            Advance(Phase.Teach,now);
        }
        var fight=DutyLesson.Supports(Site) ? quest.Tick(plan,p,now) : teacher.Tick(plan,p,now);
        if (fight.State is not (Activity.Learned or Activity.Attempt))
            return now-since>280000 ? Pause("The teacher encounter timed out.") : fight;
        learned=fight.State==Activity.Learned;
        verifiedKill=true;
        Advance(Phase.Leave,now);
        return Wait(fight.Message+" Checking for a safe exit.");
    }
}
