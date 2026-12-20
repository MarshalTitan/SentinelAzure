using System.Numerics;

namespace SentinelAzure;

internal static class EarlyActTests
{
    internal static void Run()
    {
        static void Check(bool test,string reason)
        {
            if (!test) throw new InvalidDataException("Early Carnivale acts — "+reason);
        }
        static Foe Enemy(uint type,float x=100,float z=96,uint cast=0) =>
            new() { BaseId=type,Id=type,Pos=new(x,z),Cast=cast,Left=2,MaxHp=1000 };
        static Battle Frame(int stage,int act,params Foe[] enemies) =>
            new() { Stage=stage,Act=act,Enemies=enemies,InCombat=true,Now=30000,
                Ready=[1,2,10,11,13,19,24,31,33,36,42,52,53,58,63,92,97] };
        static Intent PlayAct(Battle b)=>EarlyActs.Decide(b);
        static Vector2 Walk(Intent i)
        {
            if (i.Kind!=Play.Move || i.Point is not {} p) throw new InvalidDataException(i.Reason);
            Check(Vector2.Distance(p,new(100,100))<25,"movement stays inside the arena");
            return p;
        }

        for (int stage=1;stage<=10;stage++)
        {
            var guide=EarlyActs.Plan(AzureStages.Find(stage)!);
            Check(guide.Required.Length>0 && guide.Required.All(group=>group.Length>0),"spell plan "+stage);
            Check(PlayAct(Frame(stage,1)).Kind==Play.Wait,"missing actors never imply a clear "+stage);
        }

        var pack=Frame(1,1,Enemy(0x25BE),Enemy(0x25BD,102));
        Check(PlayAct(pack).Spell==33,"freeze grouped slimes");
        pack.Enemies[0].Status[1731]=9;
        Check(PlayAct(pack).Spell!=92,"avoid shattering a partially frozen pack");
        pack.Enemies[1].Status[1731]=9;
        Check(PlayAct(pack).Spell==92,"shatter a verified freeze");

        // Stage 9 uses the same six elements in its own spawn table.
        int[] elements=[63,19,52,1,11,53];
        for (uint i=0;i<6;i++)
        {
            var pudding=Frame(2,i%2==0?1:2,Enemy(0x25C0+i));
            Check(PlayAct(pudding).Spell==elements[i],"elemental pudding "+i);
            var boss=Enemy(0x242D) with {MaxHp=90000};
            var adds=Frame(9,1,boss,Enemy(0x2711+i));
            Check(PlayAct(adds).Spell==elements[i],"prioritize elemental add "+i);
        }
        Check(PlayAct(Frame(2,2,Enemy(0x25C5)) with {Ready=[1,17]}).Spell==17,"avoid resisted water");

        var golem=Frame(3,1,Enemy(0x25D4,cast:14365));
        Check(PlayAct(golem).Spell==24,"interrupt Obliterate");
        var cone=Enemy(0x25D4,cast:14363) with { Shape=13,Range=14 };
        Check(PlayAct(Frame(3,1,cone)).Kind==Play.Move,"leave Boulder Clap");
        Check(PlayAct(Frame(3,1,Enemy(0x25D4))).Spell==1,"water against Zipacna");

        Check(PlayAct(Frame(4,1,Enemy(0x25D2))).Spell==53,"lightning against bats");
        Check(PlayAct(Frame(4,1,Enemy(0x25C8))).Spell==19,"fire against wolves");
        Check(PlayAct(Frame(4,2,Enemy(0x25D5,cast:14369),Enemy(0x25D6))).Spell==24,
            "interrupt the field before clearing beetles");
        var line=Enemy(0x25D5,cast:14366) with { Shape=4,Range=75,Width=2 };
        Check(PlayAct(Frame(4,2,line)).Kind==Play.Move,"sidestep long Grand Strike");

        var turtle=Enemy(0x25CC,100,86) with { Radius=5 };
        Check(PlayAct(Frame(5,1,turtle)).Spell==42,"use Doom from range");
        Check(PlayAct(Frame(5,1,turtle) with {Ready=[36]}).Kind==Play.Move,"approach for 1000 Needles");
        Check(PlayAct(Frame(5,1,turtle with {Pos=new(100,93)})).Spell==36,"fixed damage in range");
        turtle.Status[1738]=5;
        Check(PlayAct(Frame(5,1,turtle)).Kind==Play.Wait,"let Doom resolve");

        var eyes=Frame(6,2,Enemy(0x26FF,cast:14691),Enemy(0x2701,100,104),Enemy(0x25CE));
        var turn=PlayAct(eyes);
        Check(turn.Kind==Play.Face && turn.Point?.Y>100,"face away from unprotected gaze");
        eyes.Status[571]=10;
        Check(PlayAct(eyes).Target==0x25CE,"keep the mandragora alive while blind");
        var twirl=Frame(6,1,Enemy(0x25CD),Enemy(0x2700,94,106,14693));
        Check(Walk(PlayAct(twirl))==new Vector2(94,106),"seek Teary Twirl");
        Check(PlayAct(twirl with {Pos=new(94,107)}).Kind==Play.Wait,"stay for Blind");

        var tutorial=Frame(7,1,Enemy(0x2703,100,92),Enemy(0x2702,106,92));
        var retreat=Walk(PlayAct(tutorial));
        Check(PlayAct(tutorial with {Pos=retreat}).Target==0x2703,"detonate the tutorial slime from range");
        foreach (int x in new[] {-1,1})
        foreach (int z in new[] {-1,1})
        {
            var pair=Frame(7,2,Enemy(0x2705,100+4*x,100+4*z),Enemy(0x2704,100+12*x,100+12*z));
            var pull=Walk(PlayAct(pair));
            Check(PlayAct(pair with {Pos=pull}).Spell==31,"draw the slime around the pillar");
            pair.Enemies[0]=pair.Enemies[0] with {Pos=pull};
            var safe=Walk(PlayAct(pair with {Pos=pull}));
            Check(PlayAct(pair with {Pos=safe}).Spell==63,"detonate outside slime radius");
        }
        var node=Enemy(0x2706,90,88) with { Targetable=false, Radius=5 };
        var puzzle=Frame(7,3,node,node with {Id=2,Pos=new(110,88)},Enemy(0x2707,94,98));
        Check(PlayAct(puzzle).Spell==31,"stage a slime in the central corridor");
        puzzle.Enemies[2]=Enemy(0x2707,98,99);
        var lane=Walk(PlayAct(puzzle));
        Check(lane.Y<90 && PlayAct(puzzle with {Pos=lane}).Spell==31,"draw it between both nodes");
        puzzle.Enemies[0]=node with {Cast=14710,Left=3};
        var cover=Walk(PlayAct(puzzle with {Pos=lane}));
        Check(cover.Y>95 && PlayAct(puzzle with {Pos=cover}).Kind==Play.Wait,"hold cover during Low Voltage");
        puzzle.Enemies[2]=Enemy(0x2707,100,88);
        Check(PlayAct(puzzle with {Pos=lane}).Kind==Play.Move,"avoid the terminal tower blast");
        Check(PlayAct(puzzle with {Pos=cover}).Target==0x2707,"shoot north through the gap from cover");
        var cleanup=Frame(7,3,Enemy(0x2707,94,98));
        Check(PlayAct(cleanup).Kind==Play.Wait,"avoid premature shots during entry");
        cleanup.LastUse[31]=1000;
        var away=Walk(PlayAct(cleanup));
        Check(PlayAct(cleanup with {Pos=away}).Spell==63,"clear spare slimes after both towers fall");

        var cherry=Enemy(0x2708,100,100);
        var chain=Frame(8,1,cherry,Enemy(0x270A));
        var back=Walk(PlayAct(chain));
        Check(PlayAct(chain with {Pos=back}).Target==cherry.Id,"trigger the first chain from safety");
        var bossBomb=Enemy(0x270B,100,86) with {Radius=3.75f};
        var second=Frame(8,2,bossBomb,Enemy(0x270C,100,100)) with {Pos=back};
        Check(PlayAct(second).Target==bossBomb.Id,"engage Progenitrix first");
        second.Enemies[0]=bossBomb with {Hp=95};
        Check(PlayAct(second).Target==0x270C,"freeze the engaged boss");
        second.Enemies[0]=bossBomb with {Cast=14680};
        Check(PlayAct(second).Spell==24,"interrupt Burst");

        var pool=Enemy(0x1E9C9D,100,100) with { Targetable=false };
        Check(PlayAct(Frame(9,1,pool,Enemy(0x242D))).Kind==Play.Move,"leave Dark's lingering pool");
        Check(PlayAct(Frame(9,1,Enemy(0x242D,cast:14265),Enemy(0x2711))).Spell==24,
            "interrupt Golden Tongue even with live adds");
        foreach (uint cast in new uint[] {14719,14720,14721,14724})
            Check(PlayAct(Frame(10,1,Enemy(0x2717,cast:cast))).Spell==24,"interrupt Crom Dubh "+cast);
        var cloud=Enemy(0x2717,cast:14722) with {Shape=2,Range=6,CastPos=new(100,100)};
        Check(PlayAct(Frame(10,1,cloud)).Kind==Play.Move,"leave Cloudcover");
    }
}
