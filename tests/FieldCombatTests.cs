using System.Numerics;
using static SentinelAzure.FieldCombat;
using static SentinelAzure.HuntRules;

namespace SentinelAzure;

internal static class FieldCombatTests
{
    internal static void Run()
    {
        int count=0;
        void Check(bool ok,string reason)
        {
            if (!ok) throw new InvalidDataException("Field combat · "+reason);
            ++count;
        }
        var seen=new List<uint>();
        bool Reject(uint id) { seen.Add(id); return false; }
        Check(Damage(false,5500,true,Reject)==0 && seen.Count==0,"no damaging cast without authorization");
        Check(Damage(true,99,true,Reject)==0 && seen.Count==0,"wait for MP");
        Check(Damage(true,5500,true,_=>true)==MatraMagic,"single-target burst");
        Check(Damage(true,5500,false,_=>true)==SonicBoom,"quick finish");
        Check(Damage(true,600,true,_=>true)==BloodDrain,"low MP recovery");
        Check(Damage(true,5500,true,id=>id==WaterCannon)==WaterCannon,"basic spell still works alone");
        Check(Damage(true,5500,true,Reject)==0 &&
            seen.SequenceEqual(new[]{MatraMagic,SonicBoom,WaterCannon,BloodDrain}),
            "cooldowns fall through to safe single-target alternatives without knockback");
        Check(Restore(64,200,true,false,true)==PomCure && Restore(25,1500,false,true,true)==WhiteWind,
            "prefer faster healing");
        Check(Restore(40,200,false,true,true)==Rehydration && Restore(40,199,false,false,true)==0 &&
            Restore(66,600,false,false,true)==0,"Rehydration respects MP and HP");
        Check(CanAim(18,565) && CanAim(24.5f,0) && !CanAim(25,565) && !CanAim(17,562) &&
            !CanAim(float.NaN,0),"auto-face cannot overrule reach or line of sight");
        Check(Obstructed(562) && Obstructed(599) && Obstructed(565) && !Obstructed(579) && !Obstructed(0),
            "range and sight failures only");
        Check(!Persistent(0,1700,1700) && !Persistent(500,500,2100) &&
            Persistent(500,1700,2100) && !Persistent(500,1700,5500),"persistent fresh failures only");
        Vector3 here=new(0,5,17),enemy=new(0,5,0);
        var first=Goal(here,enemy,1,0,false,0);
        var second=Goal(here,enemy,1,0,false,1);
        Check(first.X*second.X<0 && first.Y==enemy.Y && second.Y==enemy.Y &&
            Vector3.Distance(here,first)<23 && Vector3.Distance(here,second)<23,
            "two short positions on opposite sides of a sightline");
        float Gap(int number,bool confirmed)=>Vector3.Distance(enemy,Goal(here,enemy,1,number,confirmed,0))-1;
        Check(Gap(7,false)>8 && Gap(31,false)>8 && Gap(32,false)<3 && Gap(62,false)<3 &&
            Gap(32,true)>8,"spell range triggers preserved until learning cast resolves");
        Check(float.IsFinite(Goal(enemy,enemy,1,7,false,0).Length()),"coincident positions remain finite");
        Console.WriteLine($"Field combat · {count} checks passed");
    }
}
