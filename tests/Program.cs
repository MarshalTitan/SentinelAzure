using Newtonsoft.Json;

namespace SentinelAzure;

internal static class Program
{
    internal static Progress Sample()
    {
        var index=Feature.Directory();
        var p=new Progress
        {
            LiveSpells=index, Valid=true,OnBlue=true,Level=80,MaxLevel=80,ItemLevel=530,
            Durability=85,Territory=140,MapPosition=new(9,10),TotemQuest=true,StagesAvailable=true,
            Learned=[1,12,31,35,58,73,85,93,13,77,24],Equipped=[1,31],
            Stages=AzureStages.All.Select(s=>new Objective(s.Name,s.Number<5,"Check the briefing.",(uint)s.Number)).ToList(),
            Weekly=[new("Novice",true,"",1),new("Moderate",false,"",10),new("Advanced",false,"",15)],
            Quests=[new("Next job quest",false,"Missing spell",1234)],QuestSpells=new(){[1234]=[5]},
            Achievements=[new("Hidden feat",false,"Specific clear required",2209)],
            Log=[new("Duty",null,"Check in-game log.",1)]
        };
        foreach (var spell in index)
        {
            p.ActionIds[spell.Number]=spell.ActionId;
            p.Names[spell.Number]=spell.Name;
            p.Icons[spell.Number]=spell.Icon;
            foreach (var s in spell.Sources)
            {
                if (s.DutyId>0) p.Duties[s.DutyId]=true;
                if (s.TerritoryId>0) p.TeleportGil[s.TerritoryId]=150;
            }
        }
        foreach (var stage in p.Stages) p.UnlockedStages.Add((int)stage.Id);
        return p;
    }

