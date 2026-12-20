using System.Numerics;
using static SentinelAzure.StageCombatRules;

namespace SentinelAzure;

internal static class StageEngageTests
{
    internal static void Run()
    {
        int count=0;
        void Check(bool passed,string label)
        {
            if (!passed) throw new InvalidDataException("Stage approach - "+label);
            ++count;
        }
        Check(StageEngage.FacingAllowed(0) && StageEngage.FacingAllowed(565) &&
            !StageEngage.FacingAllowed(566) && !StageEngage.FacingAllowed(500),
            "auto-facing and normal responses can proceed to action status");
        Check(StageEngage.TooFar(566) && !StageEngage.TooFar(565),"only the distance error is classified as out of range");
        Foe plant=new() { Id=71,BaseId=0x271A,Name="Roselet",Pos=new(100,90),Radius=1 };
        Battle b=new() { Pos=new(100,115),Now=100,Stage=12,Act=1,Enemies=[plant],Equipped=[1],Ready=[1] };
        var attack=Intent.Cast(1,plant,"Water Cannon");
        var recast=Intent.Wait("Waiting for a suitable spell or recast.") with { Target=plant.Id,Spell=1 };
        var engage=new StageEngage();
        Intent Begin() => engage.Begin(b,plant,1,26,false,"out of range (566)");
        var approach=Begin();
        Check(approach.Kind==Play.Move && approach.Point is {} goal && goal.Y<b.Pos.Y &&
            approach.Reason.Contains("Roselet") && approach.Reason.Contains("24") && approach.Reason.Contains("566"),
            "target, hitbox distance and actual failure visible");
        Check(engage.Continue(b with {Now=200},attack).Point==approach.Point &&
            engage.Continue(b with {Now=300},recast).Point==approach.Point && engage.Moving,
            "same cast and its cooldown keep the original movement goal");
        Check(engage.Continue(b with {Now=500,Pos=approach.Point!.Value},attack)==attack && !engage.Moving,
            "release the goal at arrival and let the action be verified again");
        engage.Reset();
        Begin();
        var lesson=LessonWatch.Filter(b with {InCombat=true},plant,attack,"watched cast",true,4000);
        Check(lesson.Kind==Play.Wait && engage.Continue(b,lesson)==lesson && !engage.Moving,
            "a watched teacher takes priority over movement");
        engage.Reset();
        var hydnora=plant with {BaseId=0x271B,Name="Hydnora",CurrentHp=50000,MaxHp=50000};
        var bossFight=b with {Act=2,Enemies=[hydnora],Ready=[1,20]};
        engage.Begin(bossFight,hydnora,1,26,false,"out of range (566)");
        var burst=Burst.Choose(bossFight,Intent.Cast(1,hydnora,"Water Cannon"));
        Check(burst.Spell==20 && engage.Continue(bossFight,burst)==burst && !engage.Moving,
            "an eligible burst action keeps priority");
        foreach (var next in new[]{Intent.Wait("Watching a teacher."),Intent.Wait("Reflect"),Intent.Face(new(90,90),"Gaze"),
            Intent.Move(new(108,112),"Dodge"),Intent.Cast(24,plant,"Interrupt"),Intent.Cast(58,null,"Heal"),
            Intent.Cast(12,null,"Bristle"),Intent.Pause("Stop"),attack with {Target=99}})
        {
            engage.Reset();
            Begin();
            Check(engage.Continue(b,next)==next && !engage.Moving,"do not supersede "+next.Reason);
        }
        foreach (var changed in new[]{b with {Act=2},b with {Stage=13},b with {Status=new(){{960,5}}},
            b with {Enemies=[plant with {Targetable=false}]},b with {Enemies=[plant with {BaseId=1234}]},
            b with {Enemies=[plant with {Pos=new(100,100)}]}})
        {
            engage.Reset();
            Begin();
            Check(engage.Continue(changed,attack)==attack && !engage.Moving,"stale approaches cancelled");
        }
        var pool=new Foe { BaseId=0x1E8FEA, Pos=new(100,105),Targetable=false };
        Check(!StageEngage.Clear(b with {Enemies=[plant,pool]},[new(100,0,95)]),"cannot cross a damage pool");
        var telegraph=new Foe {Cast=555,Shape=2,CastPos=new(100,113),Left=2,Range=1};
        engage.Reset();
        Begin();
        var stop=engage.Continue(b with {Enemies=[plant,telegraph]},attack,[new(100,0,112)]);
        Check(stop.Kind==Play.Wait && !engage.Moving,"a newly appeared telegraph stops movement");
        Check(!StageEngage.Clear(b,[new(float.NaN,0,90)]) && !StageEngage.Clear(b,[new(100,0,128)]) &&
            !StageEngage.Clear(b with {Stage=31},[new(100,0,117)]),"reject invalid or out-of-bounds waypoints");
        engage.Reset();
        var angle=engage.Begin(b,plant,1,26,true,"sight");
        Check(angle.Kind==Play.Move && Math.Abs(angle.Point!.Value.X-100)>1,"change angle for sight");
        engage.Reset();
        var cover=b with {Stage=14,Act=2};
        var corner=engage.Begin(cover,plant,1,26,true,"sight");
        Check(corner.Point is {} end && StageFloor.Path(14,2,new(end.X,0,end.Y),plant.Pos).Count==1,
            "recover a clear firing line around a temporary arena wall");
        engage.Reset();
        engage.Remember(plant.Id,1,b.Now,"action status 123");
        Check(engage.Continue(b,recast).Reason=="action status 123" &&
            engage.Continue(b with {Now=1200},recast)==recast,"keep a targeted failure visible during a short backoff");
        engage.Reset();
        Begin();
        Check(engage.Continue(b with {Now=10001},attack).Kind==Play.Pause,"bound a stalled approach");
        engage.Reset();
        Check(Begin().Kind==Play.Move && Begin().Kind==Play.Move && Begin().Kind==Play.Move &&
            Begin().Kind==Play.Pause,"no endless repositioning on repeated refusal");
        engage.Reset();
        Check(engage.Begin(b,plant,7,15,true,"Loom").Kind!=Play.Move,"never substitute a walk for a scripted Loom");
        Console.WriteLine($"Stage approach - {count} checks passed");
    }
}
