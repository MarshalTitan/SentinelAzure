using SentinelCore.UI;
using System.Security.Cryptography;
using System.Text;

namespace SentinelAzure;

[Serializable]
public sealed class Settings : SentinelPreferences
{
    public Dictionary<string,Character> Characters = [];
    internal static string Key(ulong contentId) => Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes($"SentinelAzure/{contentId:X16}")));
}

public enum RunMode { Complete, All, World, Selected, Totems, Quests, Stages, Weekly, Achievements, Leveling, Solo, Dungeons, Trials, Raids }
public enum Goal { Prerequisites, Level, JobQuests, Totems, OpenWorld, Instances, Stages, Achievements, Weekly, RemainingSpells, Log }

public sealed class Character
{
    public AzurePreferences Preferences = new();
    public LoadoutRecovery Backup = new();
    public HashSet<int> Selected = [], Stages = [];
    public Dictionary<int,int[]> Include = [], Exclude = [];
    public Dictionary<int,int> Rank = [];
    public List<Goal> Priority = [..Enum.GetValues<Goal>()];
    public bool AutoEquip = true, Teleport, Tracker = true, UseQuests = true;
    public bool AllowFares, ShareProgress;
    public bool PrepareStages = true, ReturnToCity, RespectScheduler = true;
    public bool AutomateStages = true;
    // Preserve an explicit opt-out from the single-stage release.
    [Newtonsoft.Json.JsonProperty("AutomateStage11")]
    private bool LegacyStageOption { set=>AutomateStages=value; }
    public int MaxGil = 1000, RepairAt = 10;
    internal int FareLimit => AllowFares ? MaxGil : 0;
    public WorkOrder? Queue;
    public List<string> History = [];
    public List<StageAttempt> Runs = [];
    public Dictionary<int,long> BestStage = [];
    public List<LessonResult> Lessons = [];
    public int Acquired, Kills, CompletedQuests, Deferrals;
    public long Seconds;
    public int[] Known = [], Clears = [];
    public int Level;
    public uint[] Quests = [], Weekly = [], Achievements = [], Log = [];

    internal void Normalize()
    {
        Runs=(Runs??[]).Where(r=>r is {Stage:>=1 and <=32,Start:>0 and <253402300799999,Equipped:not null,EnemyActions:not null,Mechanics:not null}).Take(100).ToList();
        BestStage??=[];
        Lessons=(Lessons??[]).Where(r=>r is {Unix:>0 and <253402300799}).Take(300).ToList();
        Priority = Priority.Concat(Enum.GetValues<Goal>()).Where(Enum.IsDefined).Distinct().ToList();
        Preferences??=new();
        if (!Enum.IsDefined(Preferences.SyncMode)) Preferences.SyncMode=DutySyncMode.Unsynced;
        Preferences.MaxAttempts = Math.Clamp(Preferences.MaxAttempts,1,1000);
        MaxGil = Math.Clamp(MaxGil,0,5000);
        RepairAt = Math.Clamp(RepairAt,1,50);
    }

    internal void Record(string text)
    {
        History.Insert(0,$"{DateTime.Now:MMM d HH:mm}  {text}");
        if (History.Count>150) History.RemoveRange(150,History.Count-150);
    }

    internal bool Observe(Progress p)
    {
        if (!p.Valid) return false;
        bool changed=Level!=p.Level;
        Level=p.Level;
        void Update<T>(ref T[] previous,IEnumerable<T> seen)
        {
            var list=seen.Order().ToArray();
            if (previous.SequenceEqual(list)) return;
            previous=list;
            changed=true;
        }
        void Save(ref uint[] previous,List<Objective> items)
        {
            if (items.Count>0 && items.All(x=>x.Done.HasValue))
                Update(ref previous,items.Where(x=>x.Done==true).Select(x=>x.Id));
        }
        Update(ref Known,p.Learned);
        if (p.StagesAvailable) Update(ref Clears,p.Cleared);
        Save(ref Quests,p.Quests);
        Save(ref Weekly,p.Weekly);
        Save(ref Achievements,p.Achievements);
        Save(ref Log,p.Log);
        return changed;
    }
}

