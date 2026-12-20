namespace SentinelAzure;

internal static class ArenaRecoveryTests
{
    internal static void Run()
    {
        int checks=0;
        void Check(bool test,string message)
        {
            if (!test) throw new InvalidDataException("Arena recovery · "+message);
            checks++;
        }
        var arena=new ArenaObservation {InArena=true,InDuty=true,Matches=true};
        var field=new ArenaObservation();
        var flow=new ArenaFlow();
        var read=new ArenaReturn();
        Progress Scan(bool known=false)=>new()
        {
            Valid=true,OnBlue=true,Territory=ApproachRules.Thal,StagesAvailable=true,
            Cleared=known?[12]:[],Stages=[new("Stage 12",known,"",12)]
        };
        void Begin()
        {
            read.Reset();
            flow.Begin(12,10);
            Check(flow.Next(arena,400).Step==ArenaStep.Fight,"stage 12 ready");
        }
        // Multiple wipe cycles do not accumulate stale combat state or
        // consume the spell-source cap. The next run still needs fresh proof.
        for (int i=0;i<8;i++)
        {
            Begin();
            Check(!flow.Defeated && !flow.Result,"clear recovery on new run");
            Check(flow.Next(arena with {Dead=true,Combat=true},2400).Step==ArenaStep.Recover,"combat stops on KO");
            Check(flow.Next(arena,3000).Step==ArenaStep.Recover && flow.Defeated,"do not attack again during auto-revival");
            Check(flow.Next(field with {Dead=true,InDuty=true},4000).Step==ArenaStep.VerifyIdentity,"zoning");
            Check(flow.Next(field with {Combat=true},5000).Step==ArenaStep.VerifyClear,"wait out lingering combat");
            var first=Scan();
            Check(!read.Read(first,12,false,true,false,6100),"never retry on just one scan");
            Check(!read.Read(first,12,false,true,false,10100),"never retry a cached scan");
            bool ready=read.Read(Scan(),12,false,true,false,12000);
            Check(ready && flow.Next(field with {RetryReady=ready},12000).Step==ArenaStep.Retry,"automatic replan");
        }
        Begin();
        Check(flow.Next(arena with {Wiped=true},500).Step==ArenaStep.Recover,"native duty wipe");
        Check(flow.Next(arena with {Matches=false},900).Step==ArenaStep.VerifyIdentity,"changed director suppresses recovery");
        Check(flow.Next(arena with {Matches=false},16500).Step==ArenaStep.Pause,"unknown duty stays untouched");
        Begin();
        Check(flow.Next(field,2000).Step==ArenaStep.VerifyClear,"missed KO frame");
        Check(!read.Read(Scan(),12,false,true,false,2000) && read.Read(Scan(),12,false,true,false,5600) &&
            flow.Next(field with {RetryReady=true},5600).Step==ArenaStep.Retry,"auto-return with no KO frame");
        Begin();
        Check(flow.Next(arena with {Dead=true},550).Step==ArenaStep.Recover &&
            flow.Next(field with {VerifiedClear=true,RetryReady=true},5000).Step==ArenaStep.Complete,
            "new clear takes precedence over late KO");
        Begin();
        Check(flow.Next(arena with {Result=true},2000).Step==ArenaStep.Results,"result");
        Check(!read.Read(Scan(),12,false,true,true,2500) && !read.Read(Scan(),12,false,true,true,8000),
            "wait longer for a delayed clear");
        Check(!read.Read(Scan(true),12,false,true,true,8500) &&
            flow.Next(field with {VerifiedClear=true},8500).Step==ArenaStep.Complete,"observe delayed flag");
        Begin();
        Check(!read.Read(Scan(true),12,true,true,false,1000) &&
            read.Read(Scan(true),12,true,true,false,5000),"prior clear is not credit for a repeat");
        Check(!read.Read(Scan(true),12,true,true,true,6000),"new repeat result suppresses retry");
        Begin();
        var stale=Scan();
        stale.Valid=false;
        var missing=Scan();
        missing.Stages.Clear();
        Check(!read.Read(Scan(),12,false,true,false,4000) &&
            !read.Read(Scan(),12,false,false,false,9000) &&
            !read.Read(Scan(),12,false,true,false,9150),"reset when return becomes unsafe");
        Check(!read.Read(stale,12,false,true,false,14000) &&
            !read.Read(missing,12,false,true,false,19000) &&
            !read.Read(Scan(),11,false,true,false,24000),"missing or incorrect data");
        Check(flow.Next(field with {Unsafe=true,RetryReady=true},25000).Step==ArenaStep.Pause,
            "unsafe state prevents retry");
        flow.Begin(12,10);
        Check(flow.Next(field with {Dead=true,RetryReady=true},400).Step==ArenaStep.Pause,"field death before entry");
        Check(flow.Next(field with {RetryReady=true},500).Step==ArenaStep.Approach,"no handoff without known duty");
        long since=100;
        Check(!ArenaReturn.LoadoutTimedOut(true,true,240000,ref since) && since==0,
            "an active long recast never pauses automatic re-entry");
        Check(!ArenaReturn.LoadoutTimedOut(true,false,240500,ref since) && since==240500 &&
            ArenaReturn.LoadoutTimedOut(true,false,390501,ref since),"unverified slot changes still have an independent timeout");
        Check(ArenaReturn.LoadoutTimedOut(false,true,390501,ref since),"guided mode keeps its existing timer");
        var order=new WorkOrder {Mode=RunMode.Complete};
        ArenaFlow.Adopt(order,12);
        Check(order.FirstStage==12 && Objectives.Goals(order,new Character()).First()==Goal.Stages,
            "manually joined stage keeps priority through Complete Blue Mage");
        var selected=new WorkOrder {Mode=RunMode.Stages,Targets=[11,12]};
        ArenaFlow.Adopt(selected,12);
        ArenaFlow.Adopt(selected,18);
        Check(selected.FirstStage==12 && selected.ContinueStages,"only selected manual stages are adopted");
        var quest=new WorkOrder {Mode=RunMode.Quests};
        ArenaFlow.Adopt(quest,12);
        Check(!quest.ContinueStages && quest.FirstStage==1,"quest gates retain their order");
        Console.WriteLine($"PASS {checks} Carnivale defeat and return checks");
    }
}
