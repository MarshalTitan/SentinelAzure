using System.Numerics;

namespace SentinelAzure;

public enum DutySyncMode { Unsynced, Synced, Fastest }

public sealed class AzurePreferences
{
    public bool PreferOpenWorld = true, PreferSolo = true, PreferFastest = true;
    public bool AllowDungeons = true, AllowTrials = true, AllowRaids = true, AllowGroups;
    public bool UseAutoDuty = true;
    public bool HubStartsSolo;
    // Old profiles that explicitly opted into group guidance keep that preference.
    private bool? soloOnly;
    public bool SoloOnly { get=>soloOnly ?? !AllowGroups; set=>soloOnly=value; }
    public DutySyncMode SyncMode = DutySyncMode.Unsynced;
    public bool RepeatUntilLearned = true, AutomaticEntry = true, AutomaticExit = true;
    public bool AutomaticRetry = true, DeathRecovery = true, AutomaticRepair = true, RestoreOriginal = true;
    public bool RepeatDungeonsUntilLearned = true;
    public bool TryAlternatives = true;
    public int MaxAttempts = 5;
    public Dictionary<int,string> Preferred = [];
}

internal sealed record PlannerContext(Progress Progress, Dictionary<string,int> Attempts,
    HashSet<string> Unavailable, Func<AzureSource,bool> CanAutomate)
{
    // A runner can supply measured delays and a location before the next live refresh.
    internal Dictionary<string,int> RespawnSeconds { get; init; } = [];
    internal Dictionary<uint,int> TeleportGil { get; init; } = Progress.TeleportGil;
    internal int PartySize { get; init; } = Progress.PartySize;
    internal string CurrentLocation { get; init; } = "";
    internal Func<AzureSource,bool>? CanPrepare { get; init; }
    internal bool GuidedDungeonLesson { get; init; }
    internal IReadOnlyDictionary<string,int>? Misses { get; init; }
    internal IReadOnlyDictionary<string,int>? Failures { get; init; }
}

internal sealed record RankedSource(AzureSource Source, int Tier, double Minutes,
    bool Available, string Reason, bool Automated)
{
    internal double Score { get; init; }
    internal bool Preferred { get; init; }
    internal string Stop { get; init; } = "";
}

internal sealed record PlannedSpell(AzureSpell Spell, RankedSource Pick);

internal static class Planner
{
    internal static RankedSource[] Rank(AzureSpell spell, PlannerContext context, AzurePreferences preferences)
    {
        if (spell.Sources.Length == 0) return [];
        string? manual = preferences.Preferred?.GetValueOrDefault(spell.Number);
        var ranked = spell.Sources.Select(s => Evaluate(spell, s, context, preferences, s.Id == manual))
            .OrderByDescending(r => r.Available).ThenByDescending(r => r.Preferred)
            .ThenBy(r => r.Score).ThenBy(r => r.Source.Id, StringComparer.Ordinal).ToArray();

        // Pin the first attempted source when automatic alternatives are off.
        // Exhausting its allowance must stop this spell, even on a new planning pass.
        if (!preferences.TryAlternatives)
        {
            var pinned = ranked.FirstOrDefault(r => r.Preferred) ??
                ranked.FirstOrDefault(r => context.Attempts.GetValueOrDefault(r.Source.Id) > 0 ||
                                           context.Unavailable.Contains(r.Source.Id)) ?? ranked[0];
            return [pinned, ..ranked.Where(r => !ReferenceEquals(r,pinned)).Select(r => r with
            {
                Available = false, Automated = false, Reason = "Alternatives off · " + r.Reason
            })];
        }
        if (ranked[0].Available && !ranked[0].Preferred && ranked.Any(r =>
            !r.Available && (r.Preferred || context.Attempts.GetValueOrDefault(r.Source.Id) > 0 ||
                context.Unavailable.Contains(r.Source.Id))))
            ranked[0] = ranked[0] with {Reason = "Alternative · " + ranked[0].Reason};
        return ranked;
    }

