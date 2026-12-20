using System.Numerics;
using static SentinelAzure.HuntPosition;

namespace SentinelAzure;

internal static class HuntPositionTests
{
    internal static void Run()
    {
        int count=0;
        void Check(bool ok,string label)
        {
            if (!ok) throw new InvalidDataException("Hunt position - "+label);
            count++;
        }
        foreach (int n in new[]{7,11,31})
        {
            Check(Need(n,false,false,6,Stance.Hold)==Stance.Retreat,"ranged opener");
            Check(Need(n,false,true,9,Stance.Retreat)==Stance.Retreat &&
                Need(n,false,true,9,Stance.Hold)==Stance.Hold &&
                Need(n,false,true,12,Stance.Retreat)==Stance.Hold,"ranged dead band");
        }
        foreach (int n in new[]{32,62})
        {
            Check(Need(n,false,false,10,Stance.Hold)==Stance.Hold &&
                Need(n,false,true,10,Stance.Hold)==Stance.Melee,"approach only once engaged");
            Check(Need(n,false,true,2.8f,Stance.Melee)==Stance.Melee &&
                Need(n,false,true,2,Stance.Melee)==Stance.Hold,"melee dead band");
        }
        Check(Need(7,true,true,3,Stance.Retreat)==Stance.Hold &&
            Need(7,true,true,26,Stance.Hold)==Stance.Finish &&
            Need(7,true,true,20,Stance.Finish)==Stance.Hold,"reapproach only for verified finish");
        Check(Need(8,true,true,34,Stance.Hold)==Stance.Hold,"do not pursue self-sacrifice");
        var a=new Vector3(4,0,0);
        var goal=Goal(a,Vector3.Zero,2,Stance.Retreat);
        Check(goal==new Vector3(17,0,0) && Goal(a,Vector3.Zero,2,Stance.Melee).X<4,"account for both hitboxes");
        Check(ShortPath(a,goal,[goal]) && !ShortPath(a,goal,[new(8,5,2),goal]) &&
            !ShortPath(a,goal,[new(8,0,17),goal]) && !ShortPath(a,goal,[a]),"reject cliffs, detours and partial paths");
        Check(!Clear(a,goal,new(10,0,1),4) && Clear(a,goal,new(10,0,8),4),"reject paths through other enemies");
        Check(Owned([a,goal],[goal]) && !Owned([a,goal],[new(5,0,0),goal]),"foreign route to same destination");
        Check(Pull(HuntRules.Missile,true,7)==OffGuard && Pull(0,true,5)==OffGuard &&
            Pull(HuntRules.StickyTongue,true,32)==HuntRules.StickyTongue,"prefer safe tags");
        foreach (var (number,limit) in new[]{(5,5000u),(107,3000u)})
        {
            Check(Weaken(number,limit,10000,0,0,false,true,true)==TailScrew &&
                Weaken(number,limit-1,10000,0,0,false,true,true)==0,"respect HP threshold");
            Check(Weaken(number,limit,10000,0,0,false,false,true)==0 &&
                Weaken(number,limit,10000,8,0,false,true,false)==0,"no repeated chip damage");
        }
        uint Light(uint hp,uint max,int shots=0,int levels=0) =>
            Weaken(108,hp,max,shots,levels,false,false,true);
        Check(Light(20000,20000)==Sardine && Light(20000,20000,1)==0 &&
            Light(19999,20000)==0,"one confirmed healthy target only");
        Check(Light(2000,2000)==0 && Light(20000,20000,0,4)==0 &&
            Light(20000,20000,0,-1)==0,"no weak or overlevel targets");
        Console.WriteLine($"PASS {count} hunt positioning and HP trigger checks");
    }
}
