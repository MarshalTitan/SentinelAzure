namespace SentinelAzure;

// Use AOZScore row IDs directly, independent of localized objective text.
// Hidden feat mechanics and face spells: https://mage.blue/masked-carnivale/bonus-descriptions/
internal static class Restrictions
{
    private static readonly string[] Elements=["Fire","Water","Earth","Wind","Ice","Lightning"];
    private static readonly string[] Physical=["Blunt","Piercing","Slashing"];
    private static readonly int[] Face=[24,28,10,53,93,2,3,14,25,27,31,37,52,69,74,75,94,109,119,123];

    internal static (int MaxRank,int[] Excluded,string Warning) For(Progress p,LoadoutMode mode,int stage)
    {
        var rules=Evaluate(p,mode,stage);
        return (rules.MaxRank,rules.Excluded,rules.Warning);
    }

    internal static int[][] Required(Progress p,LoadoutMode mode,int stage) => Evaluate(p,mode,stage).Required;

    private static bool Has(AzureSpell spell,string aspect)
    {
        bool Test(string text) => text.Contains(aspect,StringComparison.OrdinalIgnoreCase) ||
            aspect=="Lightning" && text.Contains("Thunder",StringComparison.OrdinalIgnoreCase);
        return Test(spell.Type) || Test(spell.Element);
    }

    private static (int MaxRank,int[] Excluded,string Warning,int[][] Required) Evaluate(
        Progress p,LoadoutMode mode,int stage)
    {
        int rank=5, face=0;
        HashSet<int> exclude=[];
        HashSet<string> aspects=[];
        List<int[]> required=[];
        List<string> notes=[];
        int[] scores;
        if (mode==LoadoutMode.Weekly)
        {
            if (!p.WeeklyScores.TryGetValue(stage,out var weekly))
                return (5,[],"Weekly rules unavailable. Open the briefing and check the stage.",[]);
            scores=weekly;
        }
        else if (mode==LoadoutMode.Achievement)
        {
            scores=stage switch
            {
                10=>[26], 20=>[27], 25=>[28], 30=>[32], 31=>[33], 32=>[34], _=>[]
            };
            if (scores.Length==0)
                return (5,[],"No special feat rules identified here. Check the achievement description.",[]);
        }
        else return (5,[],"",[]);

        void NoHealing()
        {
            // Include conditional heals and regeneration from Deep Clean.
            exclude.UnionWith([13,22,58,73,75,85,88,108,112]);
            notes.Add("Restore no HP.");
        }
        void Mastery(bool total)
        {
            aspects.UnionWith(Elements);
            if (total) aspects.UnionWith(Physical);
            notes.Add(total ? "Use all six elements plus blunt, piercing and slashing." : "Cast all six elements.");
        }
        foreach (var id in scores)
        {
            switch (id)
            {
                case 1: notes.Add("Beat the ideal time."); break;
                case 2: notes.Add("Beat the standard time."); break;
                case 3: notes.Add("Use 2–10 distinct spells. Count casts of new spells manually."); break;
                case 4: notes.Add("Use 2–4 distinct spells. Count casts of new spells manually."); break;
                case 5: notes.Add("Take no damage."); break;
                case 6: NoHealing(); break;
                case 7: required.Add([24]); notes.Add("Interrupt a cast with Flying Sardine."); break;
                case 8: notes.Add("Avoid Sprint."); break;
                case >=9 and <=14:
                    string element=Elements[id-9];
                    aspects.Add(element);
                    foreach (var s in p.LiveSpells)
                        if (Elements.Any(e=>e!=element && Has(s,e))) exclude.Add(s.Number);
                    notes.Add($"Cast a {element} spell and avoid other elements. Unaspected actions are allowed.");
                    break;
                case 15: Mastery(false); break;
                case 16: Mastery(true); break;
                case 17 or 18:
                    notes.Add($"Apply {(id==17 ? 6 : 9)} different debuffs. Check which effects land.");
                    break;
                case 19:
                    foreach (var s in p.LiveSpells)
                        if (!Has(s,"Physical") && !Physical.Any(t=>Has(s,t))) exclude.Add(s.Number);
                    notes.Add("Use physical spells only. Avoid targeted role actions.");
                    break;
                case 20:
                    foreach (var s in p.LiveSpells)
                        if (s.Rank is not (4 or 5)) exclude.Add(s.Number);
                    notes.Add("Use only rank 4–5 spells.");
                    break;
                case 21: rank=2; notes.Add("Use only rank 1–2 spells."); break;
                case 22 or 29: face=Math.Max(face,id==22 ? 4 : 8); break;
                case 30:
                    required.AddRange([[58],[73],[13]]);
                    notes.Add("Cast Pom Cure, Exuviation and White Wind.");
                    break;
                case 26: notes.Add("Wait for three King's Will casts before defeating Crom Dubh."); break;
                case 27: notes.Add("Keep every tentacle alive during Act 3."); break;
                case 28:
                    Mastery(true);
                    NoHealing();
                    notes.Add("Beat 7:15 without taking damage.");
                    break;
                case 32:
                    Mastery(true);
                    notes.Add("Beat 6:30 without taking damage. Defeat all three clones in Act 3.");
                    break;
                case 33: notes.Add("Beat 6:50 without any vulnerability stacks."); break;
                case 34:
                    Mastery(false);
                    notes.Add("Avoid Sprint and preserve the crystal in Act 2.");
                    break;
                default: notes.Add($"Check bonus #{id} in the briefing. Its rules are unknown."); break;
            }
        }
        foreach (var aspect in aspects)
        {
            // Prefer direct attacks over reactive actions or self-sacrifice.
            required.Add(p.LiveSpells.Where(s=>Has(s,aspect) && s.Number is not (8 or 21))
                .OrderBy(s=>s.Number is 16 or 25 or 31 or 49 or 84 or 89)
                .Select(s=>s.Number).ToArray());
        }
        if (face>0)
        {
            var options=Face.Where(n=>!exclude.Contains(n) && p.LiveSpells.Any(s=>s.Number==n && s.Rank<=rank))
                .OrderByDescending(p.Learned.Contains).Take(face).ToArray();
            foreach (int n in options) required.Add([n]);
            if (options.Length<face) required.Add([]);
            notes.Add($"Use {face} different face spells."+
                (options.Length>0 ? " Try #"+string.Join(", #",options)+"." : ""));
        }
        return (rank,exclude.Order().ToArray(),string.Join(" ",notes.Distinct()),required.ToArray());
    }
}
