namespace SentinelAzure;

internal static class ExitTests
{
    internal static void Run()
    {
        int count=0, exits=0;
        void Check(bool ok,string label)
        {
            if (!ok) throw new InvalidDataException("Carnivale exit - "+label);
            count++;
        }

        Check(CarnivaleExit.Complete(14,14,12,100),"loaded final result");
        Check(!CarnivaleExit.Complete(0,0,12,100) && !CarnivaleExit.Complete(14,13,12,100),
            "missing or unrelated result window");
        Check(!CarnivaleExit.Complete(14,14,0,100) && !CarnivaleExit.Complete(14,14,12,0) &&
            !CarnivaleExit.Complete(14,14,uint.MaxValue,100) && !CarnivaleExit.Complete(14,14,12,uint.MaxValue),
            "unpopulated result fields");

        var gate=new CarnivaleExit.Gate();
        Activity Step(long now,bool result=true,bool ready=true,int stage=2,ulong owner=7) =>
            gate.Advance(stage,owner,now,result,ready,() => exits++).State;
        Check(Step(0,stage:0)==Activity.Paused && Step(1,stage:33)==Activity.Paused &&
            Step(2,owner:0)==Activity.Paused && exits==0,"invalid stage and logout");
        Check(Step(10,false)==Activity.Running && Step(1000,false)==Activity.Running &&
            Step(15010,false)==Activity.Paused && exits==0,"between acts or missing clear never exits");
        Check(Step(15011)==Activity.Paused && exits==0,"late evidence does not reopen the expired attempt");

        gate.Reset();
        Check(Step(16000)==Activity.Running && Step(16600,owner:8)==Activity.Paused &&
            Step(16601,stage:3)==Activity.Paused && exits==0,"character and stage are bound to the attempt");
        gate.Reset();
        Check(Step(17000)==Activity.Running && Step(17500,ready:false)==Activity.Running &&
            Step(18000)==Activity.Running && Step(18499)==Activity.Running && exits==0,
            "dialog or non-leavable content interrupts the settling time");
        Check(Step(18500,result:false)==Activity.Running && Step(19000)==Activity.Running &&
            Step(19499)==Activity.Running && exits==0,"disappearing result interrupts the settling time");
        Check(Step(19500)==Activity.Running && gate.Sent && exits==1,"one exit after a stable result");
        Check(Step(20400)==Activity.Running && Step(34500)==Activity.Paused && exits==1,
            "no repeated exit or inferred success if the return transition stalls");
        gate.Reset();
        Check(!gate.Sent && Step(36000,stage:32)==Activity.Running &&
            Step(36500,stage:32)==Activity.Running && exits==2,"a new owned run may exit once");
        gate.Reset();
        Step(38000);
        try { gate.Advance(2,7,38500,true,true,() => throw new InvalidOperationException()); }
        catch (InvalidOperationException) { }
        Check(gate.Sent && Step(39500)==Activity.Running && exits==2,
            "an uncertain native result cannot cause a duplicate request");
        Console.WriteLine($"PASS {count} Masked Carnivale result and exit checks");
    }
}
