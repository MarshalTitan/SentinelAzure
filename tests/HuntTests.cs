using System.Numerics;
using static SentinelAzure.HuntRules;

namespace SentinelAzure;

internal static class HuntTests
{
    internal static void Run()
    {
        FieldLessonsTests.Run();
        int count=0;
        void Check(bool ok,string label)
        {
            if (!ok) throw new InvalidDataException("Hunt — "+label);
            count++;
        }

        Check(RecoverableApproach(false,false,false),"field travel may take an obstacle detour");
        Check(!RecoverableApproach(true,false,false),"positioning must use the checked path");
        Check(!RecoverableApproach(false,true,false),"gate crossing keeps the verified exit path");
        Check(!RecoverableApproach(false,false,true),"no new detours during combat");
        Check(ContinueAfterLesson(true,true,true,false,false,false),"immediate next decision after confirmed learning");
        Check(!ContinueAfterLesson(true,true,false,false,false,false),"no speculative lesson completion");
        Check(!ContinueAfterLesson(true,true,true,true,false,false),"preserve combat hold");
        Check(!ContinueAfterLesson(true,true,true,false,true,false),"preserve cast and loading hold");
        Check(!ContinueAfterLesson(true,true,true,false,false,true),"preserve wipe recovery");
        Check(!ContinueAfterLesson(true,false,true,false,false,false),"respect disabled chaining");
        Check(KeepMount(true,true,true,true,true,true),"same field and verified set need no swap");
        Check(!KeepMount(true,true,true,true,false,true),"dismount to change spells");
        Check(!KeepMount(true,true,true,true,true,false),"dismount for transfer");
        Check(!KeepMount(true,true,false,true,true,true),"never use a totem on a mount");
        Check(RouteReady(true,true,false,true,true,false,false,false,1,3000),"mount confirmation bypasses fallback");
        Check(!RouteReady(true,true,false,true,false,false,false,false,1,3000),"unconfirmed mount stays pending");
        Check(!RouteReady(false,true,true,true,true,true,false,false,1,3000),"disabled optimization keeps old cadence");
        Check(!RouteReady(true,true,true,true,true,true,false,true,3001,3000),"never move through a transition");
        Check(!RouteReady(true,true,true,true,true,true,true,false,3001,3000),"never start a path while casting");
        Check(RouteReady(true,false,true,false,false,true,false,false,1,200),"completed path skips polling delay");
        Check(RouteReady(true,false,false,false,false,false,false,false,200,200),"fallback still makes progress");

        bool Match(uint id) => id==731;
        var site=new AzureSource {Id="17:t148:chigoe",Kind="World",Enemy="Chigoe",TerritoryId=148};
        Check(CanHunt(site),"ordinary field enemy");
        Check(!CanHunt(site with {DutyId=1}) && !CanHunt(site with {Kind="Dungeon"}),"exclude duties");
        Check(!CanHunt(site with {Kind="Fate"}) && !CanHunt(site with {Kind="Special"}),"exclude unsupported mechanics");
        Check(!CanHunt(site with {Enemy=""}) && !CanHunt(site with {TerritoryId=0}),"require enemy and zone");
        foreach (int n in new[] {5,57,107})
            Check(CanHunt(site with {Kind="Special",Id=$"{n}:t148:test"}),"supported trigger");
        Check(Key(" BLOOD–Drain ")==Key("Blood Drain"),"normalized enemy action name");
        Check(!Effect(11,11,0,0,731,0,Match),"a cast bar alone has no effect sequence");
        Check(!Effect(11,12,83,82,731,0,Match),"another actor using the same attack");
        Check(!Effect(0,0,83,82,731,0,Match),"invalid actor");
        Check(!Effect(11,11,83,82,732,733,Match),"other ability");
        Check(!Effect(11,11,82,82,731,0,Match),"prior actor response");
        Check(!Effect(11,11,81,82,731,0,Match),"older incoming effect");
        Check(Effect(11,11,83,82,731,0,Match),"fresh action from locked actor");
        Check(Effect(11,11,83,82,1,731,Match),"equivalent spell ID");
        Check(Later(1,uint.MaxValue) && !Later(uint.MaxValue,1),"sequence wrap");
        Check(Later(uint.MaxValue,0),"first response after an empty baseline");
        for (int i=0;i<32;i++)
        {
            bool result=MayFinish((i&1)!=0,(i&2)!=0,(i&4)!=0,(i&8)!=0,(i&16)!=0?24:26);
            Check(result==(i==31),"finisher requires proof, target ownership, live target, readiness and range");
        }
        Check(!MayFinish(true,true,true,true,float.NaN),"invalid distance");
        Check(Pull(false,true,true,0,200,200,17)==StickyTongue,"non-damaging tag first");
        Check(Pull(false,false,true,1,200,200,17)==Missile,"controlled pull without Sticky Tongue");
        Check(Pull(false,false,true,1,200,200,17,true)==Addle,"prefer role debuff over dealing damage");
        Check(Pull(false,true,false,1,200,200,31,true)==Addle,"preserve range when learning Sticky Tongue");
        Check(Pull(true,true,true,1,200,200,31,true)==0,"no Addle during enemy cast");
        Check(Pull(false,false,false,0,200,200,17)==0,"manual aggro fallback");
        Check(Pull(true,true,true,0,200,200,17)==0,"do not interrupt an active cast");
        Check(Pull(false,true,true,0,199,200,17)==0,"do not pull injured enemies");
        Check(Pull(false,false,true,-1,200,200,17)==0,"no Missile against higher-level enemies");
        foreach (int ranged in new[] {7,11,31})
            Check(Pull(false,true,true,0,200,200,ranged)==Missile,"ranged trigger requires distance");
        bool Reduce(int n,long hp,int shots=0,bool equipped=true,bool casting=false,int level=0) =>
            CanWeaken(n,hp,100,shots,equipped,casting,level);
        Check(Reduce(5,50) && !Reduce(5,49),"Drill Cannons below half");
        Check(Reduce(107,30) && !Reduce(107,29),"Schiltron below thirty percent");
        Check(Reduce(108,100) && !Reduce(108,99),"only wound a healthy armadillo");
        Check(!Reduce(57,100) && !Reduce(5,101) && !Reduce(5,0),"no weakening for other spells or invalid HP");
        Check(!Reduce(5,100,8) && !Reduce(5,100,equipped:false),"limit resisted casts and require Missile");
        Check(!Reduce(5,100,casting:true) && !Reduce(5,100,level:-1),"respect active cast and enemy level");
        Check(Heal(55,1600,true,true)==PomCure && Heal(55,1600,false,true)==WhiteWind,"heal preference");
        Check(Heal(90,1600,true,true)==0 && Heal(0,1600,true,true)==0,"healthy or defeated");
        Check(Heal(30,199,true,true)==0 && Heal(55,1499,false,true)==0,"insufficient MP");
        Check(AfterKill(false,false,4999,true)==Activity.Running,"allow spellbook updates");
        Check(AfterKill(false,false,5000,true)==Activity.Attempt,"verified defeat without learning");
        Check(AfterKill(false,false,5000,false)==Activity.Unavailable,"no attempt without proof");
        Check(VerifiedFight(8,true,false,1) && VerifiedFight(21,true,false,1),"verified enemy self-sacrifice");
        Check(!VerifiedFight(8,false,false,1) && !VerifiedFight(8,true,false,0),"self-sacrifice needs tag and proof");
        Check(!VerifiedFight(17,true,false,1) && VerifiedFight(17,true,true,1),"ordinary defeat needs a finisher");
        Check(AfterKill(true,false,100,false)==Activity.Learned,"spellbook confirms learning independently");
        Check(AfterKill(true,true,200,false)==Activity.Running,"unlock arriving before combat ends");
        Check(AfterKill(false,true,5000,true)==Activity.Running &&
            AfterKill(false,true,9100,true)==Activity.Paused,"never advance in unresolved combat");

        var end=new Vector3(20,0,30);
        var path=new List<Vector3>{Vector3.UnitX,end};
        Check(Owns(end,path) && !Owns(Vector3.Zero,path) && !Owns(null,path),"stop only own destination");
        Check(!Owns(end,[]) && !Owns(end,null),"finished route");
        Check(ValidRoute(Vector3.Zero,end,path),"reachable route");
        Check(!ValidRoute(Vector3.Zero,end,[]) && !ValidRoute(Vector3.Zero,end,[Vector3.Zero]),"empty or partial route");
        Check(!ValidRoute(Vector3.Zero,end,[new(float.NaN),end]),"invalid waypoint");
        Check(!ValidRoute(Vector3.Zero,end,[new(5000),end]),"excessive detour");
        var via=new Vector3(-15,0,5);
        var bend=new Vector3(2388,0,5);
        var goal=new Vector3(0,0,5);
        Check(ValidRoute(via,goal,[bend,goal]) && !ValidRoute(Vector3.Zero,goal,[via,bend,goal]),
            "both detour legs share the hunt route length limit");
        Check(!ValidRoute(Vector3.Zero,end,Enumerable.Repeat(end,4097).ToList()),"excessive waypoint count");
        Check(ValidPoint(new(){X=10.2f,Y=22.8f}) && !ValidPoint(new(){X=0,Y=18}) &&
            !ValidPoint(new(){X=11,Y=float.NaN}),"map coordinates");
        Console.WriteLine($"Hunt checks passed {count}");
    }
}
