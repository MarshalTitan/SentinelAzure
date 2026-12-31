namespace SentinelAzure;

internal enum LoadoutMode { Farming, Leveling, Carnivale, Weekly, Achievement, SoloDungeon, Group, Tank, Healer, Dps }
internal sealed record SpellSet(int[] Numbers, int[] Missing, string Reason, bool Ready);

internal static class Loadouts
{
    // Spellbook numbers are stable across client languages. Select one useful
    // member per shared cooldown unless a mechanic explicitly needs both.
    // Mechanics reference: https://mage.blue/getting-started/faq/
    private static int Cooldown(int n) => n switch
    {
        44 or 45 => 44, 46 or 47 => 46, 48 or 49 => 48, 20 or 43 => 20, 79 or 80 => 79,
        102 or 104 => 102, 88 or 95 or 100 => 88, 60 or 120 => 60, 67 or 92 => 67, 89 or 90 or 113 => 89,
        123 or 124 => 123, _ => n
    };

    // A damage resistance does not prevent an interrupt, pull, repel or stun.
    private static bool Support(int n) => n is 7 or 12 or 13 or 20 or 22 or 23 or 24 or 29 or 30 or 31 or 32 or 39
        or 43 or 49 or 57 or 58 or 59 or 61 or 62 or 64 or 70 or 72 or 73 or 74 or 77 or 84 or 88 or 91
        or 95 or 97 or 107 or 108 or 117;

    private static bool Matches(AzureSpell spell, string aspect)
    {
        if (Support(spell.Number) || string.IsNullOrWhiteSpace(aspect)) return false;
        bool Is(string text, string token) => text.Contains(token,StringComparison.OrdinalIgnoreCase);
        if (aspect.Equals("Physical",StringComparison.OrdinalIgnoreCase))
            return Is(spell.Type,"Phys") || Is(spell.Type,"Slashing") || Is(spell.Type,"Piercing") || Is(spell.Type,"Blunt");
        if (aspect.StartsWith("Magic",StringComparison.OrdinalIgnoreCase)) return Is(spell.Type,"Magic");
        if (aspect is "Thunder" or "Lightning") return Is(spell.Element,"Thunder") || Is(spell.Element,"Lightning");
        return Is(spell.Type,aspect) || Is(spell.Element,aspect);
    }

    // Blue Academy solo layout, followed by two situational slots. Tank
    // Mimicry requires a suitable player target before entering the duty.
    private static readonly int[] SoloCore =
        [12,30,33,42,44,47,75,78,77,80,89,91,92,95,103,104,105,108,109,111,112,123];

    // A spell-learning route needs safe single-target attacks and a harmless
    // opener. The regular solo profile fills the remaining slots. Matra Magic
    // wins its shared recast over Dragon Force when available for this route.
    internal static SpellSet Dungeon(Progress p,int number)
    {
        int[] weaken=number is 5 or 41 ? [36,35] : [];
        return Build(p.LiveSpells,p,LoadoutMode.SoloDungeon,required:[[1]],
            recommended:[17,24,63,91,30,108,58,13,75,105,100,95,..weaken,20,77,12,33,92,73,59,97,29]);
    }

    private static int[] Profile(LoadoutMode mode) => mode switch
    {
        LoadoutMode.Farming => [1,31,35,40,12,24,20,13,58,108,17,63,100,77,75,30,29,73,32,59,95],
        LoadoutMode.Leveling => [1,17,63,100,108,58,13,24,36,31,99,33,92,97,12,9,18,32,77,29,75,20],
        LoadoutMode.Carnivale or LoadoutMode.Weekly or LoadoutMode.Achievement =>
            [24,29,57,73,58,77,13,108,7,63,55,11,33,53,93,1,60,17,59,28,30,15,50,121,75,100],
        LoadoutMode.SoloDungeon => [..SoloCore,13,121,1,17,24,63,58,20,100,29,73,97,60,55,90],
        LoadoutMode.Tank => [30,77,105,27,62,29,75,95,117,89,28,59,60,13,108,24,33,92,97,73,111,112],
        LoadoutMode.Healer => [77,58,85,73,59,88,72,13,70,29,24,60,76,20,63,33,92,97,17,12,9],
        LoadoutMode.Group => [77,24,72,73,29,33,92,97,13,63,20,76,60,12,109,121,104,47,78,90,100],
        _ => [77,63,20,12,109,121,104,100,39,78,103,118,44,47,48,80,124,90,81,82,64,60,93,29]
    };

