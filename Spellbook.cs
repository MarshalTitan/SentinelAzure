using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelAzure;

internal sealed partial class Feature
{
    private static readonly string[] BookStates=["All spells","Missing","Learned","Obtainable","Blocked","Automatable","Selected"];
    private static readonly string[] BookMethods=["All sources","Open world","Dungeon","Trial","Raid","Totem","Carnivale","FATE","Special","Quest","Guildhest","Treasure"];
    private static readonly string[] RouteModes=["All missing","Open world","Selection"];
    private string bookSearch="";
    private int bookState,bookMethod,bookPage,bookDetail,routeMode,routePage,routeDetail;
    private const int PageSize=7;
    private Progress? rankedProgress;
    private WorkOrder? rankedQueue;
    private long bookRefresh;
    private readonly Dictionary<int,RankedSource[]> bookRanks=[];
    private PlannedSpell[]? routeRows;
    private int automaticCount;

    // Keep the planner off the frame loop. Live scans replace Progress in full.
    private void RefreshBook()
    {
        if (rankedProgress==progress && rankedQueue==character.Queue && Environment.TickCount64<bookRefresh) return;
        rankedProgress=progress;
        rankedQueue=character.Queue;
        bookRefresh=Environment.TickCount64+1000;
        bookRanks.Clear();
        var ctx=Context;
        foreach (var spell in progress.LiveSpells)
            bookRanks[spell.Number]=Planner.Rank(spell,ctx,character.Preferences);
        routeRows=null;
    }

    private void BookChanged()
    {
        bookRefresh=0;
        Changed();
    }

    private bool BookMatch(AzureSpell spell)
    {
        bool learned=progress.Learned.Contains(spell.Number);
        var ranked=bookRanks[spell.Number];
        bool match=bookState switch
        {
            1=>progress.Valid && !learned, 2=>learned,
            3=>ranked.Any(r=>r.Available), 4=>progress.Valid && !learned && !ranked.Any(r=>r.Available),
            5=>ranked.Any(r=>r.Automated), 6=>character.Selected.Contains(spell.Number) && !learned, _=>true
        };
        if (!match || (bookMethod!=0 && !spell.Sources.Any(s=>bookMethod==1 ? s.World :
            s.Kind.Equals(BookMethods[bookMethod],StringComparison.OrdinalIgnoreCase)))) return false;
        string q=bookSearch.Trim();
        if (q.Length==0) return true;
        if (int.TryParse(q.TrimStart('#'),out int n)) return spell.Number==n;
        bool Has(string s)=>s.Contains(q,StringComparison.OrdinalIgnoreCase);
        return Has(spell.Name) || Has(spell.Type) || Has(spell.Element) ||
            spell.Sources.Any(s=>Has(s.Location) || Has(s.Enemy) || Has(s.Ability) || Has(s.Condition));
    }

    private static bool BookCombo(ObsidianCanvas c,float x,float y,float w,string id,string[] options,ref int index)
    {
        c.Cursor(x,y);
        ImGui.SetNextItemWidth(w*c.Scale);
        if (!ImGui.BeginCombo(id,options[index])) return false;
        int before=index;
        try
        {
            for (int i=0;i<options.Length;i++)
                if (ImGui.Selectable(options[i],index==i)) index=i;
        }
        finally { ImGui.EndCombo(); }
        return index!=before;
    }

    private static float BookPager(ObsidianCanvas c,float y,string id,int count,ref int page,ref int detail)
    {
        int pages=Math.Max(1,(count+PageSize-1)/PageSize);
        page=Math.Clamp(page,0,pages-1);
        float right=c.Width-16;
        c.Text($"{count} spells",16,y+14,14,right-280,Silver,true);
        if (page>0 && c.Button(id+"Back","Previous",right-262,y,85,28)) { --page; detail=0; }
        if (page+1<pages && c.Button(id+"Next","Next",right-85,y,85,28)) { ++page; detail=0; }
        c.Text($"{page+1} / {pages}",right-177,y+14,14,92,Ink,true,.5f);
        return y+36;
    }

