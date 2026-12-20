using System.Numerics;
using static SentinelAzure.LateActs;

namespace SentinelAzure;

internal static class LateActTests
{
    internal static void Run()
    {
        int checks=0;
        void Check(bool ok,string description)
        {
            if (!ok) throw new InvalidDataException("Late Carnivale · "+description);
            checks++;
        }
        var center=new Vector2(100,100);
        Foe Enemy(uint id,uint cast=0,float x=4,float z=0) => new()
        {
            BaseId=id,Id=id+100000u,Pos=center+new Vector2(x,z),Cast=cast,Left=3,MaxHp=50000
        };
        var spells=new HashSet<int>(Enumerable.Range(1,124));
        Battle Frame(int stage,params Foe[] foes) => new()
        {
            Stage=stage,Enemies=foes,Now=60_000,InCombat=true,Ready=spells,Equipped=spells
        };
        Intent At(int stage,uint actor,uint action=0)=>Decide(Frame(stage,Enemy(actor,action)));
        for (int stage=23;stage<=32;stage++)
        {
            var plan=Plan(AzureStages.Find(stage)!);
            Check(plan.Number==stage && plan.Required.All(group=>group.Any(spells.Contains)) &&
                plan.Recommended.Distinct().Count()==plan.Recommended.Length,"usable plan for stage "+stage);
            Check(At(stage,9020).Kind!=Play.Cast,"a helper alone cannot authorize attacks in stage "+stage);
        }

        Check(At(23,10034,15257).Spell==29,"Ecliptic Meteor requires Diamondback");
        Check(Decide(Frame(23,Enemy(10034),Enemy(10035,0,2))).Kind==Play.Move,"leave a persistent tornado");
        Check(Decide(Frame(23,Enemy(10034,15257) with {Left=9})).Kind==Play.Wait,"avoid expiring early on a long Meteor cast");
        Check(At(24,10038,15321).Spell==24,"interrupt Silence");
        Check(At(24,10037).Spell==55 && At(24,10036).Spell==63,"opposed Magus and Viking damage types");
        Check(Decide(Frame(24,Enemy(10038,15320)) with {Ready=[29]}).Spell==29,"cover Triple Hit without a cleanse");
        Check(Decide(Frame(24,Enemy(10041),Enemy(10042))).Target==110042u,"prioritize exploding Magus");

        var azul=Enemy(9856);
        Check(At(25,9848).Spell==63 && At(25,9855).Spell==55,"initial reflect split across acts");
        Check(Decide(Frame(25,azul with {Status=new(){[556]=10}})).Spell==55 &&
              Decide(Frame(25,azul with {Status=new(){[1307]=10}})).Spell==63,"switch damage type with reflection");
        Check(At(25,9856,14762).Kind==Play.Wait,"avoid attacking across a reflect swap");
        Check(Decide(Frame(25,azul with {Status=new(){[556]=10}}) with {Ready=[1,63]}).Kind!=Play.Cast,
            "no magical fallback into Repelling Spray");
        var escape=Decide(Frame(25,Enemy(9856,14771) with {CastPos=center}));
        Check(escape.Spell==7 && escape.Point is {} dest && Vector2.Distance(dest,center) is >12 and <=15,
            "Loom targets a valid ground location");
        Check(At(26,11396,18688).Spell==24,"interrupt Caber Toss");
        Check(Decide(Frame(26,Enemy(11396) with {Status=new(){[63]=8}})).Spell==57,"dispel Alternate Plumage");
        Check(Decide(Frame(26,Enemy(11352)) with {Status=new(){[271]=8}}).Spell==73,"cleanse Electrocution");
        Check(At(26,11352).Spell is 11 or 46 or 78,"earth damage on the second boss");

        var device=Enemy(11500,0,15);
        var bomb=Enemy(11513,0,14);
        Check(Decide(Frame(27,Enemy(11512),device,bomb)).Spell==31,"separate bomb and explosive");
        Check(Decide(Frame(27,Enemy(11512),device)) is { Spell:1,Target:111500 },"water on the isolated explosive");
        Check(Decide(Frame(27,Enemy(11512),bomb with { Pos=center })).Kind==Play.Move,"clear a bomb after the pull");
        var pool=Enemy(2009594,0,10) with {Targetable=false};
        Check(Decide(Frame(28,Enemy(11474,19055),pool)).Point==pool.Pos,"enter Necrobane for Mega Death");
        Check(Decide(Frame(28,Enemy(11474,19056),pool) with {Pos=pool.Pos}).Kind==Play.Move,"leave Necrobane for Funeral Pyre");
        Check(Decide(Frame(28,Enemy(11474,19051)) with {Hp=99}).Spell==58,"restore HP before Doom");
        Check(Decide(Frame(28,Enemy(11474),Enemy(9020,19082) with { CastPos=center,Targetable=false })
            with { Status=new(){[1960]=2} }).Kind==Play.Face,"forced march facing into a safe landing");
        Check(At(28,11474,19053).Spell==24,"interrupt Cackle");

        var water=Enemy(11357);
        Check(Decide(Frame(29,water) with {Status=new(){[700]=5}}).Spell==73,"cleanse Throttle");
        Check(At(29,11355,18691).Kind==Play.Wait && Decide(Frame(29,Enemy(11355,18689))
            with {Status=new(){[960]=1}}).Kind==Play.Wait,"Pyretic takes priority even over an interrupt");
        Check(At(29,11357,18965).Spell==29,"Big Splash mitigation");
        Check(Decide(Frame(29,water,Enemy(11358),Enemy(11359))).Target==111359,"left hand before right hand");
        Check(At(29,11357,18962).Kind==Play.Move &&
            Decide(Frame(29,Enemy(11357,18963,3))).Kind==Play.Wait,"opposing Ferrofluid displacements");

        var sieg=Enemy(11372);
        Check(Decide(Frame(30,sieg with {Status=new(){[2166]=10}})).Spell==55,"physical while Magitek Field is up");
        Check(Decide(Frame(30,sieg) with {Status=new(){[564]=5}}).Spell==73,"remove Bind");
        Check(Decide(Frame(30,sieg,Enemy(11374))).Spell is 52 or 33 or 93 &&
              Decide(Frame(30,sieg,Enemy(11373))).Spell is 63 or 50 &&
              Decide(Frame(30,sieg,Enemy(11375))).Spell is 19 or 2,"match all three Siegfried clones");
        Check(Decide(Frame(30,Enemy(11367,18847,-14),Enemy(11368,18888,8))).Kind==Play.Move,"aim Rubber Bullet away from bombs");

        Check(At(31,12533,23097).Kind==Play.Wait &&
            Decide(Frame(31,Enemy(12533) with {Status=new(){[2450]=8}})).Kind==Play.Wait,"hold attacks through Mimic");
        Check(At(31,12533,23114).Spell==24,"interrupt Imp Song");
        Check(Decide(Frame(31,Enemy(12533,23113)) with {Hp=72}).Spell==58,"heal before Mimicked Doom");
        Check(Decide(Frame(31,Enemy(12535),Enemy(9020,23124) with {Targetable=false})).Spell==29,"react to final meteor helper");
        Check(At(31,12535,23117).Kind==Play.Move &&
            Decide(Frame(31,Enemy(12535,23117) with {Left=1})).Kind==Play.Wait,"preposition for Blizzard before the Pyretic hold");

        var goldor=Enemy(16293);
        var slime=Enemy(16299);
        Check(At(32,16293,34589).Spell==24,"interrupt Goldor Blizzard III");
        Check(Decide(Frame(32,goldor,slime)).Spell==33 &&
            Decide(Frame(32,goldor,slime with {Status=new(){[1731]=7}})).Spell==92,
            "wait for observed Deep Freeze before Ultravibration");
        Check(Decide(Frame(32,goldor,Enemy(16294))).Spell is 63 or 50,"use wind against fireballs");
        Check(Decide(Frame(32,Enemy(16295,0,3) with {Status=new(){[3621]=8}},Enemy(16300))
            with {Status=new(){[1719]=5}}) is { Spell:105, Target:116295 },"preserve crystal and punch during Gold Fever");
        Check(At(32,16295,34468).Spell==29,"cover Goldor Rush");
        Check(Decide(Frame(32,Enemy(16295,34450,0,-4)) with {Status=new(){[240]=8}}).Spell==7,
            "Loom behind Goldor while slowed");
        Console.WriteLine($"{checks} late-stage checks passed");
    }
}
