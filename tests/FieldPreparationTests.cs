namespace SentinelAzure;

internal static class FieldPreparationTests
{
    internal static void Run()
    {
        int checks=0;
        void Check(bool test,string label)
        {
            if (!test) throw new InvalidDataException("Field preparation - "+label);
            ++checks;
        }
        var p=new Progress { Valid=true, OnBlue=true, Level=80, Learned=[1], LiveSpells=Feature.Directory() };
        var c=new Character { AutoEquip=true };
        var q=new WorkOrder { Mode=RunMode.Selected };
        bool reachable=true;
        var ctx=new PlannerContext(p,[],[],s=>HuntRules.CanHunt(s) && s.Level<=p.Level &&
            FieldPreparation.Ready(s,p.Level,p.Learned)) { CanPrepare=_=>reachable };
        PlannedSpell[] Plan(int n,bool automatic=true,Goal goal=Goal.RemainingSpells)
        {
            q.Targets=[n];
            return Objectives.Plan(ctx,c,q,goal,null,automatic);
        }
        bool Is(int n,params int[] expected) =>
            Plan(n).Select(x=>x.Spell.Number).Order().SequenceEqual(expected.Order());
        Check(Is(73,24,31),"both Wamoura prerequisites");
        Check(Plan(73).All(x=>x.Pick.Reason.Contains("#73")),"explain prerequisite");
        Check(Plan(73,false).Single().Spell.Number==73,"manual guidance keeps selected target");
        p.Learned.Add(35);
        Check(Is(73,31),"Missile replaces Flying Sardine");
        p.Learned.Add(31);
        Check(Is(73,73),"resume target after learning");
        p.Learned=[1];
        Check(Is(107,40) && Is(5,40),"controlled damage");
        Check(Is(108,40),"high level Slippery Armadillo");
        p.Level=73;
        var close=Plan(108).Single().Spell.Number;
        Check(close is 24 or 40,"near level alternatives are exclusive");
        p.Learned.Add(24);
        Check(Is(108,108),"near level Flying Sardine");
        p.Level=80;
        Check(Is(108,40),"avoid high damage at high level");
        Check(Is(57,12),"Bristle");
        Check(p.LiveSpells.Single(x=>x.Number==57).Sources.Any(s=>s.Prerequisites.Contains(12)),"source data preserved");
        Check(Plan(57,true,Goal.Prerequisites).Single().Spell.Number==12,"job preparation");
        Check(Plan(57,true,Goal.Stages).Single().Spell.Number==12,"stage preparation");
        p.Learned=[1];
        c.AutoEquip=false;
        Check(Is(73),"auto equip off");
        c.AutoEquip=true;
        reachable=false;
        Check(Is(73),"no trip for an inaccessible target");
        reachable=true;
        p.Level=60;
        Check(Is(107) && Is(5),"no trip for high target or high prerequisite");
        p.Level=80;
        c.Preferences.Preferred[31]="31:t141:toxictoad";
        Check(Plan(73).Single(x=>x.Spell.Number==31).Pick.Source.Id==c.Preferences.Preferred[31],"pinned helper");
        ctx.Unavailable.Add(c.Preferences.Preferred[31]);
        Check(Is(73),"avoid partial setup when pinned helper unavailable");
        c.Preferences.Preferred.Clear();
        ctx.Unavailable.Clear();
        c.Preferences.Preferred[73]="73:other";
        Check(Is(73),"do not replace a target pin");
        c.Preferences.Preferred.Clear();
        ctx.Attempts["73:t401:abalathianwamoura"]=c.Preferences.MaxAttempts;
        Check(Is(73),"target attempt cap");
        ctx.Attempts.Clear();
        foreach (var site in p.LiveSpells.Single(x=>x.Number==40).Sources.Where(x=>x.World))
            ctx.Attempts[site.Id]=c.Preferences.MaxAttempts;
        Check(Is(107),"helper attempt cap");
        ctx.Attempts.Clear();
        var claw=p.LiveSpells.Single(x=>x.Number==40);
        p.LiveSpells=[..p.LiveSpells.Where(x=>x.Number!=40),claw with
            { Sources=claw.Sources.Select(x=>x with {Prerequisites=[107]}).ToArray() }];
        Check(Is(107),"circular prerequisite blocked");
        Check(q.Targets.SequenceEqual([107]) && p.Learned.SetEquals([1]),"selection and live spells unchanged");
        Console.WriteLine($"PASS {checks} field prerequisite checks");
    }
}