    internal static PlannedSpell[] Route(IEnumerable<AzureSpell> spells, PlannerContext context,
        AzurePreferences preferences, bool automaticOnly = false)
    {
        var options = new List<PlannedSpell[]>();
        foreach (var spell in spells.DistinctBy(s => s.Number))
        {
            if (context.Progress.Learned.Contains(spell.Number)) continue;
            var choices = Rank(spell,context,preferences).Where(r => r.Available).ToArray();
            if (choices.Length == 0) continue;
            // A manual pin has priority over an automatic route to another location.
            if (choices[0].Preferred) choices = [choices[0]];
            var picks = choices.Where(r => !automaticOnly || r.Automated)
                .Select(r => new PlannedSpell(spell,r)).ToArray();
            if (picks.Length != 0) options.Add(picks);
        }
        // Count distinct objectives, not two enemies for the same spell in one zone.
        var coverage = options.SelectMany(set => set.Select(x => x.Pick.Stop).Distinct())
            .GroupBy(key => key).ToDictionary(g => g.Key,g => g.Count());
        var selected = options.Select(set => set.MinBy(x => x.Pick.Score -
                Math.Min(8, (coverage[x.Pick.Stop] - 1) * (x.Pick.Source.World ? 1.8 : 3.5)))!)
            .GroupBy(x => x.Pick.Stop)
            // Replanning after each learn must not peel away from the current
            // region while it still contains obtainable objectives.
            .OrderBy(g => g.Any(x => x.Pick.Tier == 1) ? 0 :
                g.Any(x => x.Pick.Source.World && Local(context,x.Pick.Source)) ? 1 : 2)
            .ThenBy(g => g.Min(x => x.Pick.Score) - Math.Min(8,2 * (g.Count()-1)))
            .ThenBy(g => g.Key,StringComparer.Ordinal);
        var route = new List<PlannedSpell>();
        foreach (var group in selected)
        {
            var left = group.ToList();
            var cursor = left[0].Pick.Source.World && Local(context,left[0].Pick.Source) ?
                context.Progress.MapPosition : null;
            while (left.Count > 0)
            {
                var choice = left.OrderBy(x => x.Pick.Tier)
                    .ThenBy(x => Distance(cursor,x.Pick.Source)).ThenBy(x => x.Pick.Score)
                    .ThenBy(x => x.Spell.Number).First();
                left.Remove(choice);
                var source = choice.Pick.Source;
                if (source.World && source.X > 0 && source.Y > 0)
                    cursor = new Vector2(source.X,source.Y);
                route.Add(group.Count() == 1 ? choice : choice with { Pick = choice.Pick with
                    { Reason = $"{group.Count()} spells here · {choice.Pick.Reason}" } });
            }
        }
        // Keep proximity and grouping stable among equivalent methods.
        return automaticOnly && preferences.PreferOpenWorld
            ? route.OrderBy(x=>x.Pick.Tier).ToArray() : route.ToArray();
    }

    private static double Distance(Vector2? origin, AzureSource s) =>
        origin is { } pos && s.X > 0 && s.Y > 0 ? Vector2.Distance(pos,new(s.X,s.Y)) : double.MaxValue;

    private static bool Local(PlannerContext c, AzureSource s) =>
        s.TerritoryId != 0 && s.TerritoryId == c.Progress.Territory ||
        c.CurrentLocation.Length != 0 && s.Location.Equals(c.CurrentLocation,StringComparison.OrdinalIgnoreCase);

    private static string StopKey(AzureSource s)
    {
        if (s.World) return s.TerritoryId != 0 ? $"world/{s.TerritoryId}" : $"world/{s.Location.Trim().ToUpperInvariant()}";
        if (s.Kind == "Carnivale") return $"stage/{s.Stage}";
        if (s.Kind == "Totem") return "totems";
        return s.DutyId != 0 ? $"duty/{s.DutyId}" : $"{s.Kind}/{s.Location.Trim().ToUpperInvariant()}";
    }

    private static bool Hard(string place) => new[] {"(Extreme)","(Savage)","(Ultimate)","(Unreal)","Minstrel's Ballad"}
        .Any(s => place.Contains(s,StringComparison.OrdinalIgnoreCase));

    internal static bool Unverified(AzureSource s) =>
        s.Condition.StartsWith("Unverified learning.",StringComparison.OrdinalIgnoreCase);

