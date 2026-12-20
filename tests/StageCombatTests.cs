using System.Numerics;
using static SentinelAzure.StageCombatRules;

namespace SentinelAzure;

internal static class StageCombatTests
{
    internal static void Run()
    {
        int checks=0;
        void Check(bool ok,string label)
        {
            if (!ok) throw new InvalidDataException("Arena control · "+label);
            checks++;
        }
        // Primary enemies only. Secondary actors, overlap and intermissions
        // are checked separately so the entire roster need not be on screen.
        uint[][] primary=
        [
            [0x25BE],[0x25C0,0x25C1],[0x25D4],[0x25C8,0x25D5],[0x25CC],[0x25CD,0x26FF],
            [0x2703,0x2705,0x2706],[0x2708,0x270B],[0x242D],[0x2717],[0x2718,0x2719],[0x271A,0x271B],
            [0x26F5,0x26F8],[0x271D,0x271E],[0x26F9],[0x26F2,0x26F4],[0x2720,0x2721],[0x2724,0x2725],
            [0x2727,0x2728],[0x272A,0x272B,0x272C],[0x272F,0x2730],[0x26FC,0x26FE],[0x2732],
            [0x2735,0x2736,0x2739],[0x2678,0x267F,0x2680],[0x2C84,0x2C58],[0x2CF8],
            [0x2CD2],[0x2C5B,0x2C5D],[0x2C67,0x2C6A,0x2C6C],[0x30F5,0x30F7],[0x3FA5,0x3FA7]
        ];
        Check(primary.Length==32 && primary.Sum(group=>group.Length)==60,"all stages and acts represented");
        for (int stage=1;stage<=primary.Length;stage++)
        {
            var known=primary[stage-1];
            for (int i=0;i<known.Length;i++)
            {
                Check(Identify(stage,0,[0x233C,known[i]])==i+1,"join in progress");
                Check(Identify(stage,i,[known[i]])==i+1,"act transition");
                Check(Identify(stage,i+1,[])==0,"empty wave is not a clear");
                if (i!=0 && stage!=22) Check(Identify(stage,i+1,[known[i-1]])==0,"no backward transition");
            }
        }
        Check(Identify(0,0,[0x25BE])==0 && Identify(33,0,[0x2718])==0,"reject unknown stage");
        Check(Identify(30,0,[0x30F7])==0 && Identify(31,0,[0x233C])==0,"ignore unrelated actors");
        Check(Identify(22,1,[0x26FC,0x26FE])==2 && Identify(22,2,[0x26FC])==2,"returning grey grenades");
        Check(Identify(18,0,[0x2726])==0 && Identify(30,0,[0x2CC6,0x2C68])==0,"shared objects do not prove a wave");
        Check(Identify(30,0,[0x2C6E])==3 && Identify(32,0,[0x3FA9])==2,"recognize late adds");
        Check(Hazard(2009594) && Hazard(2009275) && Hazard(2002331) && Hazard(2004612) && !Hazard(0),"event hazards");
        Check(Percent(998,1000)==99 && Percent(1000,1000)==100,"Doom requires truly full health");
        Check(Percent(0,0)==0 && Percent(1,1000)==1 && Percent(uint.MaxValue,uint.MaxValue)==100,"HP bounds");
        var battle=new Battle { Stage=31,Act=1 };
        Check(!MustHold(battle) && !Cancel(battle,Play.Wait),"ordinary GCD wait");
        Check(Cancel(battle,Play.Face),"gaze requires stopping casts");
        Check(MustHold(battle with {Status=new(){{960,2}}}),"Pyretic stops all actions");
        Check(MustHold(battle with {Enemies=[new(){Cast=23097}]}),"Mimic cast");
        Check(MustHold(battle with {Enemies=[new(){Status=new(){{2450,4}}}]}),"Mimic status");
        Check(Cancel(battle with {Enemies=[new(){Cast=14762}]},Play.Wait),"reflect transition");
        Check(Cancel(battle with {Enemies=[new(){Cast=23117,Left=1}]},Play.Wait),"incoming Pyretic");
        Check(!Cancel(battle with {Enemies=[new(){Cast=23117,Left=4}]},Play.Wait),"early Pyretic cast");
        Check(SmallArena(20,3) && !SmallArena(20,1) && SmallArena(32,1),"act-specific radius");
        Check(InRange(new(100,100),new(116,100),15,1) && !InRange(new(100,100),new(116,100),15),"ground vs enemy range");
        Check(!InArena(new(float.NaN,100)) && !InRange(Vector2.Zero,Vector2.One,0),"invalid coordinates");
        Check(TargetMode(true,true,false,true,true)==Aim.Ground &&
            TargetMode(true,false,true,false,true)==Aim.Ground,"Bomb Toss and Loom need ground dispatch");
        Check(TargetMode(true,true,false,false,false)==Aim.Invalid,"no ground spell without a location");
        Check(TargetMode(false,true,false,true,true)==Aim.Enemy &&
            TargetMode(false,true,false,false,true)==Aim.Invalid,"hostile spells need a verified actor");
        Check(TargetMode(false,false,true,false,true)==Aim.Self &&
            TargetMode(false,false,true,false,false)==Aim.Self,"self cones and circles");
        var from=new Vector3(100,2,114);
        var direct=StageFloor.Path(7,3,from,new(100,89));
        Check(direct.SequenceEqual([new Vector3(100,2,89)]),"open central corridor");
        Check(StageFloor.Path(14,2,from,new(100,89)).Count>1,"avoid central diamond");
        Check(StageFloor.Path(14,1,new(90,2,99),new(90,90)).Count>1,"avoid corner walls");
        Check(StageFloor.Path(7,2,new(116,2,116),new(100,100)).Count>1,"avoid four pillars");
        Check(StageFloor.Path(14,2,from,new(100,100)).Count==0,"blocked destination");
        Check(StageFloor.Path(31,1,from,new(200,100)).Count==0,"reject out-of-arena destination");
        List<Vector3> route=[from,new(100,2,100)];
        Check(Owns(route,route) && Owns(route,[route[^1]]),"route progress");
        Check(!Owns(route,[new(101,2,114),route[^1]]) && !Owns(null,route) && !Owns(route,[]),"foreign movement");
        Console.WriteLine($"Arena control checks passed {checks}");
    }
}
