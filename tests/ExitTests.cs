using Route=SentinelAzure.CarnivaleExit.Route;
using Control=SentinelAzure.CarnivaleExit.Control;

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
        Route last=Route.None;
        Activity Step(long now,bool result=true,bool ready=true,int stage=2,ulong owner=7,
            bool combat=false,bool present=true,bool blocked=false,bool canLeave=true)
        {
            var control=!result ? Control.NoResult : blocked ? Control.Blocked
                : !present ? Control.MissingButton : ready ? Control.ReadyButton : Control.Blocked;
            var route=CarnivaleExit.Choose(control,combat,canLeave);
            var tick=gate.Advance(stage,owner,now,route,"Waiting for a verified result.",out last);
            if (last!=Route.None) exits++;
            return tick.State;
        }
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
        gate.Advance(2,7,38500,Route.Button,"",out var uncertain);
        Check(uncertain==Route.Button && gate.Sent && Step(39500)==Activity.Running && exits==2,
            "an uncertain native result cannot cause a duplicate request");

        Check(CarnivaleExit.MatchButton(32,"Sortir"," Sortir ") &&
            !CarnivaleExit.MatchButton(32,"Sortir","Exit") && !CarnivaleExit.MatchButton(32,"Exit","Exit now") &&
            !CarnivaleExit.MatchButton(27,"Exit","Exit") && !CarnivaleExit.MatchButton(32,"",""),
            "only the exact localized label on the results button");
        gate.Reset();
        Check(CarnivaleExit.Complete(40,40,186,118200),"stage 11 result with a clear time of three minutes six seconds");
        Step(40000,stage:11,combat:true,canLeave:false);
        Step(40499,stage:11,combat:true,canLeave:false);
        Check(exits==2,"allow time for the results screen to settle");
        Step(40500,stage:11,combat:true,canLeave:false);
        Check(exits==3 && last==Route.Button,"a verified Exit click works while the combat flag is stuck");
        Step(41000,stage:11,combat:true);
        Check(exits==3 && last==Route.None,"no second click even with the combat flag still set");

        gate.Reset();
        Step(42000,present:false,combat:true);
        Step(43000,present:false,combat:true);
        Step(44000,ready:false);
        Step(45000,ready:false);
        Step(46000,blocked:true);
        Step(47000,blocked:true);
        Step(48000,present:false,canLeave:false);
        Step(49000,present:false,canLeave:false);
        Check(exits==3,"combat, blocked dialogs, disabled buttons and non-leavable content prohibit fallback");
        Step(50000);
        Step(50500,present:false);
        Check(exits==3,"switching exit paths restarts settling");
        Step(51000,present:false);
        Check(exits==4 && last==Route.Native,"safe native fallback when the button is missing out of combat");
        gate.Reset();
        gate.Advance(11,7,52000,Route.None,"Exit button missing.",out _);
        var timeout=gate.Advance(11,7,67000,Route.None,"Exit button missing.",out last);
        Check(timeout.State==Activity.Paused && timeout.Message.Contains("Exit button missing.") && last==Route.None,
            "timeout preserves the cause and avoids a speculative action");
        Console.WriteLine($"PASS {count} Masked Carnivale result and exit checks");
    }
}
