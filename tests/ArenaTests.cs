namespace SentinelAzure;

internal static class ArenaTests
{
    internal static void Run()
    {
        int checks=0;
        void Check(bool ok,string label)
        {
            if (!ok) throw new InvalidDataException("Arena queue · "+label);
            checks++;
        }
        var p=Program.Sample();
        var c=new Character();
        var order=new WorkOrder { Mode=RunMode.Complete };
        p.Cleared=[..Enumerable.Range(1,10),25];
        p.Stages=AzureStages.All.Select(s=>new Objective(s.Name,p.Cleared.Contains(s.Number),"",(uint)s.Number)).ToList();
        p.Learned=[1,31,103,50,24,29,57,73,58,77,13,63,108,7,55,11,33,53,60,17,59,28,30,15];
        var set=Objectives.Build(p,c,LoadoutMode.Carnivale,11);
        Check(p.Cleared.Count==11 && p.Stages.First(s=>s.Done==false).Id==11,"nonconsecutive clears");
        Check(set.Ready && set.Numbers.Length<=24 && !set.Numbers.Contains(97) &&
            BombRules.Usable(set.Numbers.ToHashSet()),"learned set without Hydro Pull");
        Check(ArenaFlow.Requested(order,c,p,11),"Complete Blue Mage joins a manual entry");
        order.Mode=RunMode.Stages;
        order.Targets=[12];
        Check(!ArenaFlow.Requested(order,c,p,11),"wrong stage");
        order.Targets=[11];
        Check(ArenaFlow.Requested(order,c,p,11),"specific stage");
        c.AutomateStages=false;
        Check(!ArenaFlow.Requested(order,c,p,11),"opt out");
        c.AutomateStages=true;
        c.PrepareStages=false;
        Check(!ArenaFlow.Requested(order,c,p,11),"preparation off");
        c.PrepareStages=true;
        p.Valid=false;
        Check(!ArenaFlow.Requested(order,c,p,11),"stale data");
        p.Valid=true;
        foreach (var mode in Enum.GetValues<RunMode>().Except([RunMode.Stages,RunMode.Complete]))
        {
            order.Mode=mode;
            Check(!ArenaFlow.Requested(order,c,p,11),"no accidental entry in "+mode);
        }
        order.Mode=RunMode.Complete;
        p.Stages.RemoveAll(o=>o.Id==11);
        Check(!ArenaFlow.Requested(order,c,p,11),"missing stage data");
        var flow=new ArenaFlow();
        var field=new ArenaObservation();
        var arena=field with {InArena=true,InDuty=true,Matches=true};
        void Expect(ArenaObservation frame,long time,ArenaStep expected)
        {
            var tick=flow.Next(frame,time);
            Check(tick.Step==expected,$"expected {expected}, got {tick.Step} at {time}");
        }
        flow.Begin(11,1);
        Expect(field,10,ArenaStep.Approach);
        Expect(field with {AtAttendant=true},50,ArenaStep.Register);
        Expect(field with {Pending=true},800,ArenaStep.Register);
        Expect(field with {InDuty=true},1400,ArenaStep.VerifyIdentity);
        Expect(arena with {Matches=false},2200,ArenaStep.VerifyIdentity);
        Expect(arena,2600,ArenaStep.Fight);
        Expect(arena with {Combat=true},4000,ArenaStep.Fight);
        Expect(arena,17000,ArenaStep.Fight);
        Expect(arena with {Combat=true},25000,ArenaStep.Fight);
        Expect(arena with {Result=true},46000,ArenaStep.Results);
        Expect(arena,46700,ArenaStep.Results);
        Expect(field,48100,ArenaStep.VerifyClear);
        Expect(field with {VerifiedClear=true},50700,ArenaStep.Complete);
        flow.Begin(11,1);
        Check(!flow.Seen,"new run resets clear evidence");
        Expect(arena with {Combat=true},2,ArenaStep.Fight);
        Expect(arena with {Dead=true},200,ArenaStep.Recover);
        flow.Begin(11,1);
        Expect(arena with {Matches=false},20,ArenaStep.VerifyIdentity);
        Expect(arena with {Matches=false},15021,ArenaStep.Pause);
        flow.Begin(11,1);
        Expect(arena,10,ArenaStep.Fight);
        Expect(field,20,ArenaStep.VerifyClear);
        Expect(field,30021,ArenaStep.Pause);
        Expect(field with {Unsafe=true},31000,ArenaStep.Pause);
        Expect(field with {Combat=true},31100,ArenaStep.Pause);
        flow.Begin(11,1);
        Expect(field,600001,ArenaStep.Pause);
        Console.WriteLine($"PASS {checks} Stage 11 queue, manual entry, wave boundaries and clear checks");
    }
}
