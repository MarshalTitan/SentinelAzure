using System.Numerics;

namespace SentinelAzure;

// An Arena Gas Bomb's actual cast timer is the deadline. Damage restarts
// Fulmination, so a single-target attack on a straggler can save the act.
internal readonly record struct GasBomb(ulong Id,Vector2 Position,float Radius,uint Hp,
    float SecondsLeft,uint MaxHp,long LastHit,int Pulls,bool Bleeding=false,bool Breath=false)
{
    internal bool WorthBuffing=>MaxHp>0 && Hp*100L>MaxHp*40L;
}

internal readonly record struct BombShot(int Number,ulong Target=0,Vector2 Aim=default);

internal static class BombRules
{
    internal const uint Territory=796, Fulmination=14583, Channel=2502, Boost=1716;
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

    private static bool Inline(Vector2 origin,Vector2 direction,GasBomb b,float length,float halfWidth)
    {
        Vector2 offset=b.Position-origin;
        float along=Vector2.Dot(offset,direction);
        return along>=0 && along<=length &&
            Math.Abs(offset.X*direction.Y-offset.Y*direction.X)<=halfWidth+Math.Clamp(b.Radius,0,1.2f)*.5f;
    }

    // Select a line through an actual target, checking coverage independently
    // for every bomb. Range alone does not mean that Alpine Draft will connect.
    private static ulong LineTarget(Vector2 here,GasBomb[] bombs,GasBomb first,float length=20,float halfWidth=2)
    {
        int best=1;
        ulong aim=0;
        foreach (var target in bombs.OrderByDescending(x=>x.Id==first.Id))
        {
            if (!InReach(target,here,length) || Vector2.DistanceSquared(here,target.Position)<.04f) continue;
            var direction=Vector2.Normalize(target.Position-here);
            if (!Inline(here,direction,first,length,halfWidth)) continue;
            int count=bombs.Count(x=>Inline(here,direction,x,length,halfWidth));
            if (count>best) { aim=target.Id; best=count; }
        }
        return aim;
    }