    // Each inner required group is interchangeable. At least one spell from
    // every group must be known and usable before applying the result.
    internal static SpellSet Build(IEnumerable<AzureSpell> spells, Progress progress, LoadoutMode mode,
        int[][]? required=null, int[]? recommended=null, string[]? weaknesses=null,
        string[]? immunities=null, int[]? excluded=null, int maxRank=5)
    {
        if (!progress.Valid) return new([],[],"Waiting for character progress",false);
        var book = spells.Where(s => s.Number > 0).DistinctBy(s => s.Number).ToDictionary(s => s.Number);
        var missing = new List<int>();
        var picked = new List<int>(24);
        var blocked = new HashSet<int>(excluded ?? []);
        // Apply this before every path, including equipped and fallback slots.
        if (mode!=LoadoutMode.SoloDungeon) blocked.Add(91);
        var groups = new List<int[]>(required ?? []);
        switch (mode)
        {
            case LoadoutMode.Farming:
            case LoadoutMode.Leveling: groups.Add([1]); break;
            case LoadoutMode.Tank: groups.Add([30]); break;
            case LoadoutMode.Healer: groups.Add([58,85]); break;
        }
        bool Allowed(int n) => book.TryGetValue(n,out var spell) && !blocked.Contains(n) &&
            (maxRank >= 5 || spell.Rank > 0 && spell.Rank <= maxRank) &&
            !(immunities?.Any(a => Matches(spell,a)) ?? false);
        bool Usable(int n) => Allowed(n) && progress.Learned.Contains(n);
        bool Weak(int n) => weaknesses?.Any(a => Matches(book[n],a)) ?? false;
        void Add(int n, bool essential=false)
        {
            if (picked.Count == 24 || !Usable(n) || picked.Contains(n)) return;
            if (!essential && (n is 8 or 21 or 22 || picked.Any(x => Cooldown(x) == Cooldown(n)))) return;
            picked.Add(n);
        }
        bool restricted = false;
        foreach (var group in groups.OrderBy(g => g.Count(Usable)))
        {
            if (group.Any(picked.Contains)) continue;
            int choice = group.Where(Usable).OrderByDescending(n => groups.Count(g => g.Contains(n)))
                .ThenByDescending(Weak).FirstOrDefault();
            if (choice != 0) Add(choice,true);
            if (group.Any(picked.Contains)) continue;
            int learn = group.FirstOrDefault(n => Allowed(n) && !progress.Learned.Contains(n));
            if (learn > 0) missing.Add(learn);
            else restricted = true;
        }
        foreach (int n in recommended ?? []) Add(n);
        int[] primary = Profile(mode);
        foreach (int n in primary.Take(7)) Add(n);
        if (weaknesses != null)
            foreach (var aspect in weaknesses)
            {
                int n = primary.Concat(book.Keys.Order()).FirstOrDefault(i => Usable(i) && Matches(book[i],aspect));
                Add(n);
            }
        foreach (int n in primary.Skip(7)) Add(n);
        foreach (int n in progress.Equipped.Order()) Add(n);
        foreach (int n in new[] {63,13,29,108,24,1,58,20,33,92,60,73,77,17,97,12,93,47,44,109,121,104}) Add(n);
        foreach (int n in book.Keys.Order())
        {
            if (picked.Count >= 24) break;
            Add(n);
        }
        int[] needs = missing.Distinct().ToArray();
        bool ready = !restricted && needs.Length == 0 && picked.Count > 0;
        string reason = restricted ? "Required spells conflict with restrictions, capacity or missing data" :
            needs.Length > 0 ? "Learn #" + string.Join(", #", needs) :
            picked.Count == 0 ? "No learned spells match this activity" :
            $"{mode} · {picked.Count}/24 learned spells";
        return new(picked.ToArray(),needs,reason,ready);
    }
}
