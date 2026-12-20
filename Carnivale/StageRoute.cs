namespace SentinelAzure;

internal sealed partial class Progress
{
    public Dictionary<int,int> StageLevels=[];
}

internal sealed record StageRoute(int Next,int[] Needs,Dictionary<int,string> Notes)
{
    internal static bool Eligible(Progress p,int stage)=>p.StagesAvailable && p.UnlockedStages.Contains(stage)
        && p.Level>=p.StageLevels.GetValueOrDefault(stage) && AzureStages.Find(stage)!=null;

    internal static bool Compatible(Progress p,Character settings,int n)
    {
        if (AzureStages.Find(n) is not {} guide) return false;
        return Tactics.Plan(guide,p).Required.All(group=>group.Any(p.Equipped.Contains)) &&
            settings.Include.GetValueOrDefault(n,[]).All(p.Equipped.Contains) &&
            !settings.Exclude.GetValueOrDefault(n,[]).Any(p.Equipped.Contains) &&
            p.LiveSpells.Where(s=>p.Equipped.Contains(s.Number)).All(s=>s.Rank<=settings.Rank.GetValueOrDefault(n,5));
    }

    // Start at the requested number, then wrap around. Deferred floors
    // are reconsidered after a learn, a level, an unlock or a settings change.
    internal static StageRoute Evaluate(Progress p,IEnumerable<int> selected,Func<int,SpellSet> build,int first=1)
    {
        Dictionary<int,string> notes=[];
        List<int> needs=[];
        int next=0;
        foreach (int n in selected.Where(i=>i is >=1 and <=32).Distinct().OrderBy(i=>i<first).ThenBy(i=>i))
        {
            if (p.Cleared.Contains(n)) continue;
            var stage=p.Stages.Find(s=>s.Id==n);
            if (stage?.Done==true) continue;
            if (!p.StagesAvailable || stage?.Done==null) { notes[n]="Waiting for stage data."; continue; }
            var set=build(n);
            var reason=new List<string>();
            if (!p.UnlockedStages.Contains(n)) reason.Add("Locked");
            int level=p.StageLevels.GetValueOrDefault(n);
            if (p.Level<level) reason.Add($"Requires level {level}");
            if (set.Missing.Length>0)
            {
                reason.Add("Missing "+string.Join(", ",set.Missing.Select(x=>$"#{x} {p.Names.GetValueOrDefault(x,"")}").Select(text=>text.TrimEnd())));
                if (Eligible(p,n)) needs.AddRange(set.Missing);
            }
            else if (!set.Ready) reason.Add(set.Reason);
            if (reason.Count>0) notes[n]=string.Join(" · ",reason);
            else if (next==0) next=n;
        }
        return new(next,needs.Distinct().ToArray(),notes);
    }
}

internal sealed partial class Feature
{
    private StageRoute PlanStages(WorkOrder q,IEnumerable<int> ids)
    {
        var plan=StageRoute.Evaluate(progress,ids,n=>StageSet(LoadoutMode.Carnivale,n).Set,q.FirstStage);
        foreach (var (n,reason) in plan.Notes)
        {
            if (q.StageNotes.GetValueOrDefault(n)==reason) continue;
            character.Record($"Stage {n} deferred · {reason}");
            Changed();
        }
        if (q.StageNotes.Count!=plan.Notes.Count || !q.StageNotes.All(k=>plan.Notes.GetValueOrDefault(k.Key)==k.Value))
        {
            q.StageNotes=plan.Notes;
            Changed();
        }
        return plan;
    }
}