public sealed class WorkOrder
{
    public RunMode Mode;
    public int[] Targets = [];
    public Dictionary<string,int> Attempts = [];
    public Dictionary<string,int> Misses = [], Failures = [];
    public HashSet<int> Credited = [];
    public int[]? StartedMissing;
    public bool SoloSession;
    internal bool SoloRun => SoloSession || Mode is RunMode.Solo or RunMode.Dungeons or RunMode.Trials or RunMode.Raids;
    internal bool Credit(int number)
    {
        if (!Credited.Add(number)) return false;
        if (StartedMissing==null) Completed++;
        return true;
    }
    internal void Miss(string id)
    {
        Count(id);
        Misses[id]=Misses.GetValueOrDefault(id)+1;
        Problems.Remove(id);
        RetryAfter.Remove(id);
        Failures.Remove(id);
    }
    public Dictionary<string,long> RetryAfter = [];
    public Dictionary<string,string> Problems = [];
    public HashSet<uint> SkippedQuests = [];
    public Dictionary<int,string> StageNotes = [];
    public int LevelKills, LevelsGained;
    public bool ContinueStages;
    public int FirstStage=1;
    public int Completed, Initial;
    public long Seconds;

    internal void Count(string id) => Attempts[id]=Attempts.GetValueOrDefault(id)+1;
    internal void Reject(string id,string reason,long now,bool temporary)
    {
        Count(id);
        Failures[id]=Failures.GetValueOrDefault(id)+1;
        Problems[id]=reason;
        RetryAfter[id]=temporary ? now+180 : long.MaxValue;
    }
    internal HashSet<string> Unavailable(long now) =>
        RetryAfter.Where(kv=>kv.Value>now).Select(kv=>kv.Key).ToHashSet();
    internal void RetryDeferred()
    {
        foreach (string id in Problems.Keys.Concat(Failures.Keys).Concat(RetryAfter.Keys).Distinct().ToArray())
        {
            if (Misses.TryGetValue(id,out int misses)) Attempts[id]=misses;
            else Attempts.Remove(id);
        }
        Failures.Clear();
        RetryAfter.Clear();
        Problems.Clear();
        SkippedQuests.Clear();
        StageNotes.Clear();
    }
    internal void Retry()
    {
        Attempts.Clear();
        Failures.Clear();
        Misses.Clear();
        RetryAfter.Clear();
        Problems.Clear();
        SkippedQuests.Clear();
    }
}

internal static class Objectives
{
    internal static string Label(Goal g) => g switch
    {
        Goal.Prerequisites=>"Unlock prerequisites", Goal.Level=>"Level Blue Mage",
        Goal.JobQuests=>"Job quests", Goal.Totems=>"Whalaqee totems", Goal.OpenWorld=>"Open world",
        Goal.Instances=>"Instanced spells", Goal.Stages=>"Masked Carnivale",
        Goal.Achievements=>"Achievements", Goal.Weekly=>"Weekly challenges",
        Goal.RemainingSpells=>"Other missing spells", _=>"Blue Mage Log"
    };

    internal static Goal[] Goals(WorkOrder order,Character c) => order.Mode switch
    {
        RunMode.Complete when order.ContinueStages=>[Goal.Stages,..c.Priority.Where(g=>g!=Goal.Stages)],
        RunMode.Complete=>[..c.Priority], RunMode.World=>[Goal.OpenWorld],
        RunMode.Leveling=>[Goal.Prerequisites,Goal.JobQuests,Goal.Level], RunMode.Totems=>[Goal.Totems],
        RunMode.Quests=>[Goal.Prerequisites,Goal.JobQuests,Goal.Level], RunMode.Stages=>[Goal.Stages],
        RunMode.Weekly=>[Goal.Weekly], RunMode.Achievements=>[Goal.Achievements],
        _=>[Goal.RemainingSpells]
    };

