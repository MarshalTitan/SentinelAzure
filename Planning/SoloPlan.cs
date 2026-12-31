namespace SentinelAzure;

internal static class SoloPlan
{
    // Prefer useful early tools within a tier. Learning a tool must never
    // displace a verified totem or send a field-only request into a duty.
    internal static readonly HashSet<int> Core =
        [91,30,13,77,58,108,33,92,24,63,12,36,35,40,29,73,97,59];

    internal static int Attempts(AzureSpell spell,WorkOrder order) =>
        spell.Sources.Sum(s=>order.Misses.GetValueOrDefault(s.Id)) + (order.Credited.Contains(spell.Number)?1:0);

    // A duty's advertised party size alone does not establish a requirement.
    internal static bool InParty(int snapshot,int live) => snapshot is <0 or >1 || live is <0 or >1;

    internal static bool PartyOnly(AzureSpell spell) => spell.Sources.Length>0 &&
        spell.Sources.All(s=>s.Kind=="Guildhest" && s.Players>=4 && !s.Unrestricted && !Planner.Unverified(s));

    internal static bool Supported(AzureSource s) => !Planner.Unverified(s) && s.Kind switch
    {
        "Totem" => s.ItemId>0,
        "World" or "Special" => HuntRules.CanHunt(s),
        "Fate" => FieldSources.Nearby(s),
        "Carnivale" => s.Stage is >=1 and <=32 and not 11 && AzureStages.Find(s.Stage)!=null,
        "Dungeon" or "Trial" or "Raid" => DungeonTeachers.Find(s) is { Automatic:true },
        _ => false
    };

    internal static bool Accept(RunMode mode,AzureSource s) => mode switch
    {
        RunMode.World => s.World,
        RunMode.Totems => s.Kind=="Totem",
        RunMode.Dungeons => s.Kind=="Dungeon",
        RunMode.Trials => s.Kind=="Trial",
        RunMode.Raids => s.Kind=="Raid",
        _ => true
    };

    internal static bool Includes(WorkOrder q,AzureSpell spell) =>
        (q.Mode!=RunMode.Selected || q.Targets.Contains(spell.Number)) &&
        spell.Sources.Any(s=>Accept(q.Mode,s));

    internal static IEnumerable<AzureSpell> Pool(IEnumerable<AzureSpell> spells,WorkOrder q,AzurePreferences prefs)
    {
        foreach (var spell in spells.Where(s=>Includes(q,s)))
        {
            if (q.Mode is not (RunMode.Dungeons or RunMode.Trials or RunMode.Raids))
            { yield return spell; continue; }
            var sources=spell.Sources.Where(s=>Accept(q.Mode,s)).ToArray();
            if (prefs.Preferred.TryGetValue(spell.Number,out var pin) && !sources.Any(s=>s.Id==pin)) continue;
            yield return spell with {Sources=sources};
        }
    }

    internal static int[] Missing(Progress p,WorkOrder q) => p.LiveSpells
        .Where(s=>!p.Learned.Contains(s.Number) && Includes(q,s)).Select(s=>s.Number).Distinct().ToArray();

    internal static void Reconcile(Progress p,WorkOrder order)
    {
        if (!p.Valid || !order.SoloRun || order.StartedMissing==null) return;
        // Every count is recomputed from the native book. One enemy may teach
        // multiple actions, and completion can arrive after the kill callback.
        order.Completed=order.StartedMissing.Count(p.Learned.Contains);
    }

    internal static long NextRetry(WorkOrder order,Progress p,AzurePreferences prefs,long now)
    {
        long next=long.MaxValue;
        foreach (var s in p.LiveSpells)
        {
            if (p.Learned.Contains(s.Number) || !Includes(order,s)) continue;
            foreach (var source in s.Sources)
            {
                if (!Accept(order.Mode,source) || !order.RetryAfter.TryGetValue(source.Id,out var at) ||
                    at<=now || at>=next || order.Failures.GetValueOrDefault(source.Id)>=prefs.MaxAttempts) continue;
                next=at;
            }
        }
        return next==long.MaxValue ? 0 : next;
    }

    // Expand only blocked selected/solo requests, using the same executable
    // ranker at every hop. Restrict category-only buttons to their own pool.
    internal static PlannedSpell[] Prerequisites(IEnumerable<AzureSpell> targets,PlannerContext ctx,Character c)
    {
        var p=ctx.Progress;
        if (!p.Valid || !p.OnBlue || !c.AutoEquip || p.PartySize>1) return [];
        var seen=new HashSet<int>(p.Learned);
        var index=p.LiveSpells.ToDictionary(s=>s.Number);
        var layer=targets.Where(s=>!p.Learned.Contains(s.Number)).ToArray();
        while (layer.Length>0)
        {
            var needs=new HashSet<int>();
            foreach (var target in layer)
            {
                if (!seen.Add(target.Number)) continue;
                foreach (var site in target.Sources)
                {
                    if (Planner.Unverified(site) || ctx.Unavailable.Contains(site.Id) ||
                        c.Preferences.Preferred.TryGetValue(target.Number,out var pin) && pin!=site.Id) continue;
                    if (ctx.Attempts.GetValueOrDefault(site.Id)-
                        (c.Preferences.RepeatUntilLearned ? ctx.Misses?.GetValueOrDefault(site.Id)??0 : 0)>=c.Preferences.MaxAttempts) continue;
                    if (site.World && HuntRules.CanHunt(site) && site.Level<=p.Level)
                    {
                        // FieldPreparation already checks whole alternative groups.
                        // Never bypass its target reachability or partial-kit guard.
                        if (ctx.CanPrepare?.Invoke(site)==false ||
                            FieldPreparation.Groups(site,p.Level).Any(g=>!p.Learned.Overlaps(g))) continue;
                    }
                    else if (site.Kind=="Carnivale" && c.PrepareStages && c.AutomateStages &&
                        p.UnlockedStages.Contains(site.Stage) && AzureStages.Find(site.Stage) is {} stage)
                    {
                        foreach (var any in stage.Required)
                            if (!p.Learned.Overlaps(any)) needs.UnionWith(any);
                    }
                    else if (site.Kind is "Dungeon" or "Trial" or "Raid" &&
                        p.Duties.GetValueOrDefault(site.DutyId) && DungeonTeachers.Find(site) is {Automatic:true} &&
                        p.Level>=site.Level)
                    {
                        if (p.Level-site.Level<10 || site.Kind!="Dungeon")
                        {
                            needs.UnionWith([91,30]);
                            if (!p.Learned.Overlaps([13,58,108])) needs.UnionWith([13,58,108]);
                        }
                        if (target.Number==5) needs.Add(36);
                        if (target.Number==41 && !p.Learned.Overlaps([35,36])) needs.UnionWith([35,36]);
                        if (target.Number==40)
                        {
                            needs.Add(73);
                            if (!p.Learned.Overlaps([58,108])) needs.UnionWith([58,108]);
                        }
                    }
                    else continue;
                    needs.UnionWith(site.Prerequisites);
                }
            }
            layer=needs.Where(n=>!seen.Contains(n) && index.ContainsKey(n)).Select(n=>index[n]).ToArray();
            var plans=Planner.Route(layer,ctx,c.Preferences,true);
            if (plans.Length>0) return plans.Select(x=>x with
                { Pick=x.Pick with { Reason="Solo prerequisite · "+x.Pick.Reason } }).ToArray();
        }
        return [];
    }
}
