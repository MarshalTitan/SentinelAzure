using System.Numerics;
using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelAzure;

internal sealed partial class Feature
{
    internal ObsidianPage[] Pages {get;} =
    [
        new(0,"Dashboard",ObsidianIcon.Grid),new(1,"Spellbook",ObsidianIcon.Book),
        new(2,"Spell Farming",ObsidianIcon.Target),new(3,"Masked Carnivale",ObsidianIcon.Crest),
        new(4,"Weekly Challenges",ObsidianIcon.Calendar),new(5,"Achievements",ObsidianIcon.Star),
        new(6,"Blue Mage Log",ObsidianIcon.List),new(7,"Leveling",ObsidianIcon.Layers),
        new(8,"Automation Queue",ObsidianIcon.Rocket),new(9,"Statistics",ObsidianIcon.Pulse),
        new(10,"History",ObsidianIcon.History),new(11,"Plugins",ObsidianIcon.Plug,true),
        new(12,"Settings",ObsidianIcon.Gear),new(13,"Performance",ObsidianIcon.Pulse),
        new(14,"Solo Completion",ObsidianIcon.Star)
    ];
    private int profile;
    private bool equipment;
    internal bool Command(string args)
    {
        switch (args.Trim().ToLowerInvariant())
        {
            case "pause": if (running) EndRun("Paused.",false); return true;
            case "stop": EndRun("Stopped.",true); return true;
            case "resume": Resume(); return true;
            case "solo": settings.Page=14; break;
            case "book": settings.Page=1; break;
            case "farm": settings.Page=2; break;
            case "queue": settings.Page=8; break;
            case "review": settings.Page=13; break;
            case "settings": settings.Page=12; break;
            default: settings.Page=0; break;
        }
        Changed();
        return false;
    }
    internal void Draw(int page,ObsidianCanvas c)
    {
        ImGui.PushID(page);
        try
        {
            switch (page)
            {
                case 1: BookPage(c); break;
                case 2: FarmPage(c); break;
                case 3: StagesPage(c); break;
                case 4: WeeklyPage(c); break;
                case 5: AchievementsPage(c); break;
                case 6: LogPage(c); break;
                case 7: LevelPage(c); break;
                case 8: QueuePage(c); break;
                case 9: StatsPage(c); break;
                case 10: HistoryPage(c); break;
                case 11: PluginsPage(c); break;
                case 12: PreferencesPage(c); break;
                case 13: ReviewPage(c); break;
                case 14: SoloPage(c); break;
                default: Dashboard(c); break;
            }
        }
        finally { ImGui.PopID(); }
    }

    private string SpellNames(IEnumerable<int> numbers)=>string.Join(", ",numbers.Select(n=>
        $"#{n} "+progress.Names.GetValueOrDefault(n,progress.LiveSpells.FirstOrDefault(s=>s.Number==n)?.Name??"Unknown")));
    private static string TimeLabel(long seconds)=>TimeSpan.FromSeconds(seconds).ToString(@"d\.hh\:mm\:ss");
    private static void End(ObsidianCanvas c,float y)=>c.At(0,0,c.Width,y+10).Finish();