    internal static SpellSet Build(Progress p,Character c,LoadoutMode mode,int stage,PlannerContext? ctx=null)
    {
        var info=AzureStages.Find(stage);
        if (mode==LoadoutMode.Carnivale && info!=null && c.PrepareStages && c.AutomateStages)
            info=Tactics.Plan(info,p);
        var rules=Restrictions.For(p,mode,stage);
        int[][] required=[..info?.Required??[],..Restrictions.Required(p,mode,stage),
            ..c.Include.GetValueOrDefault(stage,[]).Select(n=>new[]{n})];
        // If two spells solve the same mechanic, seek the easiest obtainable
        // option, even when the first listed solution needs a group.
        if (ctx!=null && required.Any(g=>g.Length>1 && !g.Any(p.Learned.Contains)))
        {
            var keys=required.SelectMany(g=>g).Except(p.Learned).ToHashSet();
            var candidates=p.LiveSpells.Where(s=>keys.Contains(s.Number));
            var ranks=Planner.Route(candidates,ctx,c.Preferences,true)
                .Concat(Planner.Route(candidates,ctx,c.Preferences)).Select(x=>x.Spell.Number).Distinct()
                .Select((n,i)=>(n,i)).ToDictionary(x=>x.n,x=>x.i);
            required=required.Select(g=>g.Any(p.Learned.Contains)?g:
                g.OrderBy(n=>ranks.GetValueOrDefault(n,int.MaxValue)).ToArray()).ToArray();
        }
        return Loadouts.Build(p.LiveSpells,p,mode,required,info?.Recommended,
            p.Weaknesses.GetValueOrDefault(stage),p.Resistances.GetValueOrDefault(stage),
            [..rules.Excluded,..c.Exclude.GetValueOrDefault(stage,[])],
            Math.Min(rules.MaxRank,Math.Clamp(c.Rank.GetValueOrDefault(stage,5),1,5)));
    }

    internal static int[] QuestNeeds(Progress p,Objective? next) =>
        next==null ? [] : p.QuestSpells.GetValueOrDefault(next.Id,[]).Except(p.Learned).ToArray();

    // Every mode, including preparation for a quest or stage, reaches this same ranker.
    internal static PlannedSpell[] Plan(PlannerContext context,Character c,WorkOrder order,Goal goal,
        IEnumerable<int>? required=null,bool automatic=true)
    {
        var p=context.Progress;
        IEnumerable<AzureSpell> spells=SoloPlan.Pool(p.LiveSpells,order,c.Preferences);
        if (required!=null) spells=spells.Where(s=>required.Contains(s.Number));
        else if (order.Mode==RunMode.Selected) spells=spells.Where(s=>order.Targets.Contains(s.Number));
        else if (goal==Goal.Level)
            spells=spells.Where(s=>p.Level<p.MaxLevel && s.Sources.Any(x=>x.World && x.Level>=p.Level-5 && x.Level<=p.Level+2));
        PlannedSpell[] direct;
        if (goal is Goal.OpenWorld or Goal.Level or Goal.Totems or Goal.Instances)
        {
            bool Accept(AzureSource s) => goal switch
            {
                Goal.Totems=>s.Kind=="Totem", Goal.Instances=>s.Kind is "Dungeon" or "Trial" or "Raid",
                Goal.Level=>s.World && s.Level>=p.Level-5 && s.Level<=p.Level+2,
                _=>s.World
            };
            // Strict farm requests restrict the pool. A pinned method outside the
            // requested pool is deferred instead of silently replacing it.
            if (order.Mode!=RunMode.Complete)
                spells=spells.Where(s=>!c.Preferences.Preferred.TryGetValue(s.Number,out var id) ||
                    s.Sources.Any(x=>x.Id==id && Accept(x)))
                    .Select(s=>s with {Sources=s.Sources.Where(Accept).ToArray()});
            else
                spells=spells.Where(s=>s.Sources.Any(Accept));
            direct=Planner.Route(spells,context,c.Preferences,automatic).Where(x=>Accept(x.Pick.Source)).ToArray();
        }
        else direct=Planner.Route(spells,context,c.Preferences,automatic);
        if (direct.Length!=0 || !automatic || !c.AutoEquip || goal is Goal.Level or Goal.Totems or Goal.Instances)
            return direct;
        var field=FieldPreparation.Plan(spells,context,c.Preferences);
        if (field.Length!=0 || order.Mode is not (RunMode.Solo or RunMode.Selected)) return field;
        return SoloPlan.Prerequisites(spells,context,c);
    }
}
