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
        Check(DutyLesson.Weaken(4600,10000,300,20,true,true)==17 &&
            DutyLesson.Weaken(4600,10000,300,45,true,true)==24,"lower potency at higher levels");
        Check(DutyLesson.Weaken(4400,10000,300,20,true,true)==0 &&
            DutyLesson.Weaken(4400,10000,300,80,false,false)==0,"hold below the trigger");
        Check(DutyLesson.Weaken(4600,10000,1700,20,true,true)<0 &&
            DutyLesson.Weaken(4600,10000,0,80,true,true)<0 &&
            DutyLesson.Weaken(4600,10000,0,20,false,false)<0,"do not risk a lethal cast");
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
