using System.Numerics;
using static SentinelAzure.LevelRoutes;

namespace SentinelAzure;

internal static class LevelTests
{
    internal static void Run()
    {
        int count=0;
        void Check(bool valid,string label)
        {
            if (!valid) throw new InvalidDataException("Solo leveling - "+label);
            count++;
        }
        Check(Camps.Distinct().Count()==Camps.Length && Camps.All(c=>c.Zone>0 && c.Enemy>0 &&
            c.X is >0 and <43 && c.Y is >0 and <43),"bounded unique camp data");
        var fares=Camps.Select(c=>c.Zone).Distinct().ToDictionary(z=>z,_=>500);
        for (int level=1;level<80;level++)
        {
            var first=Choose(level,0,null,fares,true,500,_=>true);
            var second=Choose(level,0,null,fares,true,500,c=>c!=first);
            Check(first!=null && InBand(level,first.Level),"accessible target at level "+level);
            Check(second!=null && second!=first && InBand(level,second.Level),"alternate camp at level "+level);
        }
        Check(Choose(0,0,null,fares,true,500,_=>true)==null,"locked job");
        Check(Choose(1,134,new(24,26),[],false,0,_=>true) is {Zone:134,Enemy:49,Level:1},
            "level 1, local field, no teleport, no spell acquisition prerequisite");
        Check(Choose(1,148,new(24,16),[],false,0,_=>true) is {Zone:148,Enemy:37},"Gridania starter");
        Check(Choose(1,141,new(18,26),[],false,0,_=>true) is {Zone:141,Enemy:262},"Ul'dah starter");
        Check(Choose(70,0,null,fares,false,500,_=>true)==null,"teleports disabled");
        Check(Choose(70,0,null,fares,true,499,_=>true)==null,"fare limit");
        Check(Choose(70,0,null,[],true,500,_=>true)==null,"no attunements");
        Check(Choose(70,0,null,fares,true,500,_=>false)==null,"all camps cooling down");
        Check(Choose(71,814,new Vector2(37,28),fares,true,500,_=>true)?.Zone==814,"reuse nearby camp");
        Check(Choose(79,0,null,new(){[818]=0},true,0,_=>true)?.Level==79,"free travel and final camp");
        Check(InBand(1,1) && !InBand(1,2) && !InBand(1,0) && !InBand(20,21) &&
            !InBand(30,25) && InBand(30,26),"live level gate");
        for (int mask=0;mask<64;mask++)
        {
            bool open=OpenTarget(50,50,(ushort)(mask&1),(mask&2)!=0,(mask&4)!=0,(mask&8)==0,
                (mask&16)==0 ? 0UL:55UL,(mask&32)!=0);
            Check(open==(mask==0),"exclude FATE, claimed, fighting, injured, targeted and friendly actors");
        }
        Check(OpenTarget(1,1,0,false,false,true,0xE0000000,false),"game empty target sentinel");
        Check(!OpenTarget(1,2,0,false,false,true,0,false),"no overlevel pulls");
        Check(Outcome(1,0,1,100,true,true,false,0)==Activity.Attempt,"one-shot from full HP with XP");
        Check(Outcome(1,100,2,0,true,true,false,0)==Activity.Learned,"XP reset at level up");
        Check(Outcome(79,45000,80,0,true,true,false,0)==Activity.Learned,"level cap rollover");
        Check(Outcome(1,0,1,100,true,true,true,1000)==Activity.Running,"wait for combat to end");
        Check(Outcome(1,0,1,100,true,true,true,10000)==Activity.Paused,"combat persists");
        Check(Outcome(1,0,1,0,true,true,false,4500)==Activity.Running,"wait for delayed XP");
        Check(Outcome(1,0,1,0,true,true,false,8000)==Activity.Unavailable,"no XP after timeout");
        Check(Outcome(1,200,1,100,true,true,false,8000)==Activity.Unavailable,"XP drop alone is no level gain");
        Check(Outcome(1,0,1,100,false,true,false,0)==Activity.Paused,"outside kill");
        Check(Outcome(1,0,1,100,true,false,false,0)==Activity.Paused,"XP gain without target death");
        Check(Outcome(3,0,2,10,true,true,false,0)==Activity.Paused,"unexpected level regression");
        Check(Outcome(3,0,3,-1,true,true,false,0)==Activity.Paused,"invalid XP read");
        Console.WriteLine($"PASS {count} solo leveling checks across {Camps.Length} field camps");
    }
}
