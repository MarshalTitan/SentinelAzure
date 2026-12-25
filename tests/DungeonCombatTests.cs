using System.Numerics;
using static SentinelAzure.DungeonCombat;

namespace SentinelAzure;

internal static class DungeonCombatTests
{
    internal static void Run()
    {
        int checks=0;
        void Check(bool ok,string text)
        {
            if (!ok) throw new InvalidDataException("Dungeon combat · "+text);
            checks++;
        }
        Check(DungeonEvasion.OnFloor(Vector3.Zero,new Vector3(.4f,0,.4f)),"within the local navigation probe");
        Check(!DungeonEvasion.OnFloor(Vector3.Zero,new Vector3(.6f,0,.6f)),"reject diagonal outside probe sphere");
        Check(!DungeonEvasion.OnFloor(Vector3.Zero,new Vector3(0,.66f,0)),"reject a different floor");
        Check(!DungeonEvasion.OnFloor(Vector3.Zero,null) && !DungeonEvasion.OnFloor(Vector3.Zero,new Vector3(float.NaN)),
            "missing or invalid MTR projection");
        Candidate idle=new(1,15,200,false,false,false,false);
        Candidate teacher=new(2,1,100,true,true,true,true);
        Candidate add=new(3,10,300,false,true,true,false);
        Candidate boss=new(4,11,11000,false,true,true,false);
        Check(Select([],false,true,0,0)==0,"no enemies");
        Check(Select([teacher],true,true,2,2)==0,"protected enemy cannot be selected even for an interrupt");
        Check(Select([teacher,idle],false,true,2,0)==0,"never replace the preferred teacher with an unrelated pull");
        Check(Select([teacher,idle,add],true,false,2,2)==3,"attack the add without hitting the teacher");
        Check(Select([teacher,idle,boss,add],false,true,1,1)==3,"aggro outranks a requested pull");
        Check(Select([boss,add],true,false,0,4)==4,"retain an engaged target");
        Check(Select([boss,add with {Interruptible=true}],true,false,0,4)==3,"interrupt urgent adds");
        Check(Select([idle],false,false,0,0)==0 && Select([idle],true,true,0,0)==0,"no pull during combat or when forbidden");
        Check(Select([idle],false,true,0,0)==1 && Select([idle],false,true,9,0)==0,"preferred target restriction");
        Check(Select([idle with {Claimed=true}],false,true,1,0)==0,"skip other claims");
        Check(Select([add with {Hp=0},boss with {Distance=26}],true,true,0,3)==0,"no dead targets or chasing");
        Check(Select([idle with {Distance=24}],false,true,1,0)==1 &&
            Select([idle with {Distance=24}],false,true,0,0)==0,"extended range only for explicit pull");
        Check(MayFace(0) && MayFace(565) && !MayFace(566) && !MayFace(999),"recover facing without bypassing range");
        Check(Approach(idle with {Distance=28},1,false,true,566) && Approach(idle,1,false,true,566),
            "return navigation to AutoDuty for range or obstructed path");
        Check(!Approach(idle,1,false,true,565) && !Approach(idle with {Distance=40},1,false,true,566),
            "do not request movement for facing or distant mobs");
        Check(!Approach(teacher,2,false,true,566) && !Approach(idle,1,true,true,566) &&
            !Approach(idle,1,false,false,566),"no movement into a protected or unapproved pull");
        Check(Pending(11385,3,1700,false,0,0) && !Pending(11385,3,3200,false,0,0),
            "hold navigation through the initial pull but bound the wait");
        Check(Pending(11385,3,1700,true,11385,3) && !Pending(11385,3,1700,true,11385,4) &&
            !Pending(11385,3,1700,true,11423,3),"match the owned cast and target");
        Check(Pending(34566,0,4400,true,34566,1) && !Pending(34566,0,7100,true,34566,1),
            "allow a long self-heal to finish without an indefinite hold");

        HashSet<int> safe=[1,17,20,24,55,63,90,100];
        for (int n=1;n<=124;n++)
            Check(Single(n)==safe.Contains(n) && (!Single(n) || ActionId(n)>0),"closed attack list #"+n);
        HashSet<int> spells=[1,12,13,17,20,24,30,55,58,63,73,90,91,100,108];
        int Choose(HashSet<int> available,int hp=100,uint mp=10000,bool basic=true,bool guard=true,
            bool interrupt=false,bool tough=false,bool boosted=false) =>
            Pick(available,hp,mp,basic,guard,interrupt,tough,boosted);
        Check(Choose(spells,basic:false,guard:false)==91 && Choose(spells,guard:false)==30,
            "Basic Instinct before Mighty Guard");
        Check(Choose(spells,interrupt:true)==24 && Choose(spells,hp:30)==58,"interrupt and sustain");
        Check(Choose([13,108],hp:35)==13 && Choose([13,108],hp:35,mp:1200)==108,"heal fallback based on MP");
        Check(Choose(spells,mp:800)==17,"recover MP");
        Check(Choose(spells,tough:true)==20 && Choose([100,12],tough:true)==12 &&
            Choose([100,12],tough:true,boosted:true)==100,"buffed damage for durable enemies");
        Check(Choose([63,1])==63 && Choose([1])==1,"starter fallback");
        Check(Choose([8,21,22,33,44,47,49,60,97,104,107,124])==0 && Choose(spells,hp:0)==0,
            "never substitute a cleave, counter or lethal spell");

        Hazard circle=new(2,Vector2.Zero,0,3,0,3);
        Hazard line=new(4,new(0,-3),0,15,4,3);
        Hazard cone=new(3,new(0,-1),0,6,0,3);
        Check(Danger(circle,Vector2.Zero) && !Danger(circle,new(5,0)),"circle geometry");
        Check(Danger(line,Vector2.Zero) && !Danger(line,new(4,0)),"line geometry");
        Check(Danger(cone,Vector2.Zero) && !Danger(cone,new(0,-3)),"cone geometry");
        Check(!Danger(circle with {Left=0},Vector2.Zero) && !Danger(circle with {Radius=40},Vector2.Zero),
            "ignore expired and arena-wide casts");
        Check(Sidestep(Vector2.Zero,[circle,line],[new(4,0)]) is {} point &&
            point.Length()<=6.01f && !Danger(circle,point) && !Danger(line,point) &&
            Vector2.Distance(point,new(4,0))>=4,"short move clears overlapping attacks without approaching a teacher");
        Check(Sidestep(Vector2.Zero,[circle with {Left=.1f}],[])==null &&
            Sidestep(Vector2.Zero,[circle with {Radius=9}],[])==null,"no doomed or overlong movement");
        Check(Sidestep(Vector2.Zero,[circle],[],p=>p.Y<0) is {Y:<0} &&
            Sidestep(Vector2.Zero,[circle],[],_=>false)==null,"blocked escape tries a different direction");
        Check(!ClearOfPack(Vector2.Zero,new(6,0),new(2,0)) &&
            ClearOfPack(Vector2.Zero,new(-6,0),new(2,0)),"do not cut through a teacher on the way to a safe point");
        var motion=new StageMotion();
        Check(!motion.Sample(Vector3.Zero,100,true) && !motion.Sample(Vector3.Zero,200,false) &&
            !motion.Sample(Vector3.Zero,330,false) && motion.Sample(Vector3.Zero,450,false) &&
            !motion.Sample(Vector3.UnitX,500,false),"real position must settle after a route");
        Check(CanCast(11385,25,true) && CanCast(11423,0,false),"stable hardcast or instant interrupt");
        Console.WriteLine($"Dungeon combat checks passed {checks}");
    }
}
