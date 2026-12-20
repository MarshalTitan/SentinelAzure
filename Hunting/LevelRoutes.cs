using System.Numerics;

namespace SentinelAzure;

// Coordinates are search centers, not spawn promises. IDs are TerritoryType
// and BNpcName, checked against the game sheets. Localized names are loaded
// from the client. The live enemy level, claim and FATE state gate every pull.
// Locations: https://ffxiv.consolegameswiki.com/wiki/Little_Ladybug and the
// corresponding per-enemy Locations tables. See also Data/SOURCES.md.
// Open-world XP: https://mage.blue/getting-started/leveling/
internal sealed record LevelCamp(int Level,uint Zone,uint Enemy,float X,float Y);

internal static class LevelRoutes
{
    internal static readonly LevelCamp[] Camps=[
        // Starter fields, including the exits near all three capitals.
        new(1,134,49,24,26), new(1,134,417,24,23), new(1,140,49,29,25),
        new(1,141,262,18.6f,26.8f), new(1,148,37,24,16), new(1,154,37,30,25),
        new(2,134,392,22,24), new(3,134,392,24,25), new(3,148,47,24.7f,18.6f),
        new(4,135,393,29,21), new(4,141,266,16,19),
        new(5,134,283,25,23), new(5,141,266,18,20), new(5,148,43,23.3f,21.5f),
        new(7,135,393,30,16), new(7,135,364,27,15.9f),
        new(8,140,283,19,26), new(8,148,21,27,24),
        new(9,135,393,32.5f,13.7f), new(9,138,393,33.5f,29), new(9,148,21,27,25),
        new(10,141,279,22.6f,20), new(10,141,279,24,18), new(10,148,218,17.2f,19.8f),
        new(12,148,128,27,15), new(12,154,128,30,26), new(13,135,350,18,35),
        new(14,152,128,14,25), new(14,141,216,26.7f,19.8f),
        new(15,138,363,21.5f,22.5f), new(15,138,363,28,23), new(16,145,1198,14.4f,18.7f),
        new(17,148,128,21,17), new(17,154,128,28,21), new(17,152,232,18,25),
        new(19,135,1072,21.1f,33.8f),
        // Black Shroud, La Noscea, Thanalan and Coerthas.
        new(20,152,16,17,23.4f), new(20,152,38,14.7f,22.5f), new(21,152,21,18,27),
        new(23,153,500,26.1f,21.4f), new(23,140,217,14,6), new(23,146,262,18,14),
        new(25,148,464,20,20), new(26,145,268,24,22), new(27,153,501,27.4f,18.6f),
        new(28,154,30,16.5f,29.4f), new(28,154,30,19,29), new(28,153,238,16,29),
        new(30,137,341,27,35), new(31,148,238,12.6f,22.3f), new(32,137,351,26,32),
        new(34,137,464,23.3f,21.4f), new(34,153,238,20.5f,29.1f),
        new(35,155,795,26.5f,20.1f), new(35,155,795,29,31), new(35,155,795,21,16),
        new(37,154,25,22,23), new(39,155,1611,19.7f,18.2f), new(41,152,233,25.6f,20.6f),
        new(44,155,1757,10,14), new(44,147,269,15.8f,14.7f), new(45,156,8139,12,10),
        new(46,155,653,16.4f,33.9f), new(46,155,653,11.7f,30.7f), new(46,155,653,22,29),
        new(48,152,237,22.9f,20.5f), new(49,147,304,20,26), new(49,140,1820,12,7),
        // Expansion fields. Avoid instanced maps and special spawns.
        new(50,397,3472,32,24), new(50,401,3495,13,34), new(50,401,3499,19,35),
        new(51,397,3483,19,29), new(51,397,3483,21.6f,32.9f),
        new(52,398,3695,35.7f,26), new(52,398,3687,35.6f,23.1f), new(52,398,3568,26.6f,20.9f),
        new(56,397,3490,17,26), new(56,401,3505,17.3f,32.2f),
        new(59,401,3524,21,6), new(59,401,3524,36,36), new(59,401,3526,36,9),
        new(60,612,5676,10,11), new(61,620,5705,25,11), new(61,620,5705,23,11),
        new(62,613,5734,18,10), new(64,614,5757,26.6f,20.5f), new(64,614,5757,30,22),
        new(65,622,5773,26.8f,31.2f), new(65,622,5776,28.2f,27.8f), new(65,622,5777,23,15),
        new(67,614,5769,28,8), new(68,620,5712,24.8f,28.5f), new(68,620,5711,22.5f,24.9f),
        new(69,621,5722,22,23), new(69,621,5730,17,16), new(70,814,8518,37,28),
        new(71,813,8507,30,21), new(71,813,8507,27,28), new(71,813,8511,10,12),
        new(73,816,8575,21,18), new(73,816,8582,25,8), new(74,817,8600,15,32),
        new(74,817,8600,10,19), new(75,817,8612,25,35),
        new(77,815,8563,24.5f,34.3f), new(77,815,8546,15,29), new(78,814,8528,27,12),
        new(78,814,8526,26,10), new(79,818,8621,26,36)
    ];

    internal static bool InBand(int level,int enemy) => enemy>0 && level-enemy is >=0 and <=4;

    internal static LevelCamp? Choose(int level,uint zone,Vector2? position,Dictionary<uint,int> fares,
        bool allowTeleport,int limit,Func<LevelCamp,bool> available) =>
        Camps.Where(c=>InBand(level,c.Level) && available(c) &&
            (c.Zone==zone || allowTeleport && fares.TryGetValue(c.Zone,out int cost) && cost>=0 && cost<=limit))
        .MinBy(c=>(level-c.Level)*4 + (zone!=c.Zone ? 10+fares[c.Zone]/300f :
            position is {} here ? Vector2.Distance(here,new(c.X,c.Y))*.28f : 0));

    internal static bool OpenTarget(int player,int enemy,ushort fate,bool claimed,bool fighting,bool fullHp,
        ulong target,bool friendly) => InBand(player,enemy) && fate==0 && !claimed && !fighting &&
            fullHp && !friendly && target is 0 or 0xE0000000;

    internal static Activity Outcome(int initial,int xp,int level,int current,bool issued,bool dead,bool combat,long elapsed)
    {
        if (!issued || !dead || initial<1 || xp<0 || level<initial || current<0) return Activity.Paused;
        if (combat) return elapsed>9000 ? Activity.Paused : Activity.Running;
        if (level>initial) return Activity.Learned;
        if (current>xp) return Activity.Attempt;
        return elapsed>7500 ? Activity.Unavailable : Activity.Running;
    }
}