    private float Header(ObsidianCanvas c,string title,string subtitle)
    {
        c.Fill(0,0,c.Width,78,0x152522,12);
        c.Shade(0,0,c.Width,78,0x0d1113,.03f,.87f);
        for (int i=0;i<5;i++)
        {
            float x=c.Width-83+i*12;
            c.Line(x-25,77,x+12,2,0x4acba5,2,.10f+i*.028f);
        }
        c.Icon(ObsidianIcon.Book,c.Width-44,39,41,Mint);
        c.Text(title,18,25,22,c.Width-104,Ink,true);
        c.Text(subtitle,18,53,14,c.Width-106,Silver);
        float y=86;
        if (running || character.Queue!=null)
        {
            var label=running?"Pause":"Resume";
            if (c.Button("run-state",label,c.Width-198,y,96,30,running?ObsidianIcon.Pause:ObsidianIcon.Play,Mint))
                Command(label);
            if (c.Button("run-end","Stop",c.Width-96,y,96,30,ObsidianIcon.Stop,Danger)) Command("stop");
            c.Text(Current,8,y+15,15,c.Width-220,Mint,true);
            y+=36;
        }
        if (status!="Ready." || !fresh) y=Note(c,y,status,running?Mint:Gold);
        return y+4;
    }
    private static float Line(ObsidianCanvas c,float y,string left,string right,uint color=Ink)
    {
        float w=c.Width*.48f;
        c.Text(left,9,y+16,15,w-16,Silver);
        c.Text(right,w,y+16,15,c.Width-w-10,color,true,1);
        if (c.Measure(left,15)>w-16 || c.Measure(right,15,true)>c.Width-w-10)
            c.Hit($"detail-{y}",0,y,c.Width,31,left+" · "+right);
        c.Line(6,y+31,c.Width-6,y+31,Rule,1,.32f);
        return y+33;
    }
    private static float Note(ObsidianCanvas c,float y,string text,uint color=Silver)
    {
        if (string.IsNullOrWhiteSpace(text)) return y;
        foreach (var paragraph in text.Split('\n'))
        {
            string line="";
            foreach (var word in paragraph.Split(' ',StringSplitOptions.RemoveEmptyEntries))
            {
                string next=line==""?word:line+" "+word;
                if (line!="" && c.Measure(next,14)>c.Width-22)
                { c.Text(line,10,y+10,14,c.Width-20,color); y+=20; line=word; }
                else line=next;
            }
            c.Text(line,10,y+10,14,c.Width-20,color);
            y+=20;
        }
        return y+5;
    }
    private static float Section(ObsidianCanvas c,float y,string title)
    {
        c.Fill(0,y+5,c.Width,33,Panel,7);
        c.Text(title,10,y+21,16,c.Width-20,Mint,true);
        return y+42;
    }
    private float Switch(ObsidianCanvas c,float y,string label,ref bool value)
    {
        if (c.Hit(label,0,y,c.Width,34)) { value=!value; Changed(); }
        c.Text(label,10,y+17,15,c.Width-74);
        c.Toggle(c.Width-54,y+17,value,42,21);
        return y+35;
    }
    private float Number(ObsidianCanvas c,float y,string label,ref int value,int min,int max,int step)
    {
        c.Text(label,10,y+17,15,c.Width-192);
        if (c.Button(label+"-","−",c.Width-166,y,40,30)) { value=Math.Max(min,value-step); Changed(); }
        c.Text(value.ToString(),c.Width-125,y+15,15,76,Ink,true,.5f);
        if (c.Button(label+"+","+",c.Width-47,y,40,30)) { value=Math.Min(max,value+step); Changed(); }
        return y+37;
    }
    private void Go(int page) { settings.Page=page; Changed(); }
    private static string Count(IEnumerable<Objective> items)
    {
        int total=items.Count(),unknown=items.Count(o=>o.Done==null);
        if (total==0 || total==unknown) return "Unknown";
        return $"{items.Count(x=>x.Done==true)} / {total}"+(unknown>0?$" · {unknown} unknown":"");
    }

    private void Dashboard(ObsidianCanvas c)
    {
        var p=progress;
        float y=Header(c,"Blue Mage progression",summary);
        if (c.Button("solo-open","Solo Completion",0,y,c.Width,40,ObsidianIcon.Star,Mint)) Go(14);
        y+=46;
        float a=(c.Width-14)/2;
        if (c.Button("complete","Complete Blue Mage",0,y,a,40,ObsidianIcon.Play,Mint)) Start(RunMode.Complete,[]);
        if (c.Button("queue","Automation queue",a+14,y,a,40,ObsidianIcon.Rocket)) Go(8);
        y+=47;
        if (!p.Valid) { End(c,Note(c,y,"A verified spellbook is required to start. You can browse sources while waiting.")); return; }
        y=TravelSettings(c,y);
        var all=p.Quests.Concat(p.Stages).Concat(p.Weekly).Concat(p.Log).Concat(p.Achievements).ToArray();
        int total=p.LiveSpells.Length+all.Count(x=>x.Done!=null);
        int done=p.Learned.Count+all.Count(x=>x.Done==true);
        float fraction=total==0?0:(float)done/total;
        y=Line(c,y,"Overall · known objectives",$"{fraction:P1} · {done} / {total}",Mint);
        c.Meter(10,y+9,c.Width-20,fraction,Mint);
        y+=24;
        y=Line(c,y,"Blue Mage level",$"{p.Level} / {p.MaxLevel}"+(p.OnBlue?$" · i{p.ItemLevel}":" · switch jobs to view gear"));
        var missing=p.LiveSpells.Where(s=>!p.Learned.Contains(s.Number)).ToArray();
        int Left(Func<AzureSource,bool> matches)=>missing.Count(s=>s.Sources.Any(matches));
        y=Line(c,y,"Spells",$"{p.Learned.Count} learned · {missing.Length} missing",Mint);
        y=Line(c,y,"Missing · field / dungeon / trial or raid",$"{Left(s=>s.World)} / {Left(s=>s.Kind=="Dungeon")} / {Left(s=>s.Kind is "Trial" or "Raid")}");
        y=Note(c,y,"A spell can have multiple source types. Overall progress counts each spell once and excludes unknown objectives.",Muted);
        var ctx=Context;
        int eligible=missing.Count(s=>s.Sources.Any(x=>x.Kind=="Totem") &&
            Planner.Rank(s,ctx,character.Preferences).Any(x=>x.Source.Kind=="Totem" && x.Available));
        y=Line(c,y,"Whalaqee totems",$"{eligible} eligible · {p.Totems.Count} held");
        y=Line(c,y,"Job quests",Count(p.Quests));
        y=Line(c,y,"Masked Carnivale",Count(p.Stages));
        y=Line(c,y,"Achievements",Count(p.Achievements));
        y=Line(c,y,"Weekly challenges",Count(p.Weekly));
        y=Line(c,y,"Blue Mage Log",Count(p.Log));
        if (c.Button("gear",equipment?"Hide equipment":"Show equipment",0,y+6,a,34,ObsidianIcon.Shield)) equipment=!equipment;
        if (c.Button("jobs","Quests and totems",a+14,y+6,a,34,ObsidianIcon.List)) Go(7);
        y+=48;
        if (equipment) foreach (var item in p.Equipment) y=Note(c,y,item);
        foreach (var warning in p.MissingData) y=Note(c,y,warning,Gold);
        End(c,y);
    }

