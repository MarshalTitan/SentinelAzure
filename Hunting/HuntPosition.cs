using System.Numerics;

namespace SentinelAzure;

internal enum Stance { Hold, Retreat, Melee, Finish }

internal static class HuntPosition
{
    internal const uint TailScrew=11413, Sardine=11423, OffGuard=11411;

    // Start and stop bands differ so that small movements of either actor
    // cannot cause a succession of reversals near a single threshold.
    internal static Stance Need(int number,bool confirmed,bool engaged,float gap,Stance prior)
    {
        if (confirmed)
            return engaged && !HuntRules.SelfSacrifice(number) && gap>(prior==Stance.Finish?20:24.5f)
                ? Stance.Finish : Stance.Hold;
        if (HuntRules.AtRange(number) && gap<(prior==Stance.Retreat?12:8)) return Stance.Retreat;
        if (engaged && number is 32 or 57 or 62 && gap>(prior==Stance.Melee?2.4f:3)) return Stance.Melee;
        return Stance.Hold;
    }

    internal static Vector3 Goal(Vector3 here,Vector3 mob,float radii,Stance stance)
    {
        var dir=here-mob;
        dir.Y=0;
        float range=stance switch {Stance.Retreat=>15, Stance.Melee=>1.6f, _=>18};
        return mob+(dir.LengthSquared()<.001f?Vector3.UnitX:Vector3.Normalize(dir))*(range+radii);
    }

    internal static bool Clear(Vector3 a,Vector3 b,Vector3 obstacle,float radius)
    {
        var edge=b-a;
        float t=Math.Clamp(Vector3.Dot(obstacle-a,edge)/Math.Max(.001f,edge.LengthSquared()),0,1);
        return Vector3.DistanceSquared(obstacle,a+t*edge)>radius*radius;
    }

    internal static bool ShortPath(Vector3 here,Vector3 goal,IReadOnlyList<Vector3> path)
    {
        if (path.Count is 0 or >48 || !(Vector3.Distance(path[^1],goal)<=1.5f)) return false;
        float length=0;
        var prev=here;
        foreach (var p in path)
        {
            if (MathF.Abs(p.Y-here.Y)>3f) return false;
            length+=Vector3.Distance(prev,p);
            prev=p;
        }
        return length<=Math.Min(27,Vector3.Distance(here,goal)+4);
    }

    internal static bool Owned(Vector3[]? sent,IReadOnlyList<Vector3> remaining) =>
        sent==null || remaining.Count>0 && remaining.Count<=sent.Length &&
        remaining.SequenceEqual(sent.TakeLast(remaining.Count));

    // Missile and Tail Screw reduce current health without a conventional hit.
    // Never chip an enemy to a percentage threshold with repeated interrupts.
    internal static uint Weaken(int number,uint hp,uint max,int shots,int relativeLevel,
        bool missile,bool tail,bool sardine)
    {
        if (hp<=9 || max<hp || relativeLevel<0 || shots>=8) return 0;
        int threshold=HuntRules.Threshold(number);
        if (number==108 ? hp!=max : threshold==0 || hp*100L<max*threshold) return 0;
        if (missile) return HuntRules.Missile;
        if (number==108 && shots==0 && relativeLevel<=3 && max>=10000 && sardine) return Sardine;
        return tail ? TailScrew : 0;
    }

    internal static uint Pull(uint basic,bool offGuard,int number) =>
        offGuard && (basic==0 || basic==HuntRules.Missile || HuntRules.AtRange(number))
            ? OffGuard : basic;
}