    private static void Main()
    {
        SoloCompletionTests.Run();
        ReviewTests.Run();
        PlannerTests.Run();
        HuntTests.Run();
        GameTests.Run();
        ApproachTests.Run();
        EntryTests.Run();
        IdentityTests.Run();
        BombTests.Run();
        BurstTests.Run();
        ExitTests.Run();
        ArenaTests.Run();
        ArenaRecoveryTests.Run();
        StageCombatTests.Run();
        EarlyActTests.Run();
        MiddleActTests.Run();
        LateActTests.Run();
        LevelTests.Run();
        QuestTests.Run();
        HuntPositionTests.Run();
        WamouraTests.Run();
        HinterlandsTests.Run();
        FieldPreparationTests.Run();
        DutyLessonTests.Run();
        DungeonCombatTests.Run();
        DungeonEntryTests.Run();
        DungeonExitTests.Run();
        DungeonPlannerTests.Run();
        DungeonTeacherTests.Run();
        DungeonRunTests.Run();
        DutyNavigationTests.Run();
        TeacherEncounterTests.Run();
        FieldCombatTests.Run();
        StageEngageTests.Run();
        StageMotionTests.Run();
        SoloSetTests.Run();
        ProgressionTests.Run();
        var p=Sample();
        var db=p.LiveSpells;
        var sites=db.SelectMany(s=>s.Sources).ToArray();
        void Check(bool ok,string message)
        {
            if (!ok) throw new Exception(message);
        }
        using (var offline=new Feature(new Settings(),preview:p))
        {
            var idle=offline.Workflow();
            Check(idle.Valid && !idle.CanStart && !idle.CanStop && !offline.Control("Start") && !offline.Control("Stop"),"Offline IPC cannot run a queue");
        }
        Check(db.OrderBy(s=>s.Number).Select(s=>s.Number).SequenceEqual(Enumerable.Range(1,124)),"Index continuity");
        Check(db.All(s=>s.ActionId>0 && s.Icon>0 && s.Name.Length>0 && s.Rank is >=1 and <=5),"Metadata");
        Check(sites.All(s=>s.Id.Length>0 && s.Location.Length>0) && sites.DistinctBy(s=>s.Id).Count()==sites.Length,"Unique sites");
        Check(sites.Count(s=>s.Kind=="Totem" && s.ItemId>0)==13,"Totem IDs");
        Check(sites.Where(s=>s.Kind is "Dungeon" or "Trial" or "Raid").All(s=>s.DutyId>0),"Duty IDs");
        Console.WriteLine($"PASS {db.Length} spells, {sites.Length} unique source records, {db.Count(s=>s.Sources.Length>1)} spells with alternatives");
        var c=new Character();
        var q=new WorkOrder {Mode=RunMode.Selected, Targets=[5]};
        c.Queue=q;
        PlannerContext Context(long now)=>new(p,q.Attempts,q.Unavailable(now),s=>s.World);
        var initial=Objectives.Plan(Context(100),c,q,Goal.RemainingSpells).Single();
        var needed=Objectives.QuestNeeds(p,p.Quests[0]);
        foreach (var goal in new[]{Goal.Stages,Goal.Weekly,Goal.Achievements,Goal.Prerequisites})
            Check(Objectives.Plan(Context(100),c,new(){Mode=RunMode.Complete},goal,needed).Single().Pick.Source.Id==
                initial.Pick.Source.Id,"Different ranking for prerequisite in "+goal);
        var preferred=db.Single(s=>s.Number==5).Sources.Last(s=>s.World && s.Id!=initial.Pick.Source.Id);
        c.Preferences.Preferred[5]=preferred.Id;
        Check(Objectives.Plan(Context(100),c,q,Goal.RemainingSpells).Single().Pick.Source.Id==preferred.Id,"Override ignored");
        q.Reject(preferred.Id,"No enemy",100,true);
        Check(Objectives.Plan(Context(105),c,q,Goal.RemainingSpells).Single().Pick.Source.Id!=preferred.Id,"No fallback");
        c.Preferences.TryAlternatives=false;
        Check(Objectives.Plan(Context(105),c,q,Goal.RemainingSpells).Length==0,"Disabled fallback used");
        Check(Objectives.Plan(Context(281),c,q,Goal.RemainingSpells).Single().Pick.Source.Id==preferred.Id,"Retry timer");
        c.Preferences.MaxAttempts=1;
        Check(Objectives.Plan(Context(300),c,q,Goal.RemainingSpells).Length==0,"Attempt cap");
        Check(c.Observe(p) && !c.Observe(p),"Snapshot changed while idle");
        Check(Feature.Companion(1,c,p)=="{}" && c.FareLimit==0 && !c.Teleport,"Local defaults");
        c.ShareProgress=true;
        c.AllowFares=true;
        Check(c.FareLimit==1000,"Explicit spending limit");
        var snapshot=Newtonsoft.Json.Linq.JObject.Parse(Feature.Companion(1,c,p));
        Check((string?)snapshot["CharacterKey"]==Settings.Key(1) && Settings.Key(1)!=Settings.Key(2) &&
            (int?)snapshot["Version"]==1 && (long?)snapshot["ObservedUnix"]>0 &&
            (bool?)snapshot["Weekly"]?[1]?["Done"]==false && (uint?)snapshot["Achievements"]?[0]?["Id"]==2209 &&
            snapshot["History"]==null && Feature.Companion(0,c,p)=="{}" &&
            Feature.Companion(1,c,new Progress())=="{}","Companion data contract");
        Check(!Feature.WindowAvailable(-2) && !Feature.WindowAvailable(10) &&
            Feature.WindowAvailable(-1) && Feature.WindowAvailable(15),"Reserved window policy");
        Console.WriteLine("PASS character-bound companion IPC and Scheduler reservations");
        Check(!c.Observe(new()) && c.Known.Length==p.Learned.Count,"Invalid scan erased data");
        var settings=new Settings();
        settings.Characters[Settings.Key(1)]=c;
        settings.Characters[Settings.Key(2)]=new();
        var stored=JsonConvert.DeserializeObject<Settings>(JsonConvert.SerializeObject(settings))!;
        Check(stored.Characters[Settings.Key(1)].Queue!.Attempts[preferred.Id]==1 &&
            stored.Characters[Settings.Key(2)].Queue==null,"Saved queue isolation");
        q.Retry();
        p.Learned.Add(5);
        Check(Objectives.Plan(Context(400),c,q,Goal.RemainingSpells).Length==0,"Repeated a learned spell");
        Console.WriteLine("PASS shared priority, pins, alternate selection, cooldown, retry cap, learned exclusion, save and character isolation");
        p.Learned=[..db.Select(x=>x.Number)];
        Check(AzureStages.All.Length==32 && AzureStages.All.Sum(x=>x.Acts.Length)==60,"Stage coverage");
        foreach (var stage in AzureStages.All)
        {
            var set=Objectives.Build(p,c,LoadoutMode.Carnivale,stage.Number);
            Check(set.Ready && set.Numbers.Length<=24 && stage.Required.All(g=>g.Any(set.Numbers.Contains)),"Stage "+stage.Number);
        }
        foreach (int stage in new[]{10,20,25,30,31,32})
            Check(Objectives.Build(p,c,LoadoutMode.Achievement,stage).Ready,"Achievement set "+stage);
        Console.WriteLine("PASS 32 stage strategies and bounded required spell sets");
        SurfaceTests.Run();
    }
}