    private void BookPage(ObsidianCanvas c)
    {
        RefreshBook();
        var selected=character.Selected.Except(progress.Learned).Order().ToArray();
        float y=Header(c,"Blue Magic spellbook",progress.Valid ?
            $"{progress.Learned.Count} of {progress.LiveSpells.Length} learned   ·   {selected.Length} selected" :
            "Waiting for a verified character scan");
        float w=c.Width-32;
        c.Cursor(16,y);
        ImGui.SetNextItemWidth((w-306)*c.Scale);
        bool changed=ImGui.InputTextWithHint("##azureBookSearch","Number, spell, enemy or location",ref bookSearch,128);
        changed|=BookCombo(c,w-280,y,142,"##azureBookState",BookStates,ref bookState);
        changed|=BookCombo(c,w-130,y,146,"##azureBookMethod",BookMethods,ref bookMethod);
        if (changed) bookDetail=bookPage=0;
        y+=Math.Max(36,ImGui.GetFrameHeight()/c.Scale+10);
        var visible=progress.LiveSpells.Where(BookMatch).ToArray();
        if (c.Button("bookSelect","Select filtered",16,y,136,32,ObsidianIcon.Plus))
        {
            character.Selected.UnionWith(visible.Select(s=>s.Number).Except(progress.Learned));
            BookChanged();
        }
        if (c.Button("bookClear","Clear",160,y,90,32,ObsidianIcon.Close))
        {
            character.Selected.Clear();
            BookChanged();
        }
        if (!running && selected.Length>0 && progress.Valid &&
            c.Button("bookAcquire",$"Farm selected ({selected.Length})",258,y,w-242,32,ObsidianIcon.Play,Mint))
            Start(RunMode.Selected,selected);
        y+=40;
        if (!running && progress.Valid && progress.Learned.Count<progress.LiveSpells.Length)
        {
            float half=(w-8)/2;
            if (c.Button("bookAll","Farm all obtainable spells",16,y,half,32,ObsidianIcon.Play,Blue,
                "Run all supported missing spells, regardless of filters. Guided steps need your help."))
                Start(RunMode.All,[]);
            if (c.Button("bookWorld","Farm all missing open-world spells",24+half,y,half,32,color:Blue,
                hint:"Limit this run to open-world sources, regardless of filters."))
                Start(RunMode.World,[]);
            y+=40;
        }
        y=BookPager(c,y,"book",visible.Length,ref bookPage,ref bookDetail);
        if (visible.Length==0) y=Note(c,y,"No spells match these filters. Try a different source or clear the search.");
        foreach (var spell in visible.Skip(bookPage*PageSize).Take(PageSize))
            y=BookRow(c,y,spell,ref bookDetail);
        End(c,y);
    }

    private void FarmPage(ObsidianCanvas c)
    {
        RefreshBook();
        float y=Header(c,"Spell farming","Azure runs supported steps first. Guided stops need your help.");
        float width=c.Width-32;
        if (BookCombo(c,16,y,166,"##azureRoute",RouteModes,ref routeMode))
        {
            routeRows=null;
            routePage=routeDetail=0;
        }
        int[] targets=character.Selected.Except(progress.Learned).Order().ToArray();
        RunMode mode=routeMode switch {1=>RunMode.World,2=>RunMode.Selected,_=>RunMode.All};
        if (routeRows==null)
        {
            var order=new WorkOrder {Mode=mode,Targets=targets};
            var goal=mode==RunMode.World ? Goal.OpenWorld : Goal.RemainingSpells;
            var ctx=Context;
            var automatic=Objectives.Plan(ctx,character,order,goal);
            var scheduled=automatic.Select(p=>p.Spell.Number).ToHashSet();
            var guide=Objectives.Plan(ctx,character,order,goal,automatic:false);
            routeRows=[..automatic,..guide.Where(p=>!scheduled.Contains(p.Spell.Number))];
            automaticCount=automatic.Length;
        }
        string start=mode switch
        {
            RunMode.World=>"Farm all missing open-world spells",
            RunMode.Selected=>$"Farm selected ({targets.Length})", _=>"Farm all obtainable missing spells"
        };
        if (running) c.Pill("Queue running",194,y,width-178,32,Mint,true);
        else if (routeRows.Length>0 && c.Button("routeStart",start,194,y,width-178,32,ObsidianIcon.Play,Mint))
            Start(mode,mode==RunMode.Selected ? targets : []);
        y+=Math.Max(42,ImGui.GetFrameHeight()/c.Scale+10);
        y=Line(c,y,"Route",$"{automaticCount} automatic   ·   {routeRows.Length-automaticCount} guided   ·   {routeRows.Select(p=>p.Pick.Stop).Distinct().Count()} stops",Blue);
        if (routeRows.Length==0)
            y=Note(c,y,!progress.Valid ? "Wait for a character scan." :
                mode==RunMode.Selected && targets.Length==0 ? "Select missing spells in the spellbook to plan this route." :
                "No available sources in this route. Check the spellbook for learned spells, blocked sources and unlock requirements.");
        else
        {
            y=BookPager(c,y,"farm",routeRows.Length,ref routePage,ref routeDetail);
            string? previous=null;
            foreach (var row in routeRows.Skip(routePage*PageSize).Take(PageSize))
            {
                var pick=row.Pick;
                string group=pick.Automated+"/"+pick.Stop;
                if (previous!=group)
                {
                    string place=pick.Source.Location.Length>0 ? pick.Source.Location : pick.Source.Kind;
                    y=Line(c,y,place,pick.Automated?"Automatic":"Guided",pick.Automated ? Mint : Gold);
                    previous=group;
                }
                y=BookRow(c,y,row.Spell,ref routeDetail,pick);
            }
        }
        End(c,y);
    }

