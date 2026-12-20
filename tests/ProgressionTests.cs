using Newtonsoft.Json;

namespace SentinelAzure;

internal static class ProgressionTests
{
    internal static void Run()
    {
        int passed=0;
        void Check(bool ok,string description)
        {
            if (!ok) throw new InvalidDataException("Progression · "+description);
            passed++;
        }
        var p=Program.Sample();
        var c=new Character();
        var q=new WorkOrder { Mode=RunMode.Stages,Targets=[..Enumerable.Range(1,32).Reverse()] };
        p.Stages=AzureStages.All.Select(g=>new Objective(g.Name,false,"",(uint)g.Number)).ToList();
        p.Cleared.Clear();
        p.Learned=[..p.LiveSpells.Select(s=>s.Number)];
        SpellSet Build(int n)=>Objectives.Build(p,c,LoadoutMode.Carnivale,n);
        StageRoute Route()=>StageRoute.Evaluate(p,q.Targets,Build);
        var flow=new ArenaFlow();
        Check(StageRoute.Evaluate(p,[7,11,12],Build,11).Next==11,"start with selected stage");
        Check(StageRoute.Evaluate(p,[7,12],Build,11).Next==12,"continue after Stage 11");
        Check(StageRoute.Evaluate(p,[7],Build,11).Next==7,"wrap to a skipped earlier stage");
        int acts=0;
        for(int n=1;n<=32;n++)
        {
            var route=Route();
            Check(route.Next==n && route.Notes.Count==0,"next missing stage "+n);
            var guide=Tactics.Plan(AzureStages.Find(n)!,p);
            var set=Build(n);
            Check(set.Ready && set.Numbers.Length<=24 && guide.Required.All(g=>g.Any(set.Numbers.Contains)),"active set "+n);
            p.Equipped=[..set.Numbers];
            Check(StageRoute.Compatible(p,c,n) && ArenaFlow.Requested(q,c,p,n),"entry "+n);
            flow.Begin(n,1);
            var field=new ArenaObservation();
            Check(flow.Next(field,2).Step==ArenaStep.Approach,"travel "+n);
            Check(flow.Next(field with {AtAttendant=true},3).Step==ArenaStep.Register,"registration "+n);
            var arena=field with {InArena=true,InDuty=true,Matches=true};
            foreach (var act in guide.Acts)
            {
                acts++;
                Check(flow.Next(arena with {Combat=true},100+acts*2).Step==ArenaStep.Fight,"active "+act);
                Check(flow.Next(arena,101+acts*2).Step==ArenaStep.Fight,"no premature victory");
            }
            Check(flow.Next(arena with {Result=true,Combat=true},500).Step==ArenaStep.Results,"result during lingering combat "+n);
            Check(flow.Next(field with {Combat=true},550).Step==ArenaStep.VerifyClear,"wait for flags after exit "+n);
            Check(flow.Next(field,600).Step==ArenaStep.VerifyClear,"clear pending "+n);
            p.Cleared.Add(n);
            Check(flow.Next(field with {VerifiedClear=true},900).Step==ArenaStep.Complete,"verified "+n);
        }
        Check(acts==60 && Route().Next==0,"finished all 60 acts and 32 stages");
        p.Cleared=[1,2,4,6,7,8,9,10,25];
        p.Learned.Remove(24);
        Check(Route().Next==5 && Route().Notes[3].Contains("#24 Flying Sardine"),"skip missing and label");
        p.UnlockedStages.Remove(5);
        Check(Route().Next==11 && Route().Notes[5].Contains("Locked"),"skip locked");
        p.StageLevels[11]=81;
        Check(Route().Next!=11 && Route().Notes[11].Contains("81"),"skip underlevel");
        p.Learned.Add(24);
        Check(Route().Next==3 && !Route().Notes.ContainsKey(3),"return to newly ready lower stage");
        c.Exclude[3]=[24];
        Check(Route().Next!=3 && Route().Notes[3].Contains("restrictions"),"respect exclusions");
        c.Exclude.Clear();
        p.Cleared.Remove(10);
        p.Learned.Remove(24);
        q.Targets=[3,10];
        var none=Route();
        Check(none.Next==0 && none.Needs.SequenceEqual([24]) && none.Notes.Count==2,"one hunt for two deferred stages");
        q.StageNotes=none.Notes;
        Check(JsonConvert.DeserializeObject<WorkOrder>(JsonConvert.SerializeObject(q))?.StageNotes[3].Contains("Sardine")==true,
            "notes survive reload");
        Check(!JsonConvert.DeserializeObject<Character>("{\"AutomateStage11\":false}")!.AutomateStages,"keep old opt out");
        Check(JsonConvert.DeserializeObject<Character>(JsonConvert.SerializeObject(new Character { AutomateStages=false }))?.AutomateStages==false,
            "new opt out");
        q.Mode=RunMode.Complete;
        q.ContinueStages=true;
        Check(Objectives.Goals(q,c).First()==Goal.Stages && Objectives.Goals(q,c).Distinct().Count()==c.Priority.Count,"consecutive stages");
        q.ContinueStages=false;
        Check(Objectives.Goals(q,c).SequenceEqual(c.Priority),"resume previous priority");
        p.Level=55;
        p.Learned.Remove(64);
        p.QuestSpells[69270]=[64];
        p.QuestLevels[69270]=55;
        var quest=new Objective("Quest",false,"",69270);
        Check(Progression.NeedsLevels(p,quest,RunMode.Quests) && Progression.LevelForQuest(p,quest)==56,"higher level teacher");
        p.Learned.Add(64);
        Check(!Progression.NeedsLevels(p,quest,RunMode.Quests) && Progression.Ready(p,quest,[]),"quest resumes");
        p.QuestStages[quest.Id]=30;
        Check(!Progression.Ready(p,quest,[]) && Progression.Gate(p,quest)==30,"required stage");
        p.Cleared.Add(30);
        Check(Progression.Ready(p,quest,[]),"gate lifted");
        p.QuestBlocks[quest.Id]="Story";
        Check(!Progression.Ready(p,quest,[]),"story prerequisite");
        var teacher=new Foe {Id=100,Name="Teacher",NameId=440,Hp=35};
        var b=new Battle {InCombat=true,Enemies=[teacher],Ready=[1,24,58]};
        var damage=Intent.Cast(1,teacher,"strike");
        var heal=Intent.Cast(58,null,"heal");
        Check(LessonWatch.Filter(b,teacher,damage,"ability",false,2500).Kind==Play.Wait,"avoid premature kill");
        Check(LessonWatch.Filter(b,teacher,Intent.Cast(24,teacher,"interrupt"),"ability",true,3000).Kind==Play.Wait,"preserve teachable cast");
        Check(LessonWatch.Filter(b,teacher,heal,"ability",true,3000)==heal,"healing allowed");
        Check(LessonWatch.Filter(b,teacher,damage,"ability",false,40000)==damage,"bounded attempt");
        Check(!LessonWatch.Matches(new AzureSource{Enemy="Teacher",EnemyId=123},teacher),"wrong enemy ID");
        Check(Tactics.Decide(b with {Stage=32,Status=new(){[960]=2}}).Kind==Play.Wait,"Pyretic");
        Check(Tactics.Decide(b with {Stage=2,Act=3}).Kind==Play.Pause,"invalid phase");
        Console.WriteLine($"PASS {passed} checks for all 32 stage transitions, 60 acts, deferred spells, quests and learning");
    }
}
