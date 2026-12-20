using System.Numerics;
namespace SentinelAzure;

internal static class BurstTests
{
    internal static void Run()
    {
        int passed=0;
        void Check(bool ok,string message)
        {
            if (!ok) throw new InvalidDataException(message);
            passed++;
        }
        var enemy=new Foe { Id=42,Pos=new(101,104),CurrentHp=50000,MaxHp=50000 };
        var b=new Battle { Act=1,Stage=10,Enemies=[enemy],InCombat=true,Now=120000,Elapsed=20000 };
        var filler=Intent.Cast(63,enemy,"Wind");
        Intent Run(params int[] spells)=>Burst.Choose(b with { Ready=[..spells],Equipped=[..spells] },filler);
        Check(Run(63,20,12,47,121).Spell==20,"start with vulnerability");
        Check(Run(63,12,47,121).Spell==47,"instant damage window");
        Check(Run(63,12,121).Spell==12,"boost long effect");
        b.Status.Add(1716,5);
        Check(Run(63,12,121,9).Spell==121,"Mortal Flame before bleed");
        b.LastUse[121]=115000;
        Check(Run(63,12,121,109).Spell==109,"no second Mortal Flame");
        b.LastUse[109]=115000;
        Check(Run(63,12,121,109,100).Spell==100,"Matra Magic");
        b.Status.Clear();
        Check(Run(63,109,9).Spell==9,"Song of Torment");
        b.LastUse[104]=110000;
        Check(Run(63,109,9,90).Spell==90,"avoid overwriting Nightbloom");
        Check(Run(63,109,9,60).Spell==60,"hammer");
        Check(Run(63).Spell==63,"starter fallback");
        var hydnora=enemy with {BaseId=0x271B,Pos=new(100,112),Radius=6.96f};
        var roselet=enemy with {BaseId=0x271C,Id=91};
        var plants=b with {Stage=12,Act=2,Enemies=[hydnora,roselet],Status=new(){{1720,8}},LastUse=[]};
        Intent Plants(params int[] spells)
        {
            var fight=plants with {Ready=[..spells],Equipped=[1,..spells]};
            return Burst.Choose(fight,Tactics.Decide(fight));
        }
        Check(Plants(1,20,47,104).Spell==20,"open on Hydnora with Off-guard");
        Check(Plants(47,104).Spell==104,"use Nightbloom on the global cooldown");
        Check(Plants(47,45).Spell==47 && Plants(45).Spell==45,"use instant primal abilities");
        Check(Plants(1,12,121,109).Spell==12,"Bristle before damage over time");
        plants.Status.Add(1716,5);
        Check(Plants(1,12,121,109).Spell==121,"Mortal Flame");
        plants.LastUse[121]=115000;
        Check(Plants(1,12,121,109,100).Spell==109,"Breath of Magic");
        plants.LastUse[109]=115000;
        Check(Plants(1,12,121,109,100).Spell==100,"Matra Magic after long effects");
        Check(Plants(1,97).Spell==97,"water attack on Hydnora");
        Check(Plants(1).Spell==1,"water filler when burst is unavailable");
        plants=plants with {Act=1,Enemies=[roselet with { BaseId=0x271A }]};
        Check(Plants(1,20,104,47,12,121).Spell==1,"save major cooldowns for Hydnora");
        Check(Burst.Choose(b with {Stage=20,Act=3,Ready=[63,104,44,47]},filler)==filler,"protect tentacles");
        Check(Burst.Choose(b with {Stage=16,Ready=[63,47,60],
            Enemies=[enemy,enemy with {Id=99,Status=new(){{3,20}}}]},filler)==filler,"protect sleeping ogre");
        var gap=b with {Ready=[44],Equipped=[1,44]};
        var queued=Tactics.Decide(gap);
        Check(queued.Kind==Play.Wait && Burst.Choose(gap,queued) is { Spell:44,Point:not null },"weave on a recast");
        Check(Burst.Choose(gap,Intent.Wait("Intermission")).Kind==Play.Wait,"no target on an act break");
        var crisis=b with {Ready=[24,63,100,121,47],Enemies=[enemy with {Cast=14724,Left=2,Interruptible=true}]};
        Check(Burst.Choose(crisis,Tactics.Decide(crisis)).Spell==24,"Sardine outranks burst");
        Check(Burst.Choose(crisis,Intent.Cast(58,null,"Heal")).Spell==58,"heal preserved");
        Check(Burst.Choose(crisis,Intent.Face(new(92,92),"Gaze")).Kind==Play.Face,"gaze preserved");
        Check(Burst.Choose(crisis,Intent.Cast(29,null,"Shield")).Spell==29,"shield preserved");
        foreach (int stage in new[]{5,6,7,8,11,14,18,19,22,27,29})
            Check(Burst.Choose(b with { Stage=stage,Ready=[20,47] },filler)==filler,"special rules "+stage);
        var mirror=b with {Stage=25,Ready=[20,47,12,100,64,81], Enemies=[enemy with {Pos=new(102,100),Status=new(){{556,3}}}]};
        Check(Burst.Choose(mirror,filler)==filler,"no magic burst into reflect");
        Check(Burst.Choose(mirror,Intent.Cast(55,enemy,"Physical")).Spell==64,"Whistle");
        mirror.Status[880]=3;
        Check(Burst.Choose(mirror,Intent.Cast(55,enemy,"Physical")).Spell==81,"Trident");
        mirror.Status.Clear();
        var hazard=enemy with {Cast=1,Left=2.2f,Shape=2,CastPos=b.Pos,Range=4};
        var heavy=b with {Enemies=[hazard],Ready=[7],Status=new(){{14,5}}};
        var walk=Intent.Move(new(108,100),"Evade");
        Check(Burst.Choose(heavy,walk) is { Spell:7 } leap && leap.Point==walk.Point,"Heavy escape");
        Check(Burst.Choose(heavy with {Status=new(){{13,4}}},walk).Spell==7,"Bind escape");
        Check(Burst.Choose(heavy with {Status=[]},walk)==walk,"normal walking");
        Check(Burst.Choose(heavy,Intent.Move(new(116,100),"too far")).Kind==Play.Move,"no clipped jump");
        Check(Burst.Choose(heavy with {Enemies=[hazard,hazard with {CastPos=walk.Point}]},walk)==walk,"unsafe second telegraph");
        Check(Burst.Choose(heavy with {Stage=14},walk)==walk,"dedicated wall route");
        var p=Program.Sample();
        p.Learned=[..p.LiveSpells.Select(x=>x.Number)];
        foreach(var n in new[]{3,8,10,12,13,15,20,21,24,26,28,29,31,32})
        {
            var set=Objectives.Build(p,new(),LoadoutMode.Carnivale,n);
            Check(set.Ready && set.Numbers.Contains(24),"Sardine available on stage "+n);
            if (n==12)
                Check(new[]{1,16,19,29,45,47,58,97,100,104,109,121,124}.All(set.Numbers.Contains) &&
                    !set.Numbers.Contains(33),"equip Stage 12 shields, stuns and burst before filler");
        }
        Console.WriteLine($"PASS {passed} damage, interrupt and movement checks");
    }
}