    private void BookIcon(ObsidianCanvas c,float x,float y,AzureSpell spell)
    {
        uint id=progress.Icons.GetValueOrDefault(spell.Number,spell.Icon);
        if (gameIcons!=null && id>0)
        {
            var before=ImGui.GetCursorScreenPos();
            c.Cursor(x,y);
            gameIcons.Draw(GameIconKind.Raw,id,new System.Numerics.Vector2(36*c.Scale));
            ImGui.SetCursorScreenPos(before);
        }
        else c.Icon(ObsidianIcon.Book,x+18,y+18,36,Blue);
    }

    private static string SourceName(AzureSource s)
    {
        string location=s.Location;
        if (s.X>0 && s.Y>0) location+=$"  ({s.X:0.#}, {s.Y:0.#})";
        return string.Join("  ·  ",new[] {s.Enemy,location}.Where(t=>t.Length>0));
    }

    private float BookRow(ObsidianCanvas c,float y,AzureSpell spell,ref int detail,RankedSource? route=null)
    {
        int n=spell.Number;
        bool learned=progress.Learned.Contains(n), selected=character.Selected.Contains(n), expanded=detail==n;
        var choices=bookRanks[n];
        var pick=route??choices.FirstOrDefault();
        string id=(route==null?"book":"route")+n;
        float right=c.Width-16;
        string state=!progress.Valid ? "Unknown" : learned ? "Learned" : pick?.Available!=true ? "Blocked" :
            pick.Automated ? "Auto" : "Guided";
        uint tint=learned ? Mint : pick?.Available!=true ? Gold : pick.Automated ? Blue : Silver;
        c.Fill(16,y,right-16,68,expanded?Blue:Panel,7,expanded?.12f:.85f);
        BookIcon(c,26,y+16,spell);
        c.Text($"#{n}  {spell.Name}",74,y+16,16,right-291,Ink,true);
        string prefix=progress.Valid && !learned ? "Missing   ·   " : "";
        c.Text($"{prefix}{spell.Type}  ·  {spell.Element}  ·  {spell.Rank}★",74,y+36,13,right-291,Silver);
        c.Text(pick==null ? "No known source" : $"{pick.Source.Kind}   ·   {SourceName(pick.Source)}",
            74,y+54,13,right-95,Silver);
        c.Pill(state,right-214,y+9,77,24,tint);
        if (!learned && c.Button(id+"select",selected?"−":"+",right-129,y+7,32,28,
            color:selected?Mint:Ink,hint:selected?"Remove from selection":"Add to selection"))
        {
            if (selected) character.Selected.Remove(n); else character.Selected.Add(n);
            BookChanged();
        }
        if (c.Button(id+"sources",expanded?"Close":"Sources",right-89,y+7,80,28,
                hint:"Show source ranking, requirements and alternate locations") ||
            c.Hit(id+"open",16,y,right-238,68,"Show acquisition details")) detail=expanded?0:n;
        y+=74;
        if (detail!=n) return y;
        if (!learned && pick is {Available:true} && !running)
        {
            if (c.Button(id+"farm","Farm this spell",16,y,right-16,30,ObsidianIcon.Play,Mint,
                "Farm supported sources or show guidance for manual steps")) Start(RunMode.Selected,[n]);
            y+=38;
        }
        if (choices.Length==0) return Note(c,y,"No verified source yet.",Gold);
        if (route!=null) choices=choices.OrderByDescending(r=>r.Source.Id==route.Source.Id).ToArray();
        foreach (var entry in choices)
        {
            var rank=entry.Source.Id==pick?.Source.Id ? pick : entry;
            y=SourceDetails(c,y,spell,rank,rank==pick,learned);
        }
        return y+8;
    }