    private static RankedSource Evaluate(AzureSpell spell, AzureSource s, PlannerContext c, AzurePreferences prefs, bool pin)
    {
        var p = c.Progress;
        if (Unverified(s))
            return new(s,10,0,false,"Unverified learning. Excluded from routes.",false)
                {Score=double.PositiveInfinity,Stop=StopKey(s)};
        bool duty = s.Kind is "Dungeon" or "Trial" or "Raid" or "Guildhest" or "Treasure";
        bool held = s.Kind == "Totem" && p.Totems.Contains(spell.Number);
        bool local = Local(c,s);
        int level = duty && p.DutyLevels.GetValueOrDefault(s.DutyId)>0 ? p.DutyLevels[s.DutyId] : s.Level;
        int delta = level > 0 ? p.Level - level : 0;
        int gear = p.DutyItems.GetValueOrDefault(s.DutyId,s.ItemLevel);
        var rules = p.Rules.GetValueOrDefault(s.DutyId);
        bool high = duty && (rules?.HighEnd == true || Hard(s.Location));
        int cap = Math.Clamp(prefs.MaxAttempts,1,1000);
        int attempts = Math.Max(0,c.Attempts.GetValueOrDefault(s.Id));
        // The two original quest lessons can also be selected by the guided
        // encounter driver, which never queues or starts navigation.
        bool questLesson = (spell.Number,s.Id) is (10,"10:d5:coincounter") or (41,"41:d2:galvanththedominator");
        bool dungeon = s.Kind=="Dungeon";
        bool supportedType = dungeon ? prefs.AllowDungeons && (c.GuidedDungeonLesson ? questLesson : prefs.UseAutoDuty)
            : !c.GuidedDungeonLesson && (s.Kind=="Trial" && prefs.AllowTrials || s.Kind=="Raid" && prefs.AllowRaids);
        int capacity=DungeonRun.Capacity(s);
        bool authorized = supportedType && (c.GuidedDungeonLesson || prefs.AutomaticEntry) &&
            p.Valid && p.OnBlue && !p.Learned.Contains(spell.Number) && level>0 && delta>=0 &&
            p.PartySize is >=0 and <=1 && c.PartySize is >=0 and <=1 && p.Duties.GetValueOrDefault(s.DutyId) &&
            !high && s.Unrestricted && (s.Players==0 || s.Players==capacity) &&
            (rules==null || rules.Undersized && !rules.Alliance && rules.Capacity==capacity) &&
            !c.Unavailable.Contains(s.Id) && s.Prerequisites.All(p.Learned.Contains) &&
            DungeonTeachers.Find(s) is { Automatic:true } teacher && teacher.Number==spell.Number &&
            c.CanAutomate(s);
        bool autoDuty = authorized && !c.GuidedDungeonLesson;
        bool repeat = prefs.RepeatUntilLearned && (s.World || s.Kind=="Carnivale" ||
            autoDuty && prefs.AutomaticRetry && prefs.RepeatDungeonsUntilLearned);
        // Legacy queues only stored a combined count. Preserve their original
        // dungeon behavior while tracking confirmed rolls separately from faults.
        int rolls=c.Misses?.GetValueOrDefault(s.Id) ?? (autoDuty ? attempts : 0);
        int faults=c.Failures?.GetValueOrDefault(s.Id) ?? Math.Max(0,attempts-rolls);
        bool atLimit=(repeat ? faults : attempts)>=cap;
        bool toolkit = p.Learned.Contains(91) && p.Learned.Contains(30) && p.Learned.Overlaps([13,58,108]);
        bool solo = autoDuty || duty && s.Kind is not ("Guildhest" or "Treasure") &&
            !high && !(rules?.Alliance ?? s.Players > 8) && (rules?.Undersized ?? s.Unrestricted) &&
            level > 0 && (delta >= (s.Kind == "Dungeon" ? 10 : 20) || toolkit && s.Kind == "Dungeon");
        bool group = duty && !solo;
        bool synced = autoDuty ? DungeonRun.SyncFor(s,prefs,p) :
            duty && s.Kind!="Treasure" && !group && (delta < 10 || prefs.SyncMode==DutySyncMode.Synced);
        int tier = s.Kind switch
        {
            "Quest" or "Totem" => 1, "World" => 2, "Special" => 3, "Fate" => 4, "Carnivale" => 8,
            _ when high || group => 10, _ when synced => 9,
            "Dungeon" => 5, "Trial" => 6, "Raid" => 7, _ => 10
        };
        string method = s.Kind switch
        {
            "Totem" => held ? "Totem in bags" : "Available totem",
            "Quest" => "Starter quest", "World" => "Regular open world",
            "Special" => "Conditional spawn", "Fate" => "FATE or special spawn",
            "Carnivale" => $"Carnivale stage {s.Stage}",
            _ when autoDuty && synced => "AutoDuty · Level-synced solo",
            "Dungeon" when autoDuty => "AutoDuty · Unrestricted solo",
            _ when autoDuty => "Azure · Unrestricted solo",
            _ when high => "High-difficulty party", _ when group => "Party recommended",
            _ when synced => "Synced solo candidate", "Dungeon" => "Unrestricted solo candidate",
            "Trial" or "Raid" => "Solo candidate", _ => "Unknown source"
        };
        // A stage's recommended strategy may need additional spells. A player
        // can still choose a different strategy, unlike a hard source prerequisite.
        var preparation = s.Kind=="Carnivale" && AzureStages.Find(s.Stage) is {} stage
            ? stage.Required.Where(group=>!group.Any(p.Learned.Contains)).ToArray() : [];
        string Block()
        {
            if (!p.Valid) return "Waiting for character progress";
            if (p.Learned.Contains(spell.Number)) return "Already learned";
            if (p.Level <= 0 && s.Kind != "Quest") return "Unlock Blue Mage first";
            if (p.ActionIds.Count != 0 && !p.ActionIds.ContainsKey(spell.Number)) return "Game spell entry unavailable";
            if (atLimit) return repeat ? $"Route failure limit ({faults}/{cap}) · retry deferred objectives" :
                $"Attempt limit reached ({attempts}/{cap})";
            if (c.Unavailable.Contains(s.Id)) return "Source currently unavailable";
            if (s.Kind == "Dungeon" && !prefs.AllowDungeons) return "Dungeon farming off";
            if (s.Kind == "Trial" && !prefs.AllowTrials) return "Trial farming off";
            if (s.Kind == "Raid" && !prefs.AllowRaids) return "Raid farming off";
            if (held) return "";
            var missing = s.Prerequisites.Where(number => !p.Learned.Contains(number)).ToArray();
            if (missing.Length != 0) return "Requires #" + string.Join(", #",missing);
            if (s.RequiredSpells > p.Learned.Count) return $"Learn {s.RequiredSpells-p.Learned.Count} more spells";
            if (!s.World && s.Kind!="Quest" && level > p.Level) return $"Requires BLU level {level}";
            switch (s.Kind)
            {
                case "Totem":
                    if (p.TotemQuest != true) return p.TotemQuest == false ? "Complete the totem unlock quest" : "Totem access unknown";
                    if (s.Stage > 0 && !p.StagesAvailable) return "Carnivale completion unknown";
                    if (s.Stage > p.Cleared.Count) return $"Clear {s.Stage-p.Cleared.Count} more distinct stages";
                    break;
                case "Carnivale":
                    if (!p.StagesAvailable) return "Stage unlock unknown";
                    if (!p.UnlockedStages.Contains(s.Stage)) return $"Unlock stage {s.Stage}";
                    break;
                case "Treasure":
                    if (prefs.SoloOnly || !prefs.AllowDungeons || !prefs.AllowGroups) return "Requires group and dungeon farming";
                    if (!local) return "Treasure portal required";
                    if (c.PartySize < 2) return "Form a party first";
                    break;
                case "Dungeon": case "Trial": case "Raid": case "Guildhest":
                    if (!p.Duties.TryGetValue(s.DutyId,out bool unlocked)) return "Duty unlock unknown";
                    if (!unlocked) return "Duty locked";
                    if (group && (prefs.SoloOnly || !prefs.AllowGroups)) return "Group content off";
                    if (s.Kind=="Guildhest" && c.PartySize!=4) return "Requires a full light party";
                    if (group && c.PartySize < 2) return "Form a party first";
                    if (group && rules is { Undersized:false, Capacity:>1 } && c.PartySize < rules.Capacity)
                        return $"Duty requires a full party of {rules.Capacity}";
                    if (synced && p.OnBlue && gear > p.ItemLevel) return $"Check gear for item level {gear}";
                    break;
                case "World": case "Special": case "Fate": case "Quest": break;
                default: return "Source type unavailable";
            }
            return "";
        }
        string blocker = Block();
        bool allowed = blocker.Length == 0;
        int fare = local ? 0 : c.TeleportGil.GetValueOrDefault(s.TerritoryId,-1);
        double distance = local ? Distance(p.MapPosition,s) : double.MaxValue;
        double travel = held || duty ? 0 : local ? (distance < double.MaxValue ? distance/12 : .7) : fare >= 0 ? 1.5 : 3;
        // Relative planning estimates, never published as game drop rates.
        // Synced duties and the two guaranteed quest spells need one qualifying kill.
        bool certain = synced && spell.Number!=13 || questLesson || s.Kind is "Totem" or "Quest";
        double tries = certain ? 1 : Math.Min(Math.Max(1,cap-attempts),1 + .75*(Math.Clamp(spell.Rank,1,5)-1));
        double effort = s.Kind switch
        {
            "Totem" => held ? .1 : .5, "Quest" => 3, "World" => .7, "Special" => 1.75,
            "Fate" => 4, "Carnivale" => 3 + s.Stage*.16, "Dungeon" => synced ? 15 : 6,
            "Trial" => synced ? 10 : 4, "Raid" => synced ? 14 : 6, _ => 15
        };
        int respawn = Math.Max(0,c.RespawnSeconds.GetValueOrDefault(s.Id, s.Kind switch
        {
            "World" => 45, "Special" => 120, "Fate" => 600, _ => 0
        }));
        int shortfall = gear > 0 && p.OnBlue ? Math.Max(0,gear-p.ItemLevel) : 0;
        double hazard = s.World ? Math.Clamp(1 - delta*.05,.6,3.5) : duty ? 1 + shortfall*.01 : 1;
        if (p.OnBlue && p.Durability is >=0 and < 15 && (duty || s.World)) hazard += .5;
        double minutes = travel + effort*hazard*tries + Math.Max(0,tries-1)*respawn/60.0 + 6*preparation.Length;
        double baseTier = tier;
        if (!prefs.PreferOpenWorld && s.World) baseTier = 6 + (tier-2)*.5;
        if (!prefs.PreferSolo && group) baseTier = high ? 8 : 6;
        double score = baseTier*1000 + (prefs.PreferFastest ? Math.Min(42,minutes) : 0) -
            (s.World && local ? 9 : 0) +
            Math.Max(0,fare)/900.0 + Math.Min(8,attempts*2) + 10*preparation.Length +
            (s.World ? Math.Max(0,-delta)*1.3 + Math.Max(0,-delta-4)*5 : 0);
        if (tier == 1) score = held ? 0 : 1;
        else if (prefs.PreferFastest && SoloPlan.Core.Contains(spell.Number)) score-=4;
        var labels = new List<string>();
        if (pin) labels.Add("Preferred");
        if (!allowed) labels.Add(blocker);
        if (allowed || s.Kind != "Totem") labels.Add(method);
        if (local && s.World) labels.Add(distance < double.MaxValue ? $"{distance:0.#} map units" : "Current zone");
        else if (fare >= 0 && !duty && !held) labels.Add($"from {fare} gil");
        if (s.World && delta < 0) labels.Add($"{-delta} levels above BLU");
        foreach (var need in preparation) labels.Add("Stage strategy needs #"+string.Join(" or #",need));
        if (autoDuty) labels.Add("Confirm learning in spellbook");
        else if (synced && certain) labels.Add("Sync for guaranteed learn");
        else if (questLesson) labels.Add("Guaranteed learn");
        else if (!certain && spell.Rank > 0) labels.Add($"{spell.Rank}★ · variable chance");
        if (repeat && rolls>0) labels.Add($"Repeat until learned · {rolls} misses");
        else if (attempts > 0 && attempts < cap) labels.Add($"{attempts}/{cap} attempts");
        bool automated = allowed && (duty ? authorized : c.CanAutomate(s));
        return new RankedSource(s,tier,minutes,allowed,string.Join(" · ",labels),automated)
            {Score=score,Preferred=pin,Stop=StopKey(s)};
    }
}
