using System.Numerics;

namespace SentinelAzure;

internal static class MiddleActTests
{
    internal static void Run()
    {
        int count=0;
        void Check(bool condition,string title)
        {
            if (!condition) throw new InvalidDataException("Middle acts: "+title);
            ++count;
        }
        static Foe Mob(uint id,uint cast=0,float x=103,float z=100) =>
            new() { Id=id,BaseId=id,Pos=new(x,z),Cast=cast,Left=4,CurrentHp=543 };
        static Battle Scene(int stage,int act,params Foe[] mobs) => new()
        {
            Stage=stage,Act=act,Now=30000,Enemies=mobs,InCombat=true,
            Ready=[1,2,7,12,16,18,19,23,24,29,31,33,36,37,45,55,63,73,74,92]
        };
        static Intent Do(Battle b) => MiddleActs.Decide(b);
        foreach (int stage in Enumerable.Range(12,11))
        {
            var plan=MiddleActs.Plan(AzureStages.Find(stage)!);
            Check(plan.Number==stage && plan.Required.Length>0 &&
                plan.Required.All(x=>x.Length>0 && x.All(i=>i is >=1 and <=124)) &&
                Do(Scene(stage,1)).Kind==Play.Wait,"plan and act transition "+stage);
        }

        Check(Do(Scene(12,1,Mob(0x271A))).Spell==16,"counter Roselets before pulling");
        var entrance=Scene(12,1,Mob(0x271A,0,95,101)) with {Pos=new(100,122),InCombat=false};
        Check(Do(entrance).Spell==16,"shield before leaving the entrance");
        var protectedStart=entrance with {Status=new(){[1720]=9},Ready=[]};
        Check(Do(protectedStart).Kind==Play.Wait,"already in range, no movement during global recast");
        Check(Do(protectedStart with {Ready=[1,63]}).Spell==63,"pull immediately from range with a fast cast");
        Check(Do(protectedStart with {Ready=[1,19,45,63]}).Spell==45,"fire weakness and instant ranged pull");
        Check(Do(protectedStart with {Ready=[1,19,63]}).Spell==19,"ranged fire fallback");
        Check(Do(protectedStart with {InCombat=true,Ready=[1],LastUse=new(){[19]=27000}}).Kind==Play.Wait,
            "let the shield resolve while the pack is aggroed");
        Check(Do(protectedStart with {Pos=new(96,102),Ready=[33,1]}).Spell==1,"no repeated Ram's Voice");
        Check(Do(protectedStart with {Enemies=[Mob(0x271A,0,100,80)]}) is {Kind:Play.Move,Point:{} spot} &&
            Vector2.Distance(spot,new(100,80)) is >12 and <24,"close to casting distance only");
        Check(Do(entrance with {Ready=[1],LastUse=new(){[16]=29950}}).Kind==Play.Wait,"avoid clipping the initial shield");
        Check(Do(Scene(12,2,Mob(0x271B)) with {Pos=new(100,122),InCombat=false}).Kind==Play.Move,"approach Hydnora");
        Check(Do(Scene(12,2,Mob(0x271B,14753))) is { Spell:23, Target:0, Point:not null },"aim Faze at Fumes");
        Check(Do(Scene(12,2,Mob(0x271B,14753,118))) is { Spell:19, Point:not null },"stun from range");
        var fumes=Scene(12,2,Mob(0x271B,14753,118) with {Left=8});
        Check(Do(fumes with {Enemies=[fumes.Enemies[0] with {Interruptible=true}]}).Spell==24,
            "silence only a confirmed interruptible bar");
        Check(Do(fumes with {Ready=[19,69],LastUse=new(){[19]=26500}}).Spell==69,
            "Perpetual Ray bypasses resistance after an unsuccessful stun");
        Check(Do(fumes with {Enemies=[fumes.Enemies[0] with {Left=2.8f}]}).Spell==29,
            "Diamondback if the stun opportunity was missed");
        Check(Do(fumes with {Ready=[23,19],LastUse=new(){[19]=29900}}).Kind==Play.Wait,"no duplicate stun request");
        var sac=Scene(12,2,Mob(0x271B,14752) with {Range=50,Shape=2}) with {Ready=[1,16,49]};
        Check(Do(sac).Spell==49,"instant shield before the Roselets spawn");
        Check(Do(sac with {Status=new(){[1720]=1}}).Spell==49,"refresh a shield expiring before the spawn");
        Check(Do(sac with {Status=new(){[1720]=12}}).Spell==1,"do not overwrite an adequate shield");
        Check(Do(sac with {Enemies=[Mob(0x271B),Mob(0x271C)],Status=new(){[1724]=7}}).Target==0x271B,
            "focus Hydnora with a counter active");
        var horn=Mob(0x271B,14751,100) with {Radius=6.96f,Left=3.5f,Shape=3,Range=10};
        var trounce=horn with {Cast=14754,Range=40,Left=4.5f};
        Check(Tactics.Unsafe(horn,new(109,109)) && !Tactics.Unsafe(trounce,new(109,109)),
            "Wild Horn spans 120 degrees while Trounce spans 60");
        Check(!Tactics.Unsafe(horn,new(100,120)) && Tactics.Unsafe(trounce,new(100,120)),"different cone ranges");
        foreach (var cone in new[]{horn,trounce})
        foreach (float angle in new[]{0,MathF.PI/2,MathF.PI,-MathF.PI/2})
        {
            var rotated=cone with {Rotation=angle};
            var b=Scene(12,2,rotated,Mob(0x271C)) with {Pos=rotated.Pos+rotated.Forward*11,Hp=34};
            Check(Do(b) is {Kind:Play.Move,Point:{} point} && !Tactics.Unsafe(rotated,point) &&
                Vector2.Distance(point,b.Pos)<12,"dodge before healing, refreshing counters or attacking");
        }
        foreach (int number in new[]{69,83})
            Check(Do(Scene(12,2,Mob(0x271B,14753,118)) with {Ready=[number]}) is
                {Target:0x271B} cast && cast.Spell==number,"alternate ranged stun "+number);
        Check(Do(Scene(12,1,Mob(0x271A)) with {Ready=[49,1]}).Spell==49,"Veil of the Whorl");
        Check(Do(Scene(12,1,Mob(0x271A)) with {Ready=[1],Equipped=[49,1]}).Spell==1,
            "keep fighting during Veil's long cooldown");
        Check(Do(Scene(13,1,Mob(0x26F6) with { Status=new(){[1]=10} })).Spell==92,"shatter petrified statue");
        Check(Do(Scene(13,2,Mob(0x26F8),Mob(0x26F7,15045))) is { Spell:24, Target:0x26F7 },"interrupt add");
        Check(Do(Scene(13,2,Mob(0x26F8),Mob(0x26F7,15045)) with {Ready=[28]}) is
            {Spell:28,Target:0,Point:not null},"aim Bad Breath at the succubus");
        Check(Do(Scene(13,2,Mob(0x26F8,14951))).Kind==Play.Face,"Dark Sabbath");

        var jam=Mob(0x271D,14756,90,91) with {Targetable=false};
        Check(Do(Scene(14,1,jam) with { Pos=new(90,98) }).Kind==Play.Wait,"stay behind barricade");
        var square=Mob(0x271E,14756,100,80) with {Targetable=false};
        var heavy=Scene(14,2,square) with {Pos=new(108.5f,100),Status=new(){[14]=10}};
        var escape=Do(heavy);
        Check(escape.Spell==7 && escape.Point is {} hiding &&
            Vector2.Distance(hiding,heavy.Pos)<15 && !MiddleActs.Covered(2,heavy.Pos,hiding) &&
            MiddleActs.Covered(2,square.Pos,hiding),"Loom to a reachable point out of sight");
        Check(Do(heavy with {Pos=new(100,109)}).Kind==Play.Wait,"do not expose yourself early");
        Check(Do(heavy with { LastUse=new(){[7]=29500} }).Kind==Play.Wait,"do not cancel Loom");
        Check(Do(heavy with {Ready=[29]}).Spell==29,"shield a Heavy player without Loom");
        Check(Do(heavy with {Ready=[29],Mp=2000}).Kind==Play.Move,"use cover when shield is unaffordable");
        Check(Do(heavy with {Ready=[],Status=[]}).Kind==Play.Move,"walk during a recast without Heavy");
        Check(Do(heavy with {Enemies=[square with {Cast=0,Targetable=true}], LastUse=new(){[7]=29500}}).Kind==Play.Wait,
            "never interrupt Loom while acquiring a new jam");
        // Follow the movement decisions from the arena entrance. Check the
        // route to the firing position as well as the route back into cover.
        Vector2[] positions=[new(90,91),new(110,91),new(100,80),new(120,100),new(100,120),new(80,100),
            new(86,86),new(114,114),new(114,86),new(86,114)];
        for (int i=0;i<positions.Length;i++)
        {
            int act=i<2?1:2;
            var target=Mob(act==1?0x271Du:0x271Eu) with {Pos=positions[i]};
            var scene=Scene(14,act,target) with {Pos=new(100,116)};
            bool safe=false;
            for (int step=0;step<8;step++)
            {
                var action=Do(scene);
                if (action.Kind==Play.Cast && action.Target==target.Id)
                {
                    var after=Do(scene with {Enemies=[target with {Cast=14756,Targetable=false}]});
                    safe=after.Point is {} hide && (act==1 ? after.Kind==Play.Move : after.Spell==7) &&
                        !MiddleActs.Covered(act,scene.Pos,target.Pos) && !MiddleActs.Covered(act,scene.Pos,hide) &&
                        MiddleActs.Covered(act,hide,target.Pos);
                    break;
                }
                if (action.Point is not {} point || MiddleActs.Covered(act,scene.Pos,point)) break;
                scene=scene with { Pos=point };
            }
            Check(safe,"jam firing position and escape "+i);
        }

        var node=Mob(0x26F9);
        Check(Do(Scene(15,1,node with { Cast=14890 },Mob(0x26FA))).Spell==24,"High Voltage first");
        Check(Do(Scene(15,1,node,Mob(0x26FA))) is { Spell:18,Target:0x26FA },"sleep Shabti");
        var asleep=Scene(15,1,node,Mob(0x26FA) with { Status=new(){[3]=20} }) with {LastUse=new(){[18]=20000}};
        Check(Do(asleep) is { Spell:63,Target:0x26F9 },"no splash on sleeping Shabti");
        Check(Do(asleep with {Now=43000}).Target==0x26FA,"kill Shabti after buff");
        Check(Do(Scene(16,1,Mob(0x26F2))) is { Kind:Play.Move,Point:{} retreat } &&
            Vector2.Distance(retreat,new(103,100))>10,"kite cyclops");
        Check(Do(Scene(16,2,Mob(0x26F4,14686))).Spell==29,"survive 1111-tonze swing");
        var edge=Scene(16,2,Mob(0x26F4,14686,112) with {Radius=4,Left=8}) with
            {Pos=new(112,100),Status=new(){[1796]=8}};
        var firstHop=Do(edge);
        Check(firstHop is {Spell:7,Point:{} hop} && Vector2.Distance(hop,edge.Pos)<15 &&
            Vector2.Distance(hop,new(100,100))<15.6f,"Loom toward the opposite rim");
        var middle=edge with {Pos=firstHop.Point!.Value,LastUse=new(){[7]=30000}};
        Check(Do(middle).Kind==Play.Wait,"wait for Loom to resolve");
        var secondHop=Do(middle with {Now=32800,Enemies=[edge.Enemies[0] with {Left=5.2f}]});
        Check(secondHop is {Spell:7,Point:{} second} && Vector2.Distance(second,middle.Pos)<15 &&
            Vector2.Distance(second,new(100,100))<15.6f && Vector2.Distance(second,edge.Pos)>24.5f,
            "second Loom clears the swing without crossing the lightning ring");
        Check(Do(edge with {Pos=secondHop.Point!.Value}).Kind==Play.Wait,"hold the safe strip");
        Check(Do(edge with {Enemies=[edge.Enemies[0] with {Left=3}]}).Spell==29,"shield when two hops are too slow");
        Check(Do(edge with {Enemies=[edge.Enemies[0] with {Pos=new(105,100),Left=4}]}).Spell==29,
            "shield when no safe strip exists");
        Check(Do(Scene(16,1,Mob(0x26F2,0,116),Mob(0x26F2,0,118) with {Id=100})).Spell==18,"sleep the second cyclops");
        var sleeping=Mob(0x26F2,0,116) with {Status=new(){[3]=20}};
        Check(Do(Scene(16,1,sleeping,sleeping with {Id=100,Pos=new(118,100)})) is
            {Spell:63,Target:0x26F2},"wake one cyclops when both are asleep");
        Check(Do(Scene(16,1,sleeping,Mob(0x26F2,0,118) with {Id=100})).Target==100,
            "do not wake a sleeping cyclops beside an active one");
        Check(Do(Scene(16,2,Mob(0x26F4,14873))).Spell==29,"shield Zoom In");
        Check(Do(Scene(16,2,Mob(0x26F4,14875))).Kind==Play.Face,"Cry of Rage");
        foreach (uint id in new uint[]{0x2720,0x2722,0x271F,0x2723})
            Check(Do(Scene(17,id is 0x271F or 0x2720 ? 1 : 2,Mob(id))).Spell==
                (id is 0x2720 or 0x2722 ? 55 : 63),"correct reflect damage type "+id);
        Check(Do(Scene(17,2,Mob(0x2721,15049))).Spell==24,"Magitek Field");
        Check(Do(Scene(18,1,Mob(0x2724),Mob(0x2726,15054) with { Targetable=false })).Kind==Play.Move,
            "evade exploding barrels");
        Check(Do(Scene(18,2,Mob(0x2725,0,120),Mob(0x2726,0,107)) with {Ready=[63]}).Kind==Play.Move,
            "line up a manticore with a barrel");
        Check(Do(Scene(18,2,Mob(0x2726,0,116))) is {Target:0x2726,Spell:63},"clear remaining kegs");
        Check(Do(Scene(18,2,Mob(0x2726))).Kind==Play.Move,"back out of keg blast range before firing");
        Check(Do(Scene(18,2,Mob(0x2726,15054,116),Mob(0x2726,0,120))).Kind==Play.Wait,"avoid overlapping keg explosions");

        Check(Do(Scene(19,1,Mob(0x2727))).Spell==55,"physical damage on Rebekkah");
        var hips=Scene(19,2,Mob(0x2728) with {Status=new(){[518]=15}},Mob(0x2779,15078));
        Check(Do(hips) is {Spell:37,Point:not null},"reflect Ink Jet into Blind");
        Check(Do(hips with { LastUse=new(){[37]=29000} }).Kind==Play.Wait,"do not cancel Ink Jet with a gaze turn");
        Check(Do(hips with {Status=new(){[15]=10}}).Spell==55,"keep Blind active during gaze");
        Check(Do(Scene(20,1,Mob(0x272A,14704))).Spell==29,"mitigate Snort");
        Check(Do(Scene(20,2,Mob(0x272B,14712))).Spell==24,"interrupt Imp Song");
        Check(Do(Scene(20,2,Mob(0x272B,14712)) with {Ready=[28,1]}).Spell==28,"alternate Imp Song interrupt");
        Check(Do(Scene(20,2,Mob(0x272B)) with {Ready=[74]}).Spell==74,"Reflux-only damage loadout");
        Check(Do(Scene(20,3,Mob(0x272C,14704),Mob(0x272D,14744))).Spell==29,"Snort before Imp Song");
        Check(Do(Scene(20,3,Mob(0x272D,14744),Mob(0x272E)) with {Ready=[28,1]}).Spell==1,
            "avoid cone interrupt beside tentacles");
        Check(Do(Scene(20,3,Mob(0x272E),Mob(0x272D),Mob(0x272C))) is {Spell:63,Target:0x272C},
            "preserve tentacles and focus Typhon");
        Check(Do(Scene(21,1,Mob(0x272F))).Spell==45,"fire on imps");
        Check(Do(Scene(21,2,Mob(0x2730,15081))).Spell==24,"interrupt the Keeper");
        Check(Do(Scene(21,2,Mob(0x2730,15079))) is {Kind:Play.Move,Point:{} outwards} &&
            Vector2.Distance(outwards,new(103,100))>9,"out for Ram");
        Check(Do(Scene(21,2,Mob(0x2730,15080,114))).Kind==Play.Move,"in for Dragon");
        var slow=Scene(21,2,Mob(0x2730,15079)) with {Status=new(){[14]=10}};
        Check(Do(slow) is {Spell:7,Point:{} ram} && Vector2.Distance(ram,slow.Enemies[0].Pos)>=10,
            "Loom out of Ram under Heavy");
        Check(Do(slow with {Ready=[29]}).Spell==29,"Diamondback if Heavy prevents escape");
        Check(Do(slow with {Enemies=[Mob(0x2730,15080,114)]}) is {Spell:7,Point:{} dragon} &&
            Vector2.Distance(dragon,new(114,100))<=7,"Loom inside Dragon under Heavy");
        var pool=Mob(0x1E972A,0,110) with {Targetable=false};
        Check(Do(Scene(21,2,Mob(0x2730,15081),pool with {Pos=new(100,100)})).Kind==Play.Move,
            "escape an existing pool before stopping to interrupt");
        Check(Do(slow with {Enemies=[slow.Enemies[0],pool]}) is {Spell:7,Point:{} dry} &&
            Vector2.Distance(dry,pool.Pos)>=9.8f && Vector2.Distance(dry,slow.Enemies[0].Pos)>=10,
            "avoid ice pools while evading Ram");
        Check(Do(slow with {Enemies=[Mob(0x2731,15064) with {CastPos=slow.Pos}]}).Spell==7,"escape Icefall");
        Check(Do(slow with {Enemies=[Mob(0x2730,15080,106) with {Shape=10,Range=30}]}).Kind==Play.Wait,
            "do not re-enter Dragon's donut");
        Check(Do(slow with {Enemies=[Mob(0x2730)],Ready=[58,1],Status=new(){[1788]=5},Hp=79}).Spell==58,
            "heal Frostbite early");
        foreach (var (stage,id) in new[] {(17,0x1E8D9Bu),(19,0x1EA9F9u),(21,0x1E972Au)})
        {
            var puddle=Mob(id) with {Targetable=false};
            Check(Do(Scene(stage,2,puddle,Mob(0x2728))).Kind==Play.Move,"avoid lingering hazard "+stage);
        }
        Check(Do(Scene(22,1,Mob(0x26FC))).Spell==36,"isolated Needles");
        var grenade=Scene(22,2,Mob(0x26FE,15040),Mob(0x26FC));
        Check(Do(grenade) is {Spell:63,Target:0x26FC},"do not split Needles on boss");
        Check(Do(grenade with {Ready=[63,100]}).Spell==63,"avoid multi-hit attacks on grey grenade");
        var burst=Scene(22,2,Mob(0x26FE,14904),Mob(0x26FD,0,115));
        Check(Do(burst) is {Spell:31,Target:0x26FD},"pull blue bomb to interrupt Burst");
        Check(Do(burst with {Ready=[97,1]}) is {Spell:97,Target:0},"Hydro Pull alternative");
        Check(Do(burst with {Ready=[97,1],LastUse=new(){[97]=29000}}).Kind==Play.Wait,"check the pull landing");
        var stun=Scene(22,2,Mob(0x26FE,14904),Mob(0x26FD,14902));
        Check(Do(stun).Kind==Play.Move && Do(stun with {Pos=new(90,100)}).Kind==Play.Wait,
            "leave Flashthoom and let it resolve");
        Console.WriteLine($"PASS {count} checks for Masked Carnivale stages 12 through 22");
    }
}