    // Auric and Blue Academy both recommend Hydro Pull for this stage.
    // The bombs resist freeze/death. Keep wind and AoE cooldowns for clusters,
    // without the long action lock after Moon Flute.
    internal static BombShot Choose(int act,Vector2 here,GasBomb[] bombs,ISet<int> ready,int hpPercent,
        ISet<int>? equipped=null,bool boosted=false,uint mp=10000)
    {
        if (bombs.Length==0) return default;
        equipped??=ready;
        // Round-robin by observed damage when countdowns are equal.
        var order=bombs.OrderBy(x=>x.SecondsLeft).ThenBy(x=>x.LastHit).ThenByDescending(x=>x.Hp)
            .ThenBy(x=>x.Id).ToArray();
        var danger=order[0];
        bool grouped=bombs.Length>1;
        bool urgent=danger.SecondsLeft<=9f;
        bool All(float range) => bombs.All(b=>InReach(b,here,range));
        bool ranged=InReach(danger,here,25);
        bool Splash(float distance)=>bombs.Any(b=>b.Id!=danger.Id && InReach(b,danger.Position,distance));
        bool feather=ready.Contains(44) && Vector2.Distance(here,danger.Position)<=29.8f;
        bool shock=ready.Contains(47) && ranged;
        if (danger.SecondsLeft<2.8f)
        {
            if (feather) return new(44,danger.Id);
            if (shock) return new(47,danger.Id);
            if (ready.Contains(102) && InReach(danger,here,20)) return new(102);
            if (ready.Contains(79) && InReach(danger,here,15)) return new(79);
            if (ready.Contains(124) && InReach(danger,here,10)) return new(124);
            if (danger.SecondsLeft<1.6f && ready.Contains(24) && ranged) return new(24,danger.Id);
        }
        if (danger.SecondsLeft<2.8f && ready.Contains(63) && InReach(danger,here,25))
            return new(63,danger.Id);
        if (ready.Contains(97) && All(15) && (!All(10) || urgent)) return new(97);
        if (!urgent && hpPercent is >0 and <=40)
        {
            if (ready.Contains(58)) return new(58);
            if (ready.Contains(13)) return new(13);
        }
        bool direct=equipped.Contains(1) || equipped.Contains(63);
        if (!urgent && equipped.Contains(31) && (grouped || !direct))
        {
            // Don't break up a gather by spending an instant on the first bomb
            // while Sticky Tongue is recovering. Recover one distant straggler
            // if a strong area attack is available for the rest of the group.
            bool regather=ready.Overlaps([104,124,103,44]) && bombs.Count(b=>!InReach(b,here,6))==1;
            var pull=order.FirstOrDefault(b=>InReach(b,here,25) &&
                !InReach(b,here,equipped.Contains(97)?15:2) && !InReach(b,Center,2) &&
                (b.Pulls==0 || regather && b.Pulls<2 || !direct && b.Pulls<5));
            if (pull.Id!=0 && equipped.Overlaps([50,33,97,103,104,124,44,60,53]))
                return ready.Contains(31)?new(31,pull.Id):default;
        }
        if (!urgent && danger.WorthBuffing && danger.SecondsLeft>12)
        {
            if (grouped && All(6) && ready.Contains(43)) return new(43);
            if (ranged && ready.Contains(20)) return new(20,danger.Id);
        }
        if (grouped && All(10))
        {
            if (ready.Contains(104) && bombs.All(b=>!b.Bleeding)) return new(104);
            if (ready.Contains(124)) return new(124);
            if (ready.Contains(122)) return new(122);
        }
        if (feather && Splash(5)) return new(44,danger.Id);
        if (grouped && ready.Contains(102) && All(20)) return new(102);
        if (grouped && ready.Contains(79) && All(15)) return new(79);
        if (shock && Splash(3)) return new(47,danger.Id);
        if (!urgent && grouped && All(8))
        {
            Vector2 delta=bombs.Aggregate(Vector2.Zero,(sum,b)=>sum+b.Position-here);
            if (delta.LengthSquared()>.04f)
            {
                var aim=Vector2.Normalize(delta);
                if (bombs.All(x=>InCone(aim,x.Position-here)))
                {
                    if (act==2 && ready.Contains(103)) return new(103,0,aim);
                    if (ready.Contains(109) && bombs.All(b=>b.WorthBuffing && !b.Breath) && danger.SecondsLeft>14)
                        return ready.Contains(12) && !boosted?new(12):new(109,0,aim);
                }
            }
        }
        if (grouped && ready.Contains(50) && LineTarget(here,bombs,danger) is >0 and var line)
            return new(50,line);
        if (grouped && ready.Contains(118) && LineTarget(here,bombs,danger,25,2.5f) is >0 and var longLine)
            return new(118,longLine);
        if (ranged && ready.Contains(60) && (Splash(8) || mp<5000)) return new(60,danger.Id);
        if (ranged && ready.Contains(53) && Splash(6)) return new(53,danger.Id);
        if (ready.Contains(97) && InReach(danger,here,15)) return new(97);
        if (ready.Contains(33) && All(6) && (grouped || !direct)) return new(33);
        if (feather) return new(44,danger.Id);
        if (shock) return new(47,danger.Id);
        if (ranged)
        {
            if (!urgent && mp<1200 && ready.Contains(17)) return new(17,danger.Id);
            if (!urgent && danger.WorthBuffing && ready.Contains(100))
                return ready.Contains(12) && !boosted?new(12):new(100,danger.Id);
            if (ready.Contains(90)) return new(90,danger.Id);
            if (!urgent && danger.WorthBuffing && !danger.Bleeding && ready.Contains(9))
                return ready.Contains(12) && !boosted?new(12):new(9,danger.Id);
            if (!urgent && ready.Contains(50) && InReach(danger,here,20)) return new(50,danger.Id);
            if (ready.Contains(63)) return new(63,danger.Id);
            if (ready.Contains(50) && InReach(danger,here,20)) return new(50,danger.Id);
            if (ready.Contains(1)) return new(1,danger.Id);
            if (ready.Contains(31) && !InReach(danger,here,6)) return new(31,danger.Id);
        }
        return default;
    }

    internal static Vector2? CloseOnPack(Vector2 here,GasBomb[] bombs,bool hydro)
    {
        if (bombs.Length<2 || bombs.Any(b=>b.SecondsLeft<=9 || InReach(b,here,hydro?15:20)))
            return null;
        var pack=bombs.Aggregate(Vector2.Zero,(sum,b)=>sum+b.Position)/bombs.Length;
        if (Vector2.Distance(pack,Center)<=16 || bombs.Any(b=>Vector2.Distance(b.Position,pack)>=4))
            return null;
        var stop=pack-Vector2.Normalize(pack-Center)*(hydro?11:16);
        return Vector2.Distance(here,stop)>1?stop:null;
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

    internal static bool OwnsPath(List<Vector3>? route,IReadOnlyList<Vector3> live) =>
        route!=null && live.Count>0 && live.Count<=route.Count && live.SequenceEqual(route.TakeLast(live.Count));
}
