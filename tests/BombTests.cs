using System.Numerics;
using static SentinelAzure.BombRules;

namespace SentinelAzure;

internal static class BombTests
{
    internal static void Run()
    {
        int checks=0;
        void Check(bool ok,string reason)
        {
            if (!ok) throw new InvalidDataException("Stage 11 · "+reason);
            checks++;
        }
        var plans=Bombs.Spells(new());
        var full=new HashSet<int>(plans.Recommended);
        var sticky=new HashSet<int>{31,103,50,63,33,92};
        foreach (var set in new HashSet<int>[] {full,sticky,[97],[63],[1],[31,50],[31,33],[31],[103],[33,92],[]})
            Check(plans.Required.All(g=>g.Any(set.Contains))==Usable(set),"planner and combat agree on active spells");
        Check(Act(0x2718)==1 && Act(0x2719)==2 && Act(0x26FD)==0,"only the correct per-act bombs");
        Check(Deadline(true,Fulmination,23,20)==3 && Deadline(true,Fulmination,0,21)==2,"live timer and known fallback");
        Check(Deadline(true,14901,23,22)==24 && Deadline(false,Fulmination,23,22)==24,"exclude unrelated or canceled casts");
        Check(Deadline(true,Fulmination,23,24)==0,"late cast remains urgent");
        GasBomb Bomb(int id,Vector2 offset,float left=23,int pulls=0)=>
            new((ulong)id,Center+offset,1.2f,1400,left,1400,0,pulls);
        GasBomb[] wave=[Bomb(1,new(-14,0)),Bomb(2,new(14,0)),Bomb(3,new(0,-14)),Bomb(4,new(0,14))];
        GasBomb[] packed=wave.Select(b=>b with {Position=Vector2.Lerp(Center,b.Position,.08f),Pulls=1}).ToArray();
        var south=Center+new Vector2(0,4.5f);
        Check(Choose(1,Center,[],full,90)==default,"intermission sends nothing");
        Check(Choose(1,Center,wave[..2],full,90).Number==97,"Act 1 centered Hydro Pull");
        Check(Choose(2,Center,wave,full,90).Number==97,"Act 2 centered Hydro Pull");
        Check(Choose(2,Center,wave,sticky,90)==new BombShot(31,1),"Sticky Tongue opener");
        Check(Choose(2,Center,[packed[0],..wave[1..]],sticky,90)==new BombShot(31,2),"next untouched bomb");
        Check(Choose(2,Center,wave.Select(b=>b with {Pulls=1}).ToArray(),sticky,90).Number==50,
            "switch to ranged damage rather than loop on resisted pulls");
        Check(Choose(1,south,packed[..2],sticky,90).Number==50,"wind line clears the first pair");
        var channel=Choose(2,south,packed,sticky,90);
        Check(channel.Number==103 && Vector2.Dot(channel.Aim,-Vector2.UnitY)>.95f,"line up the Act 2 cone");
        Check(!InCone(-Vector2.UnitY,new(0,4)) && !InCone(Vector2.UnitY,new(0,12)),"no cone behind player or beyond range");
        Check(Choose(2,Center,packed,sticky,90).Number==50,"pick a wind line through adjacent targets instead of a misaligned cone");
        Check(Choose(2,Center,packed,new HashSet<int>{33,63},90).Number==33,"circle as fallback");
        Check(!full.Overlaps([92,67,39,21,8]),"avoid death, forced downtime and self-sacrifice");
        Check(Choose(2,Center,packed,full,90).Number==43,"debuff a cluster for damage");
        Check(Choose(2,Center,packed,new HashSet<int>{97,104,124,44},90).Number==104,"Nightbloom before direct damage");
        var bleeding=packed.Select(b=>b with {Bleeding=true}).ToArray();
        Check(Choose(2,Center,bleeding,new HashSet<int>{97,104,124},90).Number==124,"use Being Mortal without overriding ongoing bleed");
        Check(Choose(2,Center,packed,new HashSet<int>{44,63},90).Number==44,"ground-targeted wind on a pack");
        Check(Choose(2,Center,packed,new HashSet<int>{47,63},90).Number==47,"instant Shock Strike on a pack");
        Check(Choose(2,Center,wave,new HashSet<int>{102,63},90).Number==102,"Both Ends across the initial formation");
        GasBomb[] wall=[Bomb(1,new(23,-1)),Bomb(2,new(23,1))];
        Check(Choose(1,Center,wall,new HashSet<int>{118,50,63},90).Number==118,"long-range line through wall targets");
        Check(CloseOnPack(Center,wall,false) is {} wind && Choose(1,wind,wall,new HashSet<int>{50,63},90).Number==50,
            "reposition for another wind volley");
        Check(CloseOnPack(Center,wall,true) is {} pull && wall.All(b=>InReach(b,pull,15)),"return the pack to Hydro Pull range");
        Check(CloseOnPack(Center,[wall[0],wall[1] with {SecondsLeft=7}],true)==null,"no movement ahead of an urgent interrupt");
        Check(Choose(2,Center,packed,new HashSet<int>{60,53,63},90).Number==60,"Magic Hammer over a single-target filler");
        Check(Choose(2,Center,packed,new HashSet<int>{53,63},90).Number==53,"Electrogenesis against clusters");
        Check(Choose(2,Center,[wave[0]],new HashSet<int>{12,100,63},90).Number==12 &&
            Choose(2,Center,[wave[0]],new HashSet<int>{12,100,63},90,boosted:true).Number==100,"Bristle into Matra Magic");
        Check(Choose(2,Center,[wave[0]],new HashSet<int>{17,63},90,mp:800).Number==17,"recover MP");
        Check(Choose(2,Center,[wave[0] with {SecondsLeft=1}],new HashSet<int>{63,24},90).Number==24,"emergency instant reset");
        Check(Choose(2,Center,[wave[0] with {SecondsLeft=3}],new HashSet<int>{12,20,43,100,63},90).Number==63,
            "never buff while Fulmination is imminent");
        Check(Choose(2,Center,[..wave[..3],wave[3] with {SecondsLeft=5}],sticky,90)==new BombShot(63,4),
            "a straggler's Fulmination outranks another pull");
        Check(Choose(2,Center,[..wave[..3],wave[3] with {SecondsLeft=2}],full,90)==new BombShot(44,4),
            "choose fast damage before a lethal cast");
        Check(Choose(1,Center,[wave[0] with {LastHit=10},wave[1]],new HashSet<int>{1},90)==new BombShot(1,2),
            "equal timers rotate toward the longest untouched target");
        Check(Choose(1,Center,wave[..2],new HashSet<int>{1,58},25).Number==58,"heal with time to spare");
        Check(Choose(1,Center,[wave[0] with {SecondsLeft=5}],new HashSet<int>{1,58},25).Number==1,"interrupt before healing");
        Check(Choose(2,Center,[Bomb(1,new(24,0))],sticky,90)==new BombShot(63,1),"single distant survivor");
        Check(Choose(2,Center+new Vector2(-5,0),[Bomb(1,new(24,0))],sticky,90)==default,"out-of-range shot suppressed");

        var path=Route(new(100,2,121),Center,2);
        Check(path.SequenceEqual([new Vector3(100,2,100)]),"center line stays on the floor");
        var bypass=Route(new(116,1,116),Center,2);
        Check(bypass.Count==2 && bypass[^1]==new Vector3(100,1,100),"avoid diagonal Act 2 pillars");
        Check(Route(new(116,1,116),Center,1).Count==1,"no pillars in Act 1");
        Check(Route(new(110,1,110),Center,2).Count==0,"block a path through an obstacle");
        Check(Route(new(100,1,100),new(126,100),1).Count==0 &&
            Route(new(100,float.NaN,100),Center,1).Count==0,"reject invalid positions");
        Check(OwnsPath(bypass,bypass) && OwnsPath(bypass,[bypass[^1]]),"recognize progress on an owned path");
        Check(!OwnsPath(bypass,[]) && !OwnsPath(null,bypass) && !OwnsPath(bypass,[new(101,1,100),bypass[^1]]),
            "never stop another controller's movement");

        // Simulate repeated decisions against the two spawn layouts with
        // deliberately synthetic HP. Model no freezes and a full knockback
        // after damage. These are control-flow tests, not damage estimates.
        bool Clears(int act,HashSet<int> spells,bool interruptOnPull,HashSet<int>? used=null)
        {
            GasBomb[] enemies=act==1
                ? [Bomb(1,new(-10,-8)),Bomb(2,new(10,-8))]
                : [Bomb(1,new(-14,-6)),Bomb(2,new(6,-14)),Bomb(3,new(-6,14)),Bomb(4,new(14,6))];
            var ready=new HashSet<int>(spells);
            Vector2 position=Center;
            bool boosted=false;
            for (int turn=1;turn<=48;turn++)
            {
                if (enemies.Length==0) return true;
                if (enemies.Any(b=>!InReach(b,position,25))) position=Center;
                if (!spells.Contains(97) && enemies.Length>1 && enemies.All(x=>InReach(x,Center,2)))
                    position=south;
                var action=Choose(act,position,enemies,ready,100,spells,boosted);
                if (!ready.Contains(action.Number)) return false;
                used?.Add(action.Number);
                if (action.Number is 103 or 104 or 100 or 47 or 79 or 44 or 90 or 60 or 122 or 124 or 109 or 9 or 118)
                    ready.Remove(action.Number);
                if (action.Number is 102 or 104) ready.ExceptWith([102,104]);
                if (action.Number is 20 or 43) ready.ExceptWith([20,43]);
                boosted=action.Number==12;
                float cost=action.Number==103?5:2.7f;
                if (enemies.Any(b=>b.SecondsLeft<=cost)) return false;
                for (int j=0;j<enemies.Length;j++)
                {
                    var old=enemies[j];
                    var next=old with {SecondsLeft=old.SecondsLeft-cost};
                    if (action.Number==31 && action.Target==old.Id)
                        next=next with
                        {
                            Position=Vector2.Lerp(Center,old.Position,.06f),Pulls=old.Pulls+1,
                            SecondsLeft=interruptOnPull?23:next.SecondsLeft
                        };
                    else if (action.Number is not (31 or 12 or 20 or 43) &&
                        (action.Target==0 || action.Target==old.Id ||
                        action.Number is 50 or 44 or 53 or 60 && enemies.All(b=>Vector2.Distance(b.Position,old.Position)<6)))
                        next=next with
                        {
                            Hp=old.Hp-350,LastHit=turn,SecondsLeft=23,
                            Position=action.Number==97?Vector2.Lerp(Center,old.Position,.05f):
                                Center+Vector2.Normalize(old.Position-Center)*24
                        };
                    enemies[j]=next;
                }
                enemies=enemies.Where(b=>b.Hp>0).ToArray();
            }
            return false;
        }
        foreach (int n in new[]{1,2})
        {
            var actual=new HashSet<int>{1,31,103,50,24,29,57,73,58,77,13,63,108,7,55,11,33,53,60,17,59,28,30,15};
            var used=new HashSet<int>();
            Check(Clears(n,actual,true,used),"tester spell set clears without Hydro Pull");
            Check(used.Contains(31) && used.Contains(n==2?103:50) && used.Count>=3,"tester set uses a burst and filler");
            used.Clear();
            Check(Clears(n,full,true,used),"Hydro Pull with burst damage");
            Check(used.IsSupersetOf([97,43,104]),"Hydro Pull into debuff and area damage");
            Check(Clears(n,[97],true),"Hydro Pull alone remains a viable fallback");
            Check(Clears(n,sticky,true),"gather, burst and finish scattered survivors");
            Check(Clears(n,sticky,false),"handle pulls that do not reset Fulmination");
            Check(Clears(n,[1],false),"cycle every living bomb with the starter spell");
        }
        Console.WriteLine($"Stage 11 checks passed {checks}");
    }
}