    private void LevelPage(ObsidianCanvas c)
    {
        float y=Header(c,"Leveling",$"Blue Mage {progress.Level} / {progress.MaxLevel} · Item level {progress.ItemLevel}");
        y=Note(c,y,"Level and learn hunts spell sources and repeats solo field battles for experience. Job quests uses Questionable. Azure checks quest levels, required spells and Carnivale clears. Leave other rotations off.");
        float w=(c.Width-16)/3;
        if (c.Button("level","Level and learn",0,y,w,35,ObsidianIcon.Play,Mint)) Start(RunMode.Leveling,[]);
        if (c.Button("quests","Job quests",w+8,y,w,35,ObsidianIcon.List)) Start(RunMode.Quests,[]);
        if (c.Button("totem","Use held totems",2*w+16,y,w,35,ObsidianIcon.Book)) Start(RunMode.Totems,[]);
        y=Section(c,y+43,"Solo leveling · field camps");
        y=Note(c,y,"Azure checks actual enemy levels and experience gains. Use MappingTheRealm for movement and Lifestream for travel. Equipment upgrades and story unlocks can still require your help.");
        if (services!=null && progress.Valid && progress.OnBlue && progress.Level<progress.MaxLevel &&
            LevelRoutes.Choose(progress.Level,progress.Territory,progress.MapPosition,progress.TeleportGil,character.Teleport,character.FareLimit,_=>true) is {} camp)
        {
            var foe=services.Data.GetExcelSheet<Lumina.Excel.Sheets.BNpcName>().GetRowOrDefault(camp.Enemy);
            var map=services.Data.GetExcelSheet<Lumina.Excel.Sheets.TerritoryType>().GetRowOrDefault(camp.Zone);
            y=Note(c,y,$"Suggested · {foe?.Singular.ExtractText()} · {map?.PlaceName.Value.Name.ExtractText()} ({camp.X:0.0}, {camp.Y:0.0})",Mint);
        }
        y=Section(c,y,"Nearby levels · suggested hunts");
        var picks=Objectives.Plan(Context,character,new() {Mode=RunMode.Leveling},Goal.Level,null,false);
        if (picks.Length==0) y=Note(c,y,"No missing field spells within the current level band.");
        foreach (var item in picks.Take(8)) y=Note(c,y,$"Lv. {item.Pick.Source.Level} · {item.Pick.Source.Enemy} · {item.Pick.Source.Location} · #{item.Spell.Number} {item.Spell.Name}");
        y=Section(c,y,"Whalaqee totems · Wayward Gaheel Ja");
        y=Note(c,y,"Open Achievements first. Target Wayward Gaheel Ja and open his shop. A Claim button appears for each verified free reward in view. Confirm in game, close the shop, then use held totems.");
        var context=Context;
        foreach (var s in progress.LiveSpells.Where(s=>!progress.Learned.Contains(s.Number) && s.Sources.Any(x=>x.Kind=="Totem")))
        {
            var pick=Planner.Rank(s,context,character.Preferences).First(x=>x.Source.Kind=="Totem");
            y=Line(c,y,s.Name,pick.Reason,pick.Available?Mint:Silver);
            if (stockHints.TryGetValue(pick.Source.ItemId,out var hint)) y=Note(c,y,hint,Muted);
            if (!running && fresh && claim==0 && reader!=null && reader.CanClaim(s.Number))
            {
                if (c.Button("claim"+s.Number,"Claim "+s.Name,6,y,c.Width-12,32,ObsidianIcon.BagCheck,Mint))
                {
                    claim=s.Number;
                    claimSince=Environment.TickCount64;
                    scheduleAt=0;
                }
                y+=37;
            }
        }
        y=Section(c,y,"Job quests · Questionable");
        foreach (var q in progress.Quests)
        {
            y=Line(c,y,q.Name,q.Done==true?"Complete":q.Hint,q.Done==true?Mint:Silver);
            var missing=Objectives.QuestNeeds(progress,q);
            if (missing.Length>0 && q.Done!=true)
            {
                if (c.Button("need"+q.Id,"Farm prerequisites",6,y,195,30,ObsidianIcon.Book)) Start(RunMode.Selected,missing);
                y+=35;
            }
        }
        End(c,y);
    }
}
