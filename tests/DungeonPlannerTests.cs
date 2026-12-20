namespace SentinelAzure;

internal static class DungeonPlannerTests
{
    internal static void Run()
    {
        int checks=0;
        void Check(bool pass,string name)
        {
            if (!pass) throw new InvalidDataException("Dungeon planner - "+name);
            checks++;
        }
        var p=new Progress { Valid=true,OnBlue=true,Level=80,ItemLevel=530,Learned=[1,13,30,91] };
        var prefs=new AzurePreferences();
        bool authorized=true;
        var context=new PlannerContext(p,[],[],s=>authorized);
        AzureSpell Lesson(DungeonTeacher t)
        {
            p.Duties[t.DutyId]=true;
            p.Rules[t.DutyId]=new(true,false,false,4);
            return new() { Number=t.Number, Rank=5, Sources=[new() { Id=t.SourceId,Kind="Dungeon",
                DutyId=t.DutyId,TerritoryId=t.TerritoryId,EnemyId=t.NameId,ActionId=t.Actions[0],
                Level=70,Players=4,Unrestricted=true }] };
        }
        bool Auto(AzureSpell spell)=>Planner.Route([spell],context,prefs,true).Length==1;
        Check(prefs.UseAutoDuty,"automatic routing default");
        foreach (var teacher in DungeonTeachers.All)
        {
            var spell=Lesson(teacher);
            var pick=Planner.Rank(spell,context,prefs).Single();
            Check(pick.Automated==teacher.Automatic && Auto(spell)==teacher.Automatic,teacher.SourceId);
            if (!teacher.Automatic) continue;
            Check(pick.Tier==6 && pick.Reason.Contains("AutoDuty") && pick.Reason.Contains("Unrestricted solo")
                && !pick.Reason.Contains("sync",StringComparison.OrdinalIgnoreCase)
                && !pick.Reason.Contains("guarantee",StringComparison.OrdinalIgnoreCase),
                "unrestricted route and learning check "+teacher.SourceId);
        }

        var boss=Lesson(DungeonTeachers.All.First(t=>t.Number==41));
        var ordinary=Lesson(DungeonTeachers.All.First(t=>t.Number==97));
        var source=boss.Sources[0];
        bool Eligible(AzureSource s)=>Auto(boss with { Sources=[s] });
        authorized=false;
        Check(!Auto(boss) && !Auto(ordinary),"runtime preflight failed");
        authorized=true;
        prefs.UseAutoDuty=false;
        Check(!Auto(boss) && Planner.Rank(boss,context,prefs).Single().Available,"automatic opt out keeps guidance");
        var guided=context with {GuidedDungeonLesson=true,CanAutomate=s=>s.Kind=="Dungeon"};
        Check(Planner.Route([ordinary,boss],guided,prefs,true).Single().Spell.Number==41,"guided scope");
        prefs.UseAutoDuty=true;
        prefs.AllowDungeons=false;
        Check(!Auto(boss) && !Planner.Rank(boss,context,prefs).Single().Available,"dungeons disabled");
        prefs.AllowDungeons=true;
        prefs.AllowGroups=true;
        Check(!Eligible(source with {Unrestricted=false}) && !Eligible(source with {Players=8}),"regular party only");
        Check(!Eligible(source with {EnemyId=99}) && !Eligible(source with {ActionId=1}) &&
            !Eligible(source with {TerritoryId=2}) && !Auto(boss with {Number=55}),"teacher identity");
        Check(!Eligible(source with {Kind="Trial"}) && !Eligible(source with {Kind="Raid"}),"never trial or raid");
        Check(!Eligible(source with {Prerequisites=[73]}),"missing prerequisite");
        p.PartySize=2;
        Check(!Auto(boss),"party changed after context snapshot");
        p.PartySize=1;
        Check(Planner.Route([boss],context with { PartySize=4 },prefs,true).Length==0,"party preflight");
        p.Duties.Remove(source.DutyId);
        Check(!Auto(boss),"unknown access");
        p.Duties[source.DutyId]=false;
        Check(!Auto(boss),"locked");
        p.Duties[source.DutyId]=true;
        foreach (var rules in new DutyRules[] {new(false,false,false,4),new(true,true,false,4),
            new(true,false,true,4),new(true,false,false,8)})
        {
            p.Rules[source.DutyId]=rules;
            Check(!Auto(boss),"incompatible live rules");
        }
        p.Rules[source.DutyId]=new(true,false,false,4);
        p.DutyLevels[source.DutyId]=81;
        Check(!Auto(boss),"live level gate");
        p.DutyLevels[source.DutyId]=80;
        Check(Auto(boss) && Planner.Rank(boss,context,prefs).Single().Tier==6,"authorized solo at level");
        p.OnBlue=false;
        Check(!Auto(boss),"job changed");
        p.OnBlue=true;
        context.Attempts[source.Id]=prefs.MaxAttempts;
        Check(Auto(boss),"automatic solo re-entry after preset cap");
        Check(Planner.Route([boss],guided,prefs,true).Length==0,"manual lessons still limited");
        prefs.RepeatDungeonsUntilLearned=false;
        Check(!Auto(boss),"attempt cap");
        context.Attempts.Clear();
        context.Unavailable.Add(source.Id);
        Check(!Auto(boss),"temporary exclusion");
        context.Unavailable.Clear();
        var field=source with {Id="41:world",Kind="World",DutyId=0,Level=10};
        var both=boss with {Sources=[source,field]};
        Check(Planner.Route([both],context,prefs,true).Single().Pick.Source==field,"prefer field");
        prefs.Preferred[41]=source.Id;
        Check(Planner.Route([both],context,prefs,true).Single().Pick.Source==source,"pin dungeon");
        prefs.UseAutoDuty=false;
        Check(!Auto(both),"manual dungeon pin prevents unrequested fallback");
        Console.WriteLine($"PASS {checks} dungeon planner checks");
    }
}
