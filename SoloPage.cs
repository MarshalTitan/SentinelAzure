using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelAzure;

internal sealed partial class Feature
{
    private int soloPage;
    private bool showAttempts;
    private void SoloPage(ObsidianCanvas c)
    {
        var p=progress;
        var q=character.Queue;
        var current=LiveLesson;
        var route=fresh ? soloScan??[] : Array.Empty<PlannedSpell>();
        var missing=p.LiveSpells.Where(s=>!p.Learned.Contains(s.Number)).ToArray();
        float y=Header(c,"Solo Completion",p.Valid && (fresh || services==null)
            ? $"{p.LiveSpells.Length-missing.Length} / {p.LiveSpells.Length} learned   ·   {missing.Length} missing"
            : "Waiting for a verified Blue Magic spellbook");
        var w=c.Width;
        if (!running && c.Button("solo-all","Complete All Solo Spells",0,y,w,44,ObsidianIcon.Play,Mint))
            Start(RunMode.Solo,[],solo:true);
        if (!running) y+=50;
        if (!p.Valid || services!=null && !fresh) { End(c,Note(c,y,"Wait for character data before starting.")); return; }
        c.Meter(4,y+5,w-8,1f-(float)missing.Length/Math.Max(1,p.LiveSpells.Length),Mint);
        y+=23;
        if (current!=null)
        {
            var spell=current.Spell;
            var site=current.Pick.Source;
            BookIcon(c,6,y+6,spell);
            c.Text($"#{spell.Number} {spell.Name}",54,y+14,16,w-59,Ink,true);
            c.Text($"{site.Enemy} · {SourceName(site)}",54,y+35,14,w-59,Silver);
            y+=52;
            if (q!=null) y=Line(c,y,"Learning attempt",$"{SoloPlan.Attempts(spell,q)+1} · {q.Failures.GetValueOrDefault(site.Id)} route failures");
        }
        if (q!=null)
        {
            y=Line(c,y,"Duration",TimeLabel(q.Seconds));
            y=Line(c,y,"Verified learning attempts",$"{q.Misses.Values.Sum()} missed · {q.Credited.Count} learned");
        }
        y=Line(c,y,"Estimated active route",route.Length==0?"Awaiting a route":$"~{Math.Ceiling(route.Sum(x=>x.Pick.Minutes))} min");
        y=Section(c,y,"Next five objectives");
        int shown=0;
        foreach (var step in route.Where(x=>x.Spell.Number!=current?.Spell.Number).Take(5))
        {
            shown++;
            y=Line(c,y,$"#{step.Spell.Number}  {step.Spell.Name}",step.Pick.Source.Location,Mint);
        }
        if (shown==0)
            y=Note(c,y,missing.Length==0 ? "All spells verified." :
                "No additional automatic step is ready. Check spell sources, level, prerequisites and Plugins.");
        if (!running)
        {
            y=Section(c,y,"Start a specific route");
            float half=(w-8)/2;
            void Row(string a,RunMode first,string b,RunMode second)
            {
                if (c.Button("solo-"+first,a,0,y,half,34))
                    Start(first,[],solo:true);
                if (c.Button("solo-"+second,b,half+8,y,half,34))
                    Start(second,second==RunMode.Selected ? character.Selected.ToArray() : [],solo:true);
                y+=40;
            }
            Row("Farm All Open-World Spells",RunMode.World,"Farm All Solo Dungeon Spells",RunMode.Dungeons);
            Row("Farm All Solo Trial Spells",RunMode.Trials,"Farm All Solo Raid Spells",RunMode.Raids);
            Row("Claim Available Totems",RunMode.Totems,"Farm Selected Spells",RunMode.Selected);
            if (q is {SoloRun:true})
            {
                if (c.Button("solo-retry","Retry Deferred Objectives",0,y,w,34,ObsidianIcon.Play,Mint))
                { q.RetryDeferred(); Changed(); Resume(); }
                y+=40;
            }
            y=Note(c,y,"Starting a new route replaces a paused queue. Pick spells in Spellbook. Free totems require Wayward Gaheel Ja’s open shop and a verified offer. Confirm any prompts and close the shop to use them.");
            y=TravelSettings(c,y);
            if (c.Button("solo-options","Solo settings",0,y,half,32,ObsidianIcon.Gear)) Go(12);
            if (c.Button("solo-book","Select spells",half+8,y,half,32,ObsidianIcon.Book)) Go(1);
            y+=38;
        }
        y=Section(c,y,"Remaining by source");
        int Left(string kind)=>missing.Count(s=>s.Sources.Any(x=>x.Kind==kind && !Planner.Unverified(x)));
        int Eligible(string kind)=>missing.Count(s=>s.Sources.Any(x=>x.Kind==kind && SoloPlan.Supported(x)));
        y=Line(c,y,"Open world · all variants",missing.Count(s=>s.Sources.Any(x=>x.World)).ToString());
        foreach (string type in new[]{"Dungeon","Trial","Raid"})
            y=Line(c,y,type+" · solo routes / listed",$"{Eligible(type)} / {Left(type)}");
        y=Line(c,y,"Totems / Carnivale",$"{Left("Totem")} / {Left("Carnivale")}");
        y=Line(c,y,"Confirmed party only",missing.Count(SoloPlan.PartyOnly).ToString());
        y=Line(c,y,"No automatic route",missing.Count(s=>!s.Sources.Any(SoloPlan.Supported)).ToString(),Gold);
        y=Note(c,y,"Counts overlap. A listed solo route still needs unlocks, equipment and compatible providers. Estimates exclude guided steps, downtime and unexpected retries.");
        y=Switch(c,y,"Show all spell attempts",ref showAttempts);
        if (showAttempts)
        {
            const int size=12;
            int pages=Math.Max(1,(p.LiveSpells.Length+size-1)/size);
            soloPage=Math.Clamp(soloPage,0,pages-1);
            if (c.Button("solo-back","Previous",0,y,94,30)) soloPage=Math.Max(0,soloPage-1);
            if (c.Button("solo-next","Next",w-94,y,94,30)) soloPage=Math.Min(pages-1,soloPage+1);
            c.Text($"{soloPage+1} / {pages}",96,y+15,15,w-192,Ink,true,.5f);
            y+=35;
            foreach (var s in p.LiveSpells.OrderBy(s=>s.Number).Skip(soloPage*size).Take(size))
            {
                var learned=p.Learned.Contains(s.Number);
                int attempts=q==null?0:SoloPlan.Attempts(s,q);
                string state=learned?"Learned":route.Any(x=>x.Spell.Number==s.Number)?"Ready":
                    s.Sources.Any(x=>q?.Problems.ContainsKey(x.Id)==true)?"Deferred":
                    s.Sources.Any(SoloPlan.Supported)?"Check requirements":"Guided";
                y=Line(c,y,$"#{s.Number} {s.Name}",$"{attempts} attempts · {state}",learned?Mint:Silver);
            }
        }
        if (q!=null)
            foreach (var (source,reason) in q.Problems.TakeLast(5))
                y=Note(c,y,$"{source} · {reason}",Gold);
        End(c,y);
    }
}
