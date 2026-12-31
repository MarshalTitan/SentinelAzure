using System.Numerics;

namespace SentinelAzure;

internal static class StageMotionTests
{
    internal static void Run()
    {
        int checks=0;
        void Check(bool condition,string reason)
        {
            if (!condition) throw new InvalidDataException("Cast and dodge · "+reason);
            checks++;
        }

        StageMotion motion=new();
        Vector3 here=new(100,0,100);
        Check(StageMotion.NeedsStop(20) && !StageMotion.NeedsStop(0),"hardcast versus instant");
        Check(!motion.Sample(here,0,true) && !motion.Sample(here,330,true),"moving path blocks a spell");
        Check(!motion.Sample(here,440,false) && !motion.Sample(here+Vector3.UnitX,550,false),
            "stopping navigation alone does not settle a cast");
        here+=Vector3.UnitX;
        Check(!motion.Sample(here,660,false) && !motion.Sample(here,770,false) &&
            motion.Sample(here,880,false),"several actual stationary frames");
        Check(motion.Sample(here+Vector3.UnitX*.005f,990,false),"harmless jitter");
        Check(!motion.Sample(here+Vector3.UnitX*.1f,1100,false),"external movement blocks stationary casts");
        Check(!motion.Sample(here,1800,false) && !motion.Sample(here,1800,false) &&
            !motion.Sample(here,2100,false),"long sampling gap and duplicate frames");
        motion.Reset();
        for (int n=0;n<7;n++)
            Check(!motion.Sample(here+Vector3.UnitX*n*.015f,n*110,false),"slow cumulative movement");
        Check(!motion.Sample(new(float.NaN,0,100),1000,false),"bad position");

        StageDefense guard=new();
        guard.Requested(true,100);
        Check(guard.Committed(false,false,380),"hold between UseAction and cast start");
        Check(guard.Committed(true,false,450) && guard.Committed(true,false,2200),"finish an active cast");
        Check(!guard.Committed(false,false,2300),"release movement after cast");
        guard.Requested(true,2400);
        Check(!guard.Committed(false,false,3600),"no indefinite lock on a rejected request");
        guard.Requested(false,4000);
        Check(!guard.Committed(false,false,4050) && guard.Committed(false,true,4100),"instant versus queued");
        guard.Requested(true,4200);
        guard.Reset();
        Check(!guard.Committed(false,false,4250),"act change releases pending cast");
        Check(StageCombat.CastHeading(0,MathF.PI,MathF.PI)==0 &&
            StageCombat.CastHeading(MathF.PI,0,0)==MathF.PI,"respect actual cast direction including zero");
        Check(StageCombat.CastHeading(float.NaN,1,2)==1 &&
            StageCombat.CastHeading(float.NaN,float.NaN,2)==2,"missing cast direction");
        Check(StageCombat.CastLeft(3.5f,4,1.5f,35)==2,"actual deadline takes priority over visual duration");
        Check(StageCombat.CastLeft(0,0,0,35)==3.5f && StageCombat.CastLeft(0,2,1,35)==1,
            "first frame of a telegraph");
        Check(StageCombat.CastLeft(3.5f,4,3.5f,35)>0 && StageCombat.CastLeft(0,0,0,0)==0,
            "avoid a telegraph through the last active frame");

        Foe boss=new() {BaseId=0x271B,Id=82,Radius=6.96f,Pos=new(100,100),Rotation=0,Targetable=true};
        Battle scene=new() {Stage=12,Act=2,PlayerId=1,Enemies=[boss],Pos=new(100,111),Now=5000,InCombat=true};
        var walk=Intent.Move(new(105,105),"Move closer");
        Check(!StageDefense.Urgent(scene,walk,33),"ordinary approach never cancels Ram's Voice");
        var pool=new Foe { Id=128,BaseId=0x1E8FEA,Pos=new(100,95),Targetable=false };
        Check(guard.Resolve(scene with {Enemies=[pool]},Intent.Move(new(100,86),"approach")).Kind==Play.Wait,
            "do not cross a lingering pool to reach an otherwise safe destination");
        Check(guard.Resolve(scene with {Enemies=[pool],Pos=pool.Pos},Intent.Move(scene.Pos,"escape")).Kind==Play.Move,
            "the return guard never stops an escape from a pool");
        Check(!StageDefense.Urgent(scene with {Enemies=[pool]},walk,33) &&
            StageDefense.Urgent(scene with {Enemies=[pool with {Pos=scene.Pos}]},walk,33),
            "only a nearby pool interrupts the cast");
        Check(!StageDefense.Urgent(scene,Intent.Cast(1,boss,"Damage"),33),"no filler cancellation");
        Check(StageDefense.Urgent(scene,Intent.Face(new(100,120),"Gaze"),33),"gaze still preempts a cast");
        Check(StageDefense.Urgent(scene with {Status=new(){{960,2}}},Intent.Wait("stop"),33),"Pyretic");
        Check(StageDefense.Urgent(scene with {Stage=17},Intent.Cast(24,boss,"interrupt"),33),
            "interrupt outside Stage 12");
        foreach (uint cast in new uint[]{14751,14754})
        {
            var current=boss with {Cast=cast,Left=3.1f,Shape=3,Range=cast==14751?10:40};
            var b=scene with {Enemies=[current]};
            var dodge=Tactics.Decide(b);
            Check(dodge.Kind==Play.Move && StageDefense.Urgent(b,dodge,33),"dodge must preempt a hardcast");
            var point=guard.Resolve(b,dodge).Point!.Value;
            Check(!Tactics.Unsafe(current,point),"chosen escape is clear");
            var step=b with {Pos=Vector2.Lerp(b.Pos,point,.25f)};
            Check(guard.Resolve(step,Intent.Move(new(99,100),"new relative position")).Point==point,
                "do not restart an active route on every frame");
            var other=new Foe{Id=95,BaseId=0x233C,Targetable=false,Cast=109,Shape=2,CastPos=point,Range=2,Left=1};
            var both=step with {Enemies=[current,other]};
            Check(guard.Resolve(both,Tactics.Decide(both)).Point!=point,"new danger invalidates the old destination");
            guard.Reset();
            guard.Resolve(b,dodge);
            Check(guard.Resolve(scene,walk)==walk,"cleared cone no longer owns the route");
            Check(guard.Resolve(b with {Pos=point},Intent.Move(b.Pos,"return")).Kind==Play.Wait,
                "do not run back into the cone");
            Check(!StageDefense.Urgent(b with {Pos=point},walk,33),"cast can finish in safety");
        }
        var fumes=scene with {Enemies=[boss with {Cast=14753,Shape=2,Range=50,Left=2.9f}]};
        Check(StageDefense.Urgent(fumes,Intent.Cast(29,null,"mitigate"),1),"last chance Diamondback");
        foreach (int n in new[]{19,23,24,69,83})
            Check(StageDefense.Urgent(fumes,Intent.Cast(n,boss,"stun"),1) &&
                !StageDefense.Urgent(fumes,Intent.Cast(n,boss,"stun"),23),"prioritize one stun without clipping it");
        var spore=scene with {Enemies=[boss with {Cast=14752,Shape=2,Range=50,Left=2.9f}]};
        foreach (int n in new[]{16,49,107})
            Check(StageDefense.Urgent(spore,Intent.Cast(n,null,"counter"),1) &&
                !StageDefense.Urgent(spore,Intent.Cast(n,null,"counter"),16),"counter before the Roselets spawn");
        Check(!StageDefense.Urgent(spore,walk,33) && StageEngage.Clear(spore,[new(100,0,109)]),
            "Spore Sac is a spawn rather than a 50-yalm hazard");
        Console.WriteLine($"Cast and dodge checks passed {checks}");
    }
}
