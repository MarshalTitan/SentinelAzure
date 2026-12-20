using System.Numerics;

namespace SentinelAzure;

internal static class DutyLessonTests
{
    internal static void Run()
    {
        int count=0;
        void Check(bool test,string why)
        {
            if (!test) throw new InvalidDataException("Duty lesson · "+why);
            ++count;
        }
        AzureSource tam=new() { Id="41:d2:galvanththedominator",Kind="Dungeon",Unrestricted=true,
            TerritoryId=1037,DutyId=2,EnemyId=73 };
        AzureSource vale=new() { Id="10:d5:coincounter",Kind="Dungeon",Unrestricted=true,
            TerritoryId=1331,DutyId=5,EnemyId=1533 };
        Check(DutyLesson.Supports(tam) && DutyLesson.Supports(vale),"two reviewed learning stops");
        Check(!DutyLesson.Supports(tam with { DutyId=5 }) && !DutyLesson.Supports(vale with { TerritoryId=1037 }) &&
            !DutyLesson.Supports(vale with { EnemyId=73 }) && !DutyLesson.Supports(tam with { Unrestricted=false }),
            "mismatched source rejected");
        Check(DutyLesson.Solo(true,false,false,0,false) && DutyLesson.Solo(true,false,false,1,false),
            "unrestricted solo duty");
        Check(!DutyLesson.Solo(false,false,false,1,false) && !DutyLesson.Solo(true,true,false,1,false) &&
            !DutyLesson.Solo(true,false,true,1,false) && !DutyLesson.Solo(true,false,false,2,false) &&
            !DutyLesson.Solo(true,false,false,1,true),"group, synced and explorer modes rejected");
        Check(DutyLesson.Boss(2,73,76) && DutyLesson.Boss(5,1533,0x4B0D) &&
            !DutyLesson.Boss(5,73,76) && !DutyLesson.Boss(2,73,75),"boss identity");
        Check(DutyLesson.Add(2,456,125) && DutyLesson.Add(2,110,126) && DutyLesson.Add(2,111,127) &&
            !DutyLesson.Add(2,110,125) && !DutyLesson.Add(5,456,125),"only the three known adds in Tam-Tara");
        Check(DutyLesson.Lesson(2,987) && DutyLesson.Lesson(5,45743) &&
            !DutyLesson.Lesson(5,987) && !DutyLesson.Lesson(2,362) && !DutyLesson.Lesson(5,629),
            "current encounter effects only");
        Check(DutyLesson.TeachingEffect(2,42,42,22,21,987,0) &&
            DutyLesson.TeachingEffect(5,42,42,1,uint.MaxValue,0,45743),
            "fresh teaching action or alternate spell, including sequence wrap");
        Check(!DutyLesson.TeachingEffect(2,42,111,22,21,987,0) &&
            !DutyLesson.TeachingEffect(2,42,42,21,21,987,0) &&
            !DutyLesson.TeachingEffect(2,42,42,0,21,987,0) &&
            !DutyLesson.TeachingEffect(5,42,42,22,21,987,0),
            "stale, incomplete, different teacher and wrong encounter never release damage");
        Check(DutyLesson.ConfirmDeath(2,34,34,73,76,true,0) &&
            DutyLesson.ConfirmDeath(5,34,34,1533,0x4B0D,true,0),"locked teacher death");
        Check(!DutyLesson.ConfirmDeath(5,34,34,1533,0x4B0D,false,0) &&
            !DutyLesson.ConfirmDeath(5,34,34,1533,0x4B0D,true,500) &&
            !DutyLesson.ConfirmDeath(2,34,35,73,76,true,0) &&
            !DutyLesson.ConfirmDeath(2,0,0,73,76,true,0) &&
            !DutyLesson.ConfirmDeath(2,34,34,456,125,true,0),"missing, living or wrong actor");
        static Progress Scan()=>new() {Valid=true,OnBlue=true};
        var window=new DutyLesson.KillWindow();
        var first=Scan();
        Check(!window.Ready(false,first,11000,false) && !window.Confirmed,"despawn alone is inconclusive");
        Check(!window.Ready(true,first,11500,false) && window.Confirmed &&
            !window.Ready(false,first,20100,false),"no retry on stale spellbook");
        Check(!window.Ready(false,Scan(),21000,true) && !window.Ready(false,new(),22000,false) &&
            !window.Ready(false,Scan(),22500,false) && window.Ready(false,Scan(),23000,false),
            "retry requires two distinct, valid, out-of-combat post-kill scans");
        window.Reset();
        Check(!window.Confirmed && !window.Ready(true,Scan(),100,false) &&
            !window.Ready(false,Scan(),300,false) && !window.Ready(false,Scan(),8099,false) &&
            window.Ready(false,Scan(),8100,false),"reset and full spellbook grace period");
        Check(DutyLesson.Weaken(4600,10000,300,20,true,true)==17 &&
            DutyLesson.Weaken(4600,10000,300,45,true,true)==24,"lower potency at higher levels");
        Check(DutyLesson.Weaken(4400,10000,300,20,true,true)==0 &&
            DutyLesson.Weaken(4400,10000,300,80,false,false)==0,"hold below the trigger");
        Check(DutyLesson.Weaken(4600,10000,1700,20,true,true)<0 &&
            DutyLesson.Weaken(4600,10000,0,80,true,true)<0 &&
            DutyLesson.Weaken(4600,10000,0,20,false,false)<0,"do not risk a lethal cast");
        Check(DutyLesson.Weaken(1001,2000,1000,80,true,true,true)==36 &&
            DutyLesson.Weaken(1000,2000,1000,80,true,true,true)<0,"fixed damage strictly nonlethal");
        Check(DutyLesson.Weaken(950,2000,1000,80,true,true,true,true)==35 &&
            DutyLesson.Weaken(890,2000,1000,80,true,true,true,true)==0 &&
            DutyLesson.Weaken(1100,1000,0,80,false,false,true,true)==0,"bounded fallback and invalid HP");
        Vector3 tamCenter=new(-52.765f,3,-12.789f), entrance=tamCenter+Vector3.UnitX*20;
        var walk=DutyLesson.ApproachGoal(2,entrance,tamCenter,12);
        Check(walk is {} point && Vector3.Distance(point,tamCenter)<12 &&
            DutyLesson.ShortRoute(2,entrance,point,[entrance,point]),"short arena entrance approach");
        Check(DutyLesson.ApproachGoal(2,entrance,tamCenter,3.8f) is {} close &&
            Vector3.Distance(close,tamCenter)<3.8f,"close in for self-centred 1000 Needles");
        Check(DutyLesson.ApproachGoal(5,entrance,tamCenter,12)==null &&
            DutyLesson.ApproachGoal(2,entrance,tamCenter+Vector3.UnitY*5,12)==null &&
            DutyLesson.ApproachGoal(2,tamCenter,tamCenter,12)==null,"wrong floor, arena, or already in range");
        Check(!DutyLesson.ShortRoute(2,entrance,tamCenter,[]) &&
            !DutyLesson.ShortRoute(2,entrance,tamCenter,[entrance+Vector3.UnitX*9,tamCenter]) &&
            !DutyLesson.ShortRoute(2,entrance,entrance,[entrance]),"empty, long or peripheral paths rejected");
        Check(DutyLesson.Danger(987,new(9,0),0) && !DutyLesson.Danger(987,new(12,0),0),"Mind Blast radius");
        Check(DutyLesson.Danger(45743,new(0,20),0) && !DutyLesson.Danger(45743,new(5,15),0) &&
            !DutyLesson.Danger(45743,new(0,-8),0) && DutyLesson.Danger(45743,new(12,0),MathF.PI/2),
            "Glower line respects facing");
        Check(DutyLesson.Danger(45744,new(1,5),0) && !DutyLesson.Danger(45745,new(0,-5),0) &&
            DutyLesson.Danger(45746,new(0,-5),0) && !DutyLesson.Danger(45747,new(0,2),0),
            "swipe, swing and donut attacks");
        Vector2 center=new(-149.88f,-141.28f), boss=center-new Vector2(0,8);
        var dodge=DutyLesson.Sidestep(45743,center,boss,0,3);
        Check(dodge.HasValue && !DutyLesson.Danger(45743,dodge.Value-boss,0) &&
            Vector2.Distance(center,dodge.Value)<=15,"safe dodge in central disk");
        Check(!DutyLesson.Sidestep(45743,center,boss,0,.2f).HasValue &&
            !DutyLesson.Sidestep(45743,new(0,10),new(0,0),0,3).HasValue,
            "no blind movement outside the verified arena or too late");
        Console.WriteLine($"Dungeon lessons · {count} checks passed");
    }
}
