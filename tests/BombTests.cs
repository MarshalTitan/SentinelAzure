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
            new((ulong)id,Center+offset,1.2f,1400,left,0,0,pulls);
        GasBomb[] wave=[Bomb(1,new(-14,0)),Bomb(2,new(14,0)),Bomb(3,new(0,-14)),Bomb(4,new(0,14))];
        GasBomb[] packed=wave.Select(b=>b with {Position=Vector2.Lerp(Center,b.Position,.08f),Pulls=1}).ToArray();
        var south=Center+new Vector2(0,4.5f);
        Check(Choose(1,Center,[],full,90)==default,"intermission sends nothing");
        Check(Choose(1,Center,wave[..2],full,90).Number==97,"Act 1 centered Hydro Pull");
        Check(Choose(2,Center,wave,full,90).Number==97,"Act 2 centered Hydro Pull");
        Check(Choose(2,Center,wave,sticky,90)==new BombShot(31,1),"Sticky Tongue opener");
        Check(Choose(2,Center,[packed[0],..wave[1..]],sticky,90)==new BombShot(31,2),"next untouched bomb");
        Check(Choose(2,Center,wave.Select(b=>b with {Pulls=1}).ToArray(),sticky,90).Number==63,
            "switch to ranged damage rather than loop on resisted pulls");
        Check(Choose(1,south,packed[..2],sticky,90).Number==50,"wind line clears the first pair");
        var channel=Choose(2,south,packed,sticky,90);
        Check(channel.Number==103 && Vector2.Dot(channel.Aim,-Vector2.UnitY)>.95f,"line up the Act 2 cone");
        Check(!InCone(-Vector2.UnitY,new(0,4)) && !InCone(Vector2.UnitY,new(0,12)),"no cone behind player or beyond range");
        Check(Choose(2,Center,packed,sticky,90).Number==33,"surrounded player uses a circle instead of a cone");
        var frozen=packed.Select(b=>b with {Frozen=6f}).ToArray();
        Check(Choose(2,Center,frozen,sticky,90).Number==92,"confirmed freeze permits Ultravibration");
        Check(Choose(2,Center,[packed[0],..frozen[1..]],sticky,90).Number!=92,"one resisted freeze blocks Ultravibration");
        Check(Choose(2,Center,[frozen[0] with {Frozen=2},..frozen[1..]],sticky,90).Number!=92,"freeze will expire too early");
        Check(Choose(2,Center,[..wave[..3],wave[3] with {SecondsLeft=5}],sticky,90)==new BombShot(63,4),
            "a straggler's Fulmination outranks another pull");
        Check(Choose(2,Center,[..wave[..3],wave[3] with {SecondsLeft=2}],full,90)==new BombShot(63,4),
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
        bool Clears(int act,HashSet<int> spells,bool interruptOnPull)
        {
            GasBomb[] enemies=act==1
                ? [Bomb(1,new(-10,-8)),Bomb(2,new(10,-8))]
                : [Bomb(1,new(-14,-6)),Bomb(2,new(6,-14)),Bomb(3,new(-6,14)),Bomb(4,new(14,6))];
            var ready=new HashSet<int>(spells);
            Vector2 position=Center;
            for (int turn=1;turn<=48;turn++)
            {
                if (enemies.Length==0) return true;
                if (enemies.Any(b=>!InReach(b,position,25))) position=Center;
                if (!spells.Contains(97) && enemies.Length>1 && enemies.All(x=>InReach(x,Center,2)))
                    position=south;
                var action=Choose(act,position,enemies,ready,100);
                if (!ready.Contains(action.Number)) return false;
                if (action.Number==103) ready.Remove(103);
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
                    else if (action.Number!=31 && (action.Target==0 || action.Target==old.Id || action.Number==50))
                        next=next with
                        {
                            Hp=old.Hp-350,LastHit=turn,SecondsLeft=23,
                            Position=action.Number==97?Center:Center+Vector2.Normalize(old.Position-Center)*24
                        };
                    enemies[j]=next;
                }
                enemies=enemies.Where(b=>b.Hp>0).ToArray();
            }
            return false;
        }
        foreach (int n in new[]{1,2})
        {
            Check(Clears(n,full,true),"repeat Hydro Pull to finish an entire wave");
            Check(Clears(n,sticky,true),"gather, burst and finish scattered survivors");
            Check(Clears(n,sticky,false),"handle pulls that do not reset Fulmination");
            Check(Clears(n,[1],false),"cycle every living bomb with the starter spell");
        }
        Console.WriteLine($"Stage 11 checks passed {checks}");
    }
}
