using Newtonsoft.Json;
namespace SentinelAzure;
internal static class ReviewTests
{
    internal static void Run()
    {
        int checks=0;
        void Test(bool yes) { checks++; if(!yes) throw new Exception("Review check "+checks); }
        var run=new StageAttempt {Stage=12,Act=2,Start=500,End=3000,Outcome="Clear"};
        for(int m=0;m<16;m++) run.Sample(100,(m&1)>0,(m&2)>0,(m&4)>0);
        run.Sample(1000,false,false,false);
        Test(run.Moving==800 && run.Casting==400 && run.Idle==200 && run.Holding==200);
        Test(run.Elapsed==2500 && run.BestEligible);
        Test(run.Damage==null && run.Executed==null);
        Test(StageAttempt.Best([new(){Stage=12,Act=1,Start=0,End=1,Outcome="Defeat"},new(){Stage=12,Act=2,End=1,Joined=true,Outcome="Clear"},run],12)==run);
        Test(StageAttempt.Best([run],10)==null);
        var character=new Character { Runs=Enumerable.Repeat(run,130).ToList(), BestStage=new(){{12,2500}} };
        character.Normalize();
        var restored=JsonConvert.DeserializeObject<Character>(JsonConvert.SerializeObject(character))!;
        Test(restored.Runs.Count==100 && restored.BestStage[12]==2500 && restored.Runs[0].Healing==null);
        using var f=new Feature(new Settings(),null,Program.Sample());
        Test(!f.Offers().Any());
        Test(!f.RestoreDisplay("{\"AutoEquip\":true}",true));
        Test(!f.RestoreDisplay("{\"Tracker\":true}",true));
        Console.WriteLine($"Azure review and isolation · {checks} checks passed");
    }
}
