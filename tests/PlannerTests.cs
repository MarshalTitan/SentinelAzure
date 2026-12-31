using System.Numerics;

namespace SentinelAzure;

internal static class PlannerTests
{
    internal static void Run()
    {
        int checks = 0;
        void Check(bool pass, string label)
        {
            if (!pass) throw new InvalidDataException("Planner · " + label);
            ++checks;
        }
        var p = new Progress
        {
            Valid=true, OnBlue=true, Level=80, ItemLevel=530, Durability=95,
            Territory=101, MapPosition=new Vector2(10,10), TotemQuest=true, StagesAvailable=true,
            UnlockedStages=[1,2,3], Learned=[1,13,30,91], Cleared=[1,2]
        };
        p.Duties[10]=p.Duties[11]=p.Duties[12]=true;
        p.TeleportGil[102]=1250;
        p.TeleportGil[103]=250;
        var context = new PlannerContext(p,[],[],s=>s.Kind=="World") {PartySize=4};
        var settings = new AzurePreferences();
        Check(settings.PreferOpenWorld && settings.PreferFastest && settings.PreferSolo &&
              settings.TryAlternatives && !settings.AllowGroups && settings.MaxAttempts>0,"safe defaults");
        AzureSpell Spell(int n, params AzureSource[] sources) => new() {Number=n, Rank=2, Sources=sources};
        RankedSource[] Rank(params AzureSource[] sources) => Planner.Rank(Spell(55,sources),context,settings);
        var totem = new AzureSource{Id="t",Kind="Totem",RequiredSpells=3};
        var field = new AzureSource{Id="w",Kind="World",TerritoryId=101,X=11,Y=12,Level=25,Location="A"};
        var near = field with {Id="near",X=11,Y=10};
        var remote = field with {Id="remote",TerritoryId=102,Location="B"};
        var other = field with {Id="other",TerritoryId=103,Location="C"};
        var special = field with {Id="s",Kind="Special"};
        var fate = field with {Id="f",Kind="Fate"};
        var carnival = new AzureSource{Id="c",Kind="Carnivale",Stage=2};
        var dungeon = new AzureSource{Id="d",Kind="Dungeon",DutyId=10,Level=50,Unrestricted=true};
        var trial = dungeon with {Id="tr",Kind="Trial",DutyId=11};
        var synced = dungeon with {Id="sync",Level=80,ItemLevel=460};
        var raid = dungeon with {Id="r",Kind="Raid",DutyId=12,Unrestricted=false};
        var savage = raid with {Id="h",Location="Encounter (Savage)"};
        settings.AllowGroups=true;
        var soloRaid=raid with {Id="normal",Unrestricted=true};
        var all = Rank(savage,soloRaid,synced,trial,dungeon,carnival,fate,special,field,totem);
        Check(all.All(x=>x.Available && x.Reason.Length>0 && x.Minutes>0) &&
            all.Select(x=>x.Tier).Order().SequenceEqual(Enumerable.Range(1,10)),"all ten acquisition classes");
        Check(all[0].Source==totem && Rank(dungeon,field)[0].Source==field,"reachable totem then regular enemy");
        var unverified=savage with {Id="u",Condition="Unverified learning. Boss casts this ability."};
        Check(!Rank(unverified)[0].Available,"unconfirmed sources excluded by default");
        settings.Preferred[55]=unverified.Id;
        Check(!Rank(unverified)[0].Available && Rank(unverified)[0].Reason.Contains("Unverified"),
            "unconfirmed sources remain blocked even with an old preference");
        settings.Preferred.Clear();
        Check(Planner.Rank(Spell(1,new AzureSource {Kind="Quest",Level=50}),context with {
            Progress=new() {Valid=true,Level=0}},settings)[0].Available,"starter quest before BLU level one");
        Check(!Planner.Rank(Spell(10,dungeon),context,settings)[0].Reason.Contains("Guaranteed") &&
            Planner.Rank(Spell(10,dungeon with {Id="10:d5:coincounter"}),context,settings)[0].Reason.Contains("Guaranteed"),
            "only the quest encounter gives the unsynced guarantee");
        Check(!Planner.Rank(Spell(13,synced),context,settings)[0].Reason.Contains("guaranteed"),
            "no synced certainty for White Wind");
        Check(!Rank(raid with {Kind="Treasure"})[0].Available &&
            Rank(raid with {Kind="Guildhest"})[0].Available,"treasure portal and guildhest access");
        Check(Rank(remote,other)[0].Source==other && Rank(field,near)[0].Source==near,"fare and local distance");
        Check(Rank(field with {Level=90},near)[0].Source==near,"enemy difficulty and BLU level");
        Check(Rank(field with {Prerequisites=[90]})[0].Reason.Contains("#90"),"missing prerequisite");
        p.TotemQuest=null;
        Check(!Rank(totem).Single().Available,"unknown vendor access");
        p.TotemQuest=true;
        Check(!Rank(totem with {RequiredSpells=120})[0].Available &&
            !Rank(totem with {Stage=10})[0].Available && !Rank(totem with {Level=90})[0].Available,"totem requirements");
        p.Totems.Add(55);
        Check(Rank(totem with {RequiredSpells=120})[0].Available,"held totem supersedes vendor");
        p.Totems.Clear();
        Check(!Rank(carnival with {Stage=31})[0].Available,"stage locked");
        Check(Rank(carnival with {Stage=3})[0].Reason.Contains("#24"),"Carnivale strategy requirement");
        p.StagesAvailable=false;
        Check(!Rank(carnival)[0].Available,"stage data unknown");
        p.StagesAvailable=true;
        Check(!Rank(dungeon with {DutyId=404})[0].Available,"unknown duty access");
        p.Duties[10]=false;
        Check(!Rank(dungeon)[0].Available,"locked duty");
        p.Duties[10]=true;
        p.DutyItems[10]=550;
        Check(!Rank(synced)[0].Available,"sync equipment floor");
        p.DutyItems.Clear();
        settings.AllowGroups=false;
        Check(!Rank(raid)[0].Available && !Rank(savage)[0].Available,"group permission");
        settings.AllowGroups=true;
        Check(!Planner.Rank(Spell(55,raid),context with {PartySize=1},settings)[0].Available,"wait for party");
        settings.AllowDungeons=settings.AllowTrials=settings.AllowRaids=false;
        Check(!Rank(dungeon,trial,raid).Any(x=>x.Available),"duty category opt outs");
        settings.AllowDungeons=settings.AllowTrials=settings.AllowRaids=true;
        settings.Preferred[55]=remote.Id;
        Check(Rank(field,remote)[0].Source==remote,"manual preference before travel");
        context.Unavailable.Add(remote.Id);
        Check(Rank(field,remote)[0].Source==field && Rank(field,remote)[0].Reason.Contains("Alternative"),
            "unavailable source advances");
        settings.TryAlternatives=false;
        Check(Planner.Route([Spell(55,field,remote)],context,settings).Length==0,"no silent fallback");
        context.Unavailable.Clear();
        settings.Preferred.Clear();
        context.Attempts[field.Id]=settings.MaxAttempts;
        Check(!Rank(field,remote).Any(x=>x.Available),"no replacement at cap when disabled");
        settings.TryAlternatives=true;
        Check(Rank(field,remote)[0].Source==remote,"attempt cap selects another source");
        context.Attempts.Clear();
        context.RespawnSeconds[near.Id]=600;
        Check(Rank(field,near)[0].Source==field,"measured respawn delay");
        settings.PreferFastest=false;
        Check(Rank(near)[0].Minutes>Rank(field)[0].Minutes,"estimates survive disabled heuristic");
        settings.PreferFastest=true;
        context.RespawnSeconds.Clear();
        var route = Planner.Route([Spell(21,remote),Spell(31,field),Spell(32,other),Spell(33,special),Spell(34,near),Spell(1,field)],context,settings);
        Check(route.Length==5 && route.Take(3).All(x=>x.Pick.Source.TerritoryId==101) &&
            route[0].Spell.Number==34 && route[0].Pick.Reason.Contains("3 spells"),"same-zone objectives stay together and learned spells are skipped");
        var cluster = Planner.Route([Spell(50,remote,other),Spell(51,remote),Spell(52,remote)],context,settings);
        Check(cluster.All(x=>x.Pick.Source.TerritoryId==102),"one travel stop when a shared source is practical");
        var jobs=Planner.Route([Spell(2,dungeon),Spell(3,trial),Spell(4,dungeon)],context,settings);
        Check(jobs[0].Pick.Source==dungeon && jobs[1].Pick.Source==dungeon,"same duty grouped");
        Check(Planner.Route([Spell(50,dungeon),Spell(55,field)],context,settings,true).Single().Spell.Number==55,
            "only executable spells in automation");
        settings.Preferred[55]=dungeon.Id;
        Check(Planner.Route([Spell(55,field,dungeon)],context,settings,true).Length==0,"respect manual-only source");
        p.Valid=false;
        Check(!Rank(field).Single().Available,"do not trust stale progress");
        p.Valid=true;
        var book=Enumerable.Range(1,124).Select(n=>new AzureSpell {Number=n,Type=n==15?"Slashing":"Magical",
            Element=n==93?"Fire":n==33?"Ice":"None",Rank=n==93?4:1}).ToArray();
        p.Learned=book.Select(a=>a.Number).ToHashSet();
        foreach(var mode in Enum.GetValues<LoadoutMode>())
        {
            var choice=Loadouts.Build(book,p,mode);
            Check(choice.Ready && choice.Numbers.Length==24 && choice.Numbers.Distinct().Count()==24 &&
                choice.Numbers.All(n=>p.Learned.Contains(n)),"24 learned spells · "+mode);
        }
        var hunting=Loadouts.Build(book,p,LoadoutMode.Farming);
        Check(new[]{1,31,35,12,13,58}.All(hunting.Numbers.Contains),"hunt supports nonlethal pull, special cast and heals");
        var profile=Loadouts.Build(book,p,LoadoutMode.Weekly,[[93,15]],weaknesses:["Ice"],immunities:["Fire"],excluded:[58]);
        Check(profile.Ready && profile.Numbers.Contains(15) && profile.Numbers.Contains(33) &&
            !profile.Numbers.Contains(93) && !profile.Numbers.Contains(58),"OR substitution, weakness and restrictions");
        Check(!Loadouts.Build(book,p,LoadoutMode.Achievement,[[93]],maxRank:3).Ready,"achievement rank check");
        book[14]=book[14] with {Type="Physical",Element="Piercing/Fire"};
        Check(!Loadouts.Build(book,p,LoadoutMode.Weekly,[[15]],immunities:["Piercing"]).Ready &&
              !Loadouts.Build(book,p,LoadoutMode.Weekly,[[15]],immunities:["Fire"]).Ready,
            "combined physical and elemental aspects");
        book[23]=book[23] with {Type="Physical",Element="Piercing"};
        Check(Loadouts.Build(book,p,LoadoutMode.Carnivale,[[24]],immunities:["Piercing"]).Ready,
            "keep Flying Sardine for the interrupt against piercing resistance");
        p.Learned=[1,31,58];
        var missing=Loadouts.Build(book,p,LoadoutMode.Carnivale,[[13,58],[29]]);
        Check(!missing.Ready && missing.Missing.SequenceEqual([29]) &&
            missing.Numbers.All(p.Learned.Contains),"missing required spell without false substitution");
        Console.WriteLine($"PASS {checks} acquisition, fallback, grouping and loadout checks");
    }
}
