using System.Numerics;

namespace SentinelAzure;

internal static class StageCombatRules
{
    // Each list identifies one act by its live BNpcBase IDs. Briefing selection
    // and localized names cannot distinguish Siegfried, Gogo or Goldor's acts.
    // Sources: BossMod and BossModReborn Global/MaskedCarnivale encounter OIDs.
    // Shared helpers, kegs and boulders cannot establish an act by themselves.
    private static readonly uint[][][] Waves =
    [
        [],
        [[0x25BE,0x25BD]],
        [[0x25C0,0x25C2,0x25C4],[0x25C1,0x25C5,0x25C3]],
        [[0x25D4]],
        [[0x25C8,0x25D2],[0x25D5,0x25D6]],
        [[0x25CC]],
        [[0x25CD,0x2700],[0x26FF,0x25CE,0x2701]],
        [[0x2703,0x2702],[0x2705,0x2704],[0x2706,0x2707]],
        [[0x2708,0x2709,0x270A],[0x270B,0x270C,0x270D]],
        [[0x242D,0x2711,0x2712,0x2713,0x2714,0x2715,0x2716]],
        [[0x2717]],
        [[0x2718],[0x2719]],
        [[0x271A],[0x271B,0x271C]],
        [[0x26F5,0x26F6],[0x26F8,0x26F7]],
        [[0x271D],[0x271E]],
        [[0x26F9,0x26FA,0x26FB]],
        [[0x26F2],[0x26F4,0x26F3]],
        [[0x2720,0x271F],[0x2721,0x2722,0x2723]],
        [[0x2724],[0x2725]],
        [[0x2727],[0x2728,0x2779]],
        [[0x272A],[0x272B],[0x272C,0x272D,0x272E]],
        [[0x272F],[0x2730,0x2731]],
        [[0x26FC],[0x26FE,0x26FD]],
        [[0x2732,0x2733]],
        [[0x2735,0x2734],[0x2736,0x2737,0x2738],[0x2739,0x273A,0x273B]],
        [[0x2678],[0x267F,0x2682],[0x2680,0x2681]],
        [[0x2C84],[0x2C58,0x2C59]],
        [[0x2CF8,0x2CF9,0x2CEC]],
        [[0x2CD2,0x2CD3,0x2CD4,0x2CD5,0x2CD6,0x2CD7]],
        [[0x2C5B,0x2C5C],[0x2C5D,0x2C60,0x2C5F,0x2C5E]],
        [[0x2C67],[0x2C6A],[0x2C6C,0x2C6E,0x2C6D,0x2C6F]],
        [[0x30F5,0x30F6],[0x30F7,0x30F9]],
        [[0x3FA5,0x3FAB,0x3FA6],[0x3FA7,0x3FAC,0x3FA9,0x3FA8,0x3FAA]]
    ];

    internal static int Identify(int stage,int previous,IEnumerable<uint> ids)
    {
        if (stage<=0 || stage>=Waves.Length) return 0;
        int found=0;
        foreach (uint id in ids)
        {
            var phases=Waves[stage];
            int index=Array.FindIndex(phases,set=>set.Contains(id))+1;
            // Grey grenades return alongside Typhon in Act 2.
            if (index==1 && stage==22 && previous==2) index=2;
            found=Math.Max(index,found);
        }
        return found<previous?0:found;
    }

    internal static bool SmallArena(int stage,int act) => (stage,act) is
        (5,_) or (9,_) or (13,2) or (15,_) or (16,2) or (17,_) or (19,_) or
        (20,2 or 3) or (21,2) or (22,2) or (23,_) or (24,3) or (25,3) or (26,2) or (>=28 and <=32,_);

    internal static int Percent(uint hp,uint max) =>
        max==0 || hp==0?0:hp>=max?100:(int)Math.Clamp(hp*100L/max,1,99);

    internal static bool Hazard(uint id) =>
        id is 0x1E8FEA or 0x1E9C9D or 0x1E8D9B or 0x1EA9F9 or 0x1E972A or 0x1EA8BB or 0x1EA9FA or 0x1E9684;

    internal static bool MustHold(Battle b) =>
        b.Has(960) || b.Stage==31 && b.Enemies.Any(x=>x.Casting(23097) || x.Has(2450));

    internal static bool Cancel(Battle b,Play play) =>
        play==Play.Face || MustHold(b) || play==Play.Wait &&
            b.Enemies.Any(x=>x.Casting(14762,14768) || x.Casting(18691,23117) && x.Left<1.5f);

    internal enum Aim { Invalid, Self, Enemy, Ground }
    internal static Aim TargetMode(bool area,bool hostile,bool self,bool selected,bool point) =>
        area ? (point?Aim.Ground:Aim.Invalid) : hostile && selected ? Aim.Enemy :
        self ? Aim.Self : Aim.Invalid;

    internal static bool InArena(Vector2 location) =>
        Vector2.DistanceSquared(location,new(100,100))<=26*26;

    internal static bool InRange(Vector2 player,Vector2 point,float range,float radius=0) =>
        range>0 && float.IsFinite(range) && Vector2.Distance(player,point)<=range+Math.Max(radius,0);

    internal static bool Owns(List<Vector3>? path,IReadOnlyList<Vector3> remaining) =>
        path!=null && remaining.Count>0 && remaining.Count<=path.Count &&
        remaining.SequenceEqual(path.TakeLast(remaining.Count));
}