    private float SourceDetails(ObsidianCanvas c,float y,AzureSpell spell,RankedSource rank,bool first,bool learned)
    {
        var s=rank.Source;
        int n=spell.Number;
        float right=c.Width-16;
        string label=learned?"Source":first && rank.Available?"Recommended":rank.Available?"Alternative":"Blocked";
        string method=s.Kind=="World" ? "Open world" : s.Kind;
        c.Text($"{label}   ·   {method}",16,y+16,15,right-142,rank.Available?Mint:Silver,true);
        if (!learned && !Planner.Unverified(s) && c.Button("sourcePin"+s.Id,rank.Preferred?"Unpin":"Prefer",right-112,y+2,112,28,
            ObsidianIcon.Star,rank.Preferred?Gold:Ink,"Choose a preferred source for this character"))
        {
            if (rank.Preferred) character.Preferences.Preferred.Remove(n);
            else character.Preferences.Preferred[n]=s.Id;
            BookChanged();
        }
        y=Note(c,y+34,SourceName(s),Ink);
        if (!learned)
        {
            y=Note(c,y,rank.Reason,rank.Available ? Silver : Gold);
            if (s.Kind is "Dungeon" or "Trial" or "Raid" && DungeonTeachers.Find(s) is {} teacher)
                y=Note(c,y,(DungeonReason(s)??(DungeonTeachers.Arena(s)?"Direct solo MTR approach with Azure combat.":"Solo AutoDuty route with Azure combat."))+" "+teacher.Setup);
            int used=character.Queue?.Attempts.GetValueOrDefault(s.Id)??0;
            string eta=rank.Available ? $"   ·   est. {rank.Minutes:0.#} min" : "";
            string mode=rank.Automated ? "Azure automation" : rank.Available ? "Manual steps" : "Unavailable";
            string attempts=rank.Automated && character.Preferences.RepeatUntilLearned && (s.World || s.Kind=="Carnivale" ||
                character.Preferences.RepeatDungeonsUntilLearned && s.Kind is "Dungeon" or "Trial" or "Raid")
                ? $"{used} attempts · repeat until learned" : $"{used}/{character.Preferences.MaxAttempts} attempts";
            y=Note(c,y,$"{mode}{eta}   ·   {attempts}");
            if (character.Queue?.Problems.TryGetValue(s.Id,out var problem)==true) y=Note(c,y,problem,Gold);
        }
        var details=new List<string>();
        if (s.Level>0) details.Add($"Lv. {s.Level}");
        if (s.ItemLevel>0) details.Add($"Item level {s.ItemLevel}");
        if (s.Players>1) details.Add($"{s.Players} players before restrictions are lifted");
        if (s.RequiredSpells>0) details.Add($"Learn {s.RequiredSpells} spells");
        if (s.Stage>0 && s.Kind=="Totem") details.Add($"Clear {s.Stage} distinct stages");
        if (s.Prerequisites.Length>0) details.Add("Requires "+SpellNames(s.Prerequisites));
        if (s.Ability.Length>0) details.Add("Watch for "+s.Ability);
        if (details.Count>0) y=Note(c,y,string.Join("   ·   ",details));
        if (s.Condition.Length>0) y=Note(c,y,s.Condition);
        c.Line(16,y+3,right,y+3);
        return y+10;
    }
}
