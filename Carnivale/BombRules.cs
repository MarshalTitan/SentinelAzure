using System.Numerics;

namespace SentinelAzure;

// An Arena Gas Bomb's actual cast timer is the deadline. Damage restarts
// Fulmination, so a single-target attack on a straggler can save the act.
internal readonly record struct GasBomb(ulong Id,Vector2 Position,float Radius,uint Hp,
    float SecondsLeft,float Frozen,long LastHit,int Pulls);

internal readonly record struct BombShot(int Number,ulong Target=0,Vector2 Aim=default);

internal static class BombRules
{
    internal const uint Territory=796, Fulmination=14583, Freeze=1731, Channel=2502;
    internal const uint Flurry=23288, Finish=23289;
    internal static readonly Vector2 Center=new(100,100);

    // IDs, arena and the four diamond-shaped pillars from BossMod's
    // Global/MaskedCarnivale/Stage11SomeLikeItExcruciatinglyHot and ObstacleLayouts.
    internal static int Act(uint baseId) => baseId switch {0x2718=>1,0x2719=>2,_=>0};

    internal static float Deadline(bool casting,uint action,float total,float elapsed)
    {
        if (!casting || action!=Fulmination) return 24;
        return Math.Max(0,(total>0?total:23)-elapsed);
    }

    internal static bool Usable(ISet<int> book) => book.Contains(97) || book.Contains(63) ||
        book.Contains(1) || book.Contains(31) && (book.Contains(50) || book.Contains(33));

    internal static bool InReach(GasBomb bomb,Vector2 origin,float range) =>
        Vector2.Distance(origin,bomb.Position)<=range+Math.Clamp(bomb.Radius,0,1.5f)-.1f;

    internal static bool InCone(Vector2 direction,Vector2 delta) =>
        delta.LengthSquared()<=8*8 && Vector2.Dot(delta,direction)>.75f*delta.Length();

    private static bool Inline(Vector2 origin,Vector2 direction,GasBomb b)
    {
        Vector2 offset=b.Position-origin;
        float along=Vector2.Dot(offset,direction);
        return along is >=0 and <=20 &&
            Math.Abs(offset.X*direction.Y-offset.Y*direction.X)<=2+Math.Clamp(b.Radius,0,1.2f)*.5f;
    }

    // Select a line through an actual target, checking coverage independently
    // for every bomb. Range alone does not mean that Alpine Draft will connect.
    private static ulong LineTarget(Vector2 here,GasBomb[] bombs,GasBomb first)
    {
        foreach (var target in bombs.OrderByDescending(x=>x.Id==first.Id))
        {
            if (!InReach(target,here,20) || Vector2.DistanceSquared(here,target.Position)<.04f) continue;
            var direction=Vector2.Normalize(target.Position-here);
            if (bombs.All(x=>Inline(here,direction,x))) return target.Id;
        }
        return 0;
    }

    internal static BombShot Choose(int act,Vector2 here,GasBomb[] bombs,ISet<int> ready,int hpPercent)
    {
        if (bombs.Length==0) return default;
        // Round-robin by observed damage when countdowns are equal.
        var order=bombs.OrderBy(x=>x.SecondsLeft).ThenBy(x=>x.LastHit).ThenByDescending(x=>x.Hp)
            .ThenBy(x=>x.Id).ToArray();
        var danger=order[0];
        bool grouped=bombs.Length>1;
        bool urgent=danger.SecondsLeft<=9f;
        bool All(float range) => bombs.All(b=>InReach(b,here,range));
        if (danger.SecondsLeft<2.8f && ready.Contains(63) && InReach(danger,here,25))
            return new(63,danger.Id);
        if (ready.Contains(97) && All(15)) return new(97);
        if (!urgent && hpPercent is >0 and <=40)
        {
            if (ready.Contains(58)) return new(58);
            if (ready.Contains(13)) return new(13);
        }
        // An enemy must actually have Deep Freeze, and the effect must last
        // through the spell. An attempted Ram's Voice never suffices.
        if (grouped && ready.Contains(92) && All(6) && bombs.All(b=>b.Frozen>3f)) return new(92);
        bool direct=ready.Contains(1) || ready.Contains(63);
        if (!urgent && ready.Contains(31) && (grouped || !direct))
        {
            // Gather once, then use wind spells on scattered survivors. Repeated
            // pulls are only necessary for a set without a 25-yalm damage spell.
            var pull=order.FirstOrDefault(b=>InReach(b,here,25) &&
                !InReach(b,here,ready.Contains(97)?15:2) && !InReach(b,Center,2) &&
                (b.Pulls==0 || !direct && b.Pulls<5));
            if (pull.Id!=0 && (ready.Contains(50) || ready.Contains(33) || ready.Contains(97) || ready.Contains(103)))
                return new(31,pull.Id);
        }
        if (!urgent && act==2 && grouped && ready.Contains(103) && All(8))
        {
            Vector2 delta=bombs.Aggregate(Vector2.Zero,(sum,b)=>sum+b.Position-here);
            if (delta.LengthSquared()>.04f)
            {
                var aim=Vector2.Normalize(delta);
                if (bombs.All(x=>InCone(aim,x.Position-here))) return new(103,0,aim);
            }
        }
        if (grouped && ready.Contains(50) && LineTarget(here,bombs,danger) is >0 and var line)
            return new(50,line);
        if (ready.Contains(33) && All(6) && (grouped || !direct)) return new(33);
        if (ready.Contains(97) && InReach(danger,here,15)) return new(97);
        if (InReach(danger,here,25))
        {
            if (ready.Contains(63)) return new(63,danger.Id);
            if (ready.Contains(50) && InReach(danger,here,20)) return new(50,danger.Id);
            if (ready.Contains(1)) return new(1,danger.Id);
            if (ready.Contains(31) && !InReach(danger,here,6)) return new(31,danger.Id);
        }
        return default;
    }

    internal static bool InArena(Vector2 p) => Vector2.DistanceSquared(p,Center)<=25.5f*25.5f;

    private static bool Clear(Vector2 from,Vector2 to,int act)
    {
        if (!InArena(from) || !InArena(to)) return false;
        if (act==1) return true;
        if (act!=2) return false;
        var line=to-from;
        // The pillars extend 3 yalms from (90/110, 90/110). Reserve one
        // extra yalm for the player and waypoint tolerance.
        for (int x=90;x<=110;x+=20)
        for (int z=90;z<=110;z+=20)
        {
            Vector2 pillar=new(x,z);
            float t=Math.Clamp(Vector2.Dot(pillar-from,line)/Math.Max(.0001f,line.LengthSquared()),0,1);
            if (Vector2.DistanceSquared(pillar,from+t*line)<16f) return false;
        }
        return true;
    }

    internal static List<Vector3> Route(Vector3 player,Vector2 goal,int act)
    {
        Vector2 start=new(player.X,player.Z);
        if (!float.IsFinite(player.Y) || !InArena(start) || !InArena(goal)) return [];
        Vector3 End(Vector2 v)=>new(v.X,player.Y,v.Y);
        if (Clear(start,goal,act)) return [End(goal)];
        foreach (var corner in new Vector2[]{new(start.X,goal.Y),new(goal.X,start.Y)})
            if (Clear(start,corner,act) && Clear(corner,goal,act)) return [End(corner),End(goal)];
        return [];
    }

    internal static bool OwnsPath(List<Vector3>? route,List<Vector3> live) =>
        route!=null && live.Count>0 && live.Count<=route.Count && live.SequenceEqual(route.TakeLast(live.Count));
}
