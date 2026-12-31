namespace SentinelAzure;

// Each group needs one spell. The same rules gate both target selection and
// preparation, so learning one of the alternatives is enough to resume.
internal static class FieldPreparation
{
    internal static int[][] Groups(AzureSource source,int level)
    {
        if (source.Id=="73:t401:abalathianwamoura") return [[31],[24,35]];
        if (source.Id.StartsWith("57:",StringComparison.Ordinal)) return [[12]];
        if (source.Id.StartsWith("108:",StringComparison.Ordinal))
            return level-source.Level<=3 ? [[24,35,40]] : [[35,40]];
        if (source.Id.StartsWith("5:",StringComparison.Ordinal) ||
            source.Id.StartsWith("107:",StringComparison.Ordinal)) return [[35,40]];
        return [];
    }

    internal static bool Ready(AzureSource source,int level,HashSet<int> spells) =>
        Groups(source,level).All(spells.Overlaps);

    internal static PlannedSpell[] Plan(IEnumerable<AzureSpell> targets,PlannerContext context,AzurePreferences prefs)
    {
        var p=context.Progress;
        if (!p.Valid || !p.OnBlue || context.PartySize>1 || !p.Learned.Contains(1)) return [];
        bool Allowed(int n,AzureSource source) =>
            source.Level<=p.Level && HuntRules.CanHunt(source) &&
            (!prefs.Preferred.TryGetValue(n,out var pin) || source.Id==pin);

        foreach (var target in targets)
        {
            if (p.Learned.Contains(target.Number)) continue;
            var sites=target.Sources.Where(s=>Allowed(target.Number,s) && !Ready(s,p.Level,p.Learned)).ToArray();
            if (sites.Length==0) continue;

            // Bristle is also a hard source prerequisite. Only relax this one
            // check on a private planning copy. The hunt always uses live data.
            var candidate=target.Number==57 ? target with
            {
                Sources=target.Sources.Select(s=>sites.Contains(s)
                    ? s with {Prerequisites=s.Prerequisites.Where(n=>n!=12).ToArray()} : s).ToArray()
            } : target;
            foreach (var pick in Planner.Rank(candidate,context,prefs))
            {
                var source=pick.Source;
                if (!pick.Available || !sites.Any(s=>s.Id==source.Id) || context.CanPrepare?.Invoke(source)==false)
                    continue;

                var groups=Groups(source,p.Level).Where(g=>!p.Learned.Overlaps(g)).ToArray();
                var numbers=groups.SelectMany(g=>g).ToHashSet();
                numbers.Remove(target.Number);
                // Only directly runnable field spells qualify. Calling Route
                // here, never Objectives.Plan, bounds preparation to one hop.
                var options=Planner.Route(p.LiveSpells.Where(x=>numbers.Contains(x.Number)),context,prefs,true)
                    .Where(x=>Allowed(x.Spell.Number,x.Pick.Source) && Ready(x.Pick.Source,p.Level,p.Learned))
                    .ToArray();
                if (groups.Any(g=>!options.Any(x=>g.Contains(x.Spell.Number)))) continue;
                var wanted=groups.Select(g=>options.First(x=>g.Contains(x.Spell.Number)).Spell.Number).ToHashSet();
                return options.Where(x=>wanted.Contains(x.Spell.Number)).Select(x=>x with
                {
                    Pick=x.Pick with {Reason=$"Prepare #{target.Number} {target.Name} · {x.Pick.Reason}"}
                }).ToArray();
            }
        }
        return [];
    }
}
