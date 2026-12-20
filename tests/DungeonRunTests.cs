namespace SentinelAzure;

internal static class DungeonRunTests
{
    internal static void Run()
    {
        int checks=0;
        void Check(bool pass,string reason)
        {
            if (!pass) throw new InvalidDataException("Dungeon handoff · "+reason);
            checks++;
        }
        var p=Program.Sample();
        Check(DungeonRun.Prepare(new HashSet<int> {91,30},false,false)==91,"Basic Instinct first");
        Check(DungeonRun.Prepare(new HashSet<int> {91,30},true,false)==30,"then Mighty Guard");
        Check(DungeonRun.Prepare(new HashSet<int> {91,30},true,true)==0,"do not toggle guard off");
        Check(DungeonRun.Prepare(new HashSet<int> {1},false,false)==0,"do not wait for unavailable buffs");
        p.Learned=[1,13,30,36,91];
        p.Equipped=[1];
        var settings=new Character();
        Check(settings.Preferences.RepeatDungeonsUntilLearned,"keep retrying by default");
        settings.Preferences.RepeatDungeonsUntilLearned=false;
        Check(DungeonRecovery.StartingPoint("Return to the starting point for\nThe Tam-Tara Deepcroft?",
            "the Tam-Tara Deepcroft","Return to the starting point for\n?"),"localised starting-point prompt");
        Check(DungeonRecovery.StartingPoint("「地下霊殿 タムタラの墓所」の\n開始地点に戻ります。よろしいですか？",
            "地下霊殿 タムタラの墓所","「」の\n開始地点に戻ります。よろしいですか？"),"localised duty name");
        Check(!DungeonRecovery.StartingPoint("Return to your home point?","Aurum Vale","Return to the starting point for ?") &&
            !DungeonRecovery.StartingPoint("Return to the starting point for Tam-Tara?","Aurum Vale","Return to the starting point for ?") &&
            !DungeonRecovery.StartingPoint("Return to the starting point for Tam-Tara?","Tam-Tara","Accept raise from ?"),
            "wrong destination, duty and unrelated confirmations");
        foreach (var row in DungeonTeachers.All.Where(t=>t.Automatic))
        {
            var spell=p.LiveSpells.Single(x=>x.Number==row.Number);
            var source=spell.Sources.Single(x=>x.Id==row.SourceId);
            Check(DungeonRecovery.Matches(source,row.DutyId,row.TerritoryId,12,12) &&
                !DungeonRecovery.Matches(source,row.DutyId+1,row.TerritoryId,12,12) &&
                !DungeonRecovery.Matches(source,row.DutyId,row.TerritoryId+1,12,12) &&
                !DungeonRecovery.Matches(source,row.DutyId,row.TerritoryId,12,99) &&
                !DungeonRecovery.Matches(source,row.DutyId,row.TerritoryId,0,0),"exact duty recovery");
            p.DutyLevels[source.DutyId]=77;
            p.Rules[source.DutyId]=new(true,false,false,4);
            bool Ready(bool equip=true)=>DungeonRun.Eligibility(p,source,row,equip)==null;
            Check(Ready() && !Ready(false),row.SourceId+" automatic set before queue");
            p.Duties[source.DutyId]=false;
            Check(!Ready(),"duty lock");
            p.Duties[source.DutyId]=true;
            p.PartySize=2;
            Check(!Ready(),"no groups");
            p.PartySize=1;
            var kit=Loadouts.Dungeon(p,spell.Number);
            Check(kit.Ready && kit.Numbers.Contains(1) && kit.Numbers.Contains(91),"near-level kit");
            var q=new WorkOrder {Mode=RunMode.Selected,Targets=[row.Number]};
            settings.Preferences.MaxAttempts=2;
            settings.Preferences.Preferred[row.Number]=source.Id;
            var ctx=new PlannerContext(p,q.Attempts,[],x=>x.Id==source.Id && Ready());
            PlannedSpell? Pick()=>Objectives.Plan(ctx,settings,q,Goal.RemainingSpells).FirstOrDefault();
            var plan=Pick();
            Check(plan?.Pick.Source.Id==source.Id,row.SourceId+" preflight and route");
            Check(DungeonRun.Reachable(row,row.NameId,row.BaseId,true,true,20,2,false,false),"teacher");
            Check(!DungeonRun.Reachable(row,row.NameId,row.BaseId+1,true,true,20,2,false,false),"wrong model");
            Check(!DungeonRun.Reachable(row,row.NameId,row.BaseId,true,true,20,2,true,false),"finish prior pull");
            Check(!DungeonRun.Reachable(row,row.NameId,row.BaseId,true,true,26,2,false,false),"too far");
            Check(DungeonRun.Reachable(row,row.NameId,row.BaseId,true,true,24,2,false,false,true),"selected teacher stopped beyond handoff range");
            DungeonRun.Account(q,settings,plan!,Activity.Paused);
            Check(q.Attempts.Count==0 && q.Completed==0,"stop during travel");
            DungeonRun.Account(q,settings,plan!,Activity.Attempt);
            Check(q.Attempts[source.Id]==1 && Pick()?.Pick.Source.Id==source.Id && q.Completed==0,"repeat");
            DungeonRun.Account(q,settings,plan!,Activity.Attempt);
            Check(q.Attempts[source.Id]==2 && Pick()==null,"cap");
            settings.Preferences.RepeatDungeonsUntilLearned=true;
            int kills=settings.Kills;
            DungeonRun.Account(q,settings,plan!,Activity.Attempt,verifiedKill:false,wiped:true);
            Check(q.Attempts[source.Id]==3 && q.Completed==0 && settings.Kills==kills &&
                Pick()?.Pick.Source.Id==source.Id,"retry a wipe past the cap without kill credit");
            DungeonRun.Account(q,settings,plan!,Activity.Attempt,verifiedKill:false);
            Check(q.Attempts[source.Id]==4 && settings.Kills==kills && Pick()?.Pick.Source.Id==source.Id,
                "retry a completed duty without a confirmed teacher defeat");
            settings.Preferences.RepeatDungeonsUntilLearned=false;
            q.Retry();
            p.Learned.Add(row.Number);
            DungeonRun.Account(q,settings,plan!,Activity.Learned);
            Check(q.Completed==1 && Pick()==null && q.Attempts.Count==0,"learned");
            p.Learned.Remove(row.Number);
        }
        var gate=new DungeonRun.ReturnCheck();
        Check(gate.Read(p,41,false,false,true,true,0)==Activity.Running,"no exit");
        Check(gate.Read(p,41,false,true,false,true,2000)==Activity.Running,"still inside");
        Check(gate.Read(p,41,false,true,true,false,4000)==Activity.Running,"restore pending");
        Check(gate.Read(p,41,false,true,true,true,6000)==Activity.Running,"first external scan");
        Check(gate.Read(p,41,false,true,true,true,8000)==Activity.Running,"cached scan");
        var next=Program.Sample();
        Check(gate.Read(next,41,true,true,true,true,9000)==Activity.Paused,"conflicting spellbook");
        Check(gate.Read(next,41,false,true,true,true,9000)==Activity.Attempt,"verified retry");
        next.Learned.Add(41);
        Check(gate.Read(next,41,false,true,true,true,9000)==Activity.Learned,"late spellbook update");
        Console.WriteLine($"Dungeon route and return checks · {checks}");
    }
}
