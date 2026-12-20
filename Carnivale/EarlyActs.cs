using System.Numerics;
using static SentinelAzure.Tactics;

namespace SentinelAzure;

// Stages 1–10, ordinary clears. Enemy and cast IDs are per encounter.
// Every decision uses the latest actors and statuses, including after a retry.
internal static class EarlyActs
{
    internal static StageStrategy Plan(StageStrategy guide) => guide.Number switch
    {
        1 => guide with { Required=[[1,63]], Recommended=[33,92,97,11,53,58,13] },
        2 => guide with { Required=[[1],[53,10,63,50,17,19,2,11,33,52]],
            Recommended=[63,50,52,33,11,19,2,53,10,24,58,13] },
        3 => guide with { Required=[[24],[1]], Recommended=[97,58,13,108] },
        4 => guide with { Required=[[24],[1,53,10,63]],
            Recommended=[53,10,19,2,11,33,92,73,58,13,108] },
        5 => guide with { Required=[[36,42]], Recommended=[36,42,58,13,108] },
        6 => guide with { Required=[[53,10,63,1]], Recommended=[53,10,63,1,24,58,13,108] },
        7 => guide with { Required=[[31],[63,1,24]], Recommended=[63,1,24,58,13,108] },
        8 => guide with { Required=[[24],[63,1]], Recommended=[63,1,58,13,108] },
        9 => guide with { Required=[[24],[1],[53,10,63,50,17,19,2,11,33,52]],
            Recommended=[63,50,52,33,11,19,2,53,10,58,13,108] },
        10 => guide with { Required=[[24],[63,1]], Recommended=[63,1,58,13,108] },
        _ => guide
    };

    internal static Intent Decide(Battle b)
    {
        if (b.Stage is <1 or >10) return Intent.Pause("No early-stage strategy for this encounter.");
        // These acts deliberately stand in a blind or must use cover before
        // dealing damage. Normal dodge and attack selection would break them.
        if (b.Stage==6) return Eyes(b);
        if (b.Stage==7) return Slimes(b);

        Intent? interrupt=b.Stage switch
        {
            2 or 9 => Interrupt(b,14265),
            3 => Interrupt(b,14365,14364),
            4 => Interrupt(b,14369),
            8 => Interrupt(b,14680),
            10 => Interrupt(b,14724,14719,14720,14721),
            _ => null
        };
        if (interrupt!=null) return interrupt.Value;
        if (b.Stage is 3 or 9 && EscapePool(b) is {} escape) return escape;
        if (Dodge(b) is {} dodge) return dodge;
        if (Heal(b,b.Stage==4?70:55) is {} heal) return heal;
        var foes=b.Targets;
        if (foes.Length==0) return Intent.Wait("Waiting for the next enemy.");
        return b.Stage switch
        {
            1 => Pack(b,foes,0x25BE),
            2 or 9 => Puddings(b,foes),
            3 => Attack(b,foes.FirstOrDefault(e=>e.Is(0x25D4))??b.Boss!,1,97),
            4 => Swords(b,foes),
            5 => Turtles(b,foes),
            8 => BombChain(b,foes),
            10 => Attack(b,b.Boss!,63,1),
            _ => Intent.Wait("Waiting for the next act.")
        };
    }

    private static Intent? EscapePool(Battle b)
    {
        var pool=b.Enemies.Where(e=>e.Is(0x1E8FEA,0x1E9C9D)).MinBy(e=>Vector2.DistanceSquared(b.Pos,e.Pos));
        if (pool==null || Vector2.Distance(b.Pos,pool.Pos)>(pool.BaseId==0x1E8FEA?6.5f:4.5f)) return null;
        var away=b.Pos-pool.Pos;
        if (away.LengthSquared()<.01f) away=Center-pool.Pos;
        if (away.LengthSquared()<.01f) away=Vector2.UnitX;
        var goal=pool.Pos+Unit(away)*8;
        if (Vector2.Distance(goal,Center)>19) goal=pool.Pos+Unit(Center-pool.Pos)*8;
        return Intent.Move(goal,"Leave the lingering damage pool.");
    }

    private static Intent Pack(Battle b,Foe[] foes,uint priority)
    {
        var target=foes.FirstOrDefault(e=>e.Is(priority))??foes.MinBy(e=>e.Hp)!;
        if (foes.Length>1 && foes.All(e=>b.Distance(e)<5.8f))
        {
            if (b.Can(92) && foes.All(e=>e.Status.GetValueOrDefault(1731u)>2.6f))
                return Intent.Cast(92,null,"Shatter the frozen pack.");
            if (b.Can(33) && foes.All(e=>!e.Has(1731)))
                return Intent.Cast(33,null,"Freeze the grouped enemies.");
            if (b.Stage==1 && b.Pick(97,11)>0)
                return Intent.Cast(b.Pick(97,11),null,"Hit the pack together.");
        }
        if (target.Is(0x25C8)) return Attack(b,target,19,2,53,10,63,1);
        return Attack(b,target,53,10,63,1);
    }

    private static Intent Puddings(Battle b,Foe[] foes)
    {
        // Stages 2 and 9 use the same six weaknesses but different BNpcBase rows.
        // Every listed fallback is magic. Each avoids the target's strong element.
        var add=foes.Where(e=>e.Is(0x25C0,0x25C1,0x25C2,0x25C3,0x25C4,0x25C5,
            0x2711,0x2712,0x2713,0x2714,0x2715,0x2716)).OrderBy(e=>e.Hp)
            .ThenBy(e=>e.Id).FirstOrDefault();
        if (add==null) return Attack(b,b.Boss!,63,53,10,1,17);
        return add.BaseId switch
        {
            0x25C0 or 0x2711 => Attack(b,add,63,50,1,53,10,17),
            0x25C1 or 0x2712 => Attack(b,add,19,2,1,63,53,17),
            0x25C2 or 0x2713 => Attack(b,add,52,33,1,53,10,17),
            0x25C3 or 0x2714 => Attack(b,add,1,63,53,10,17),
            0x25C4 or 0x2715 => Attack(b,add,11,1,63,17),
            _ => Attack(b,add,53,10,63,50,17,19,2,11,33,52)
        };
    }

    private static Intent Swords(Battle b,Foe[] foes)
    {
        if (b.Act==1) return Pack(b,foes,0x25C8);
        if (b.Has(18) && b.Can(73)) return Intent.Cast(73,null,"Cleanse the beetles' poison.");
        var beetle=foes.FirstOrDefault(e=>e.Is(0x25D6));
        if (beetle!=null && b.Can(11) && b.Distance(beetle)<5.8f)
            return Intent.Cast(11,null,"Clear the beetles with earth damage.");
        return Attack(b,foes.FirstOrDefault(e=>e.Is(0x25D5))??b.Boss!,53,10,63,1);
    }

    private static Intent Turtles(Battle b,Foe[] foes)
    {
        // 1738 is the blue magic Doom debuff. Leave afflicted turtles alone.
        var turtle=foes.Where(e=>e.Is(0x25CC) && !e.Has(1738)).MinBy(b.Distance);
        if (turtle==null) return Intent.Wait("Waiting for Doom to expire.");
        if (b.Can(42) && (b.Distance(turtle)>3.8f || !b.Can(36)))
            return Attack(b,turtle,42);
        if (b.Can(36))
        {
            if (b.Distance(turtle)>3.8f)
                return Intent.Move(turtle.Pos+Unit(b.Pos-turtle.Pos)*(turtle.Radius+2.5f),
                    "Move into 1000 Needles range.");
            return Intent.Cast(36,null,"Bypass the turtle's defense with fixed damage.");
        }
        return Intent.Wait("Waiting for fixed damage or Doom.");
    }

    private static Intent Eyes(Battle b)
    {
        var foes=b.Targets;
        var plant=foes.Where(e=>e.Is(0x2700,0x2701)).MinBy(b.Distance);
        var threat=foes.Where(e=>!e.Is(0x2700,0x2701)).OrderByDescending(e=>e.Is(0x25CE))
            .ThenBy(e=>e.Hp).ThenBy(b.Distance).FirstOrDefault();
        var gaze=b.Enemies.Where(e=>e.Casting(14691,14692,14694)).MinBy(e=>e.Left);
        float blind=b.Status.GetValueOrDefault(571u);
        if (gaze!=null && blind<=gaze.Left+.3f && gaze.Left<=2.5f)
        {
            Vector2 away=Vector2.Zero;
            foreach (var e in b.Enemies.Where(e=>e.Casting(14691,14692,14694) && e.Left<=2.5f))
                away+=Unit(b.Pos-e.Pos);
            if (away.LengthSquared()<.01f) away=Unit(b.Pos-gaze.Pos);
            return Intent.Face(b.Pos+Unit(away)*10,"Look away until the gaze resolves.");
        }
        if (blind<=0 && threat!=null && plant!=null)
        {
            var twirl=foes.Where(e=>e.Casting(14693)).MinBy(b.Distance);
            if (twirl!=null) return b.Distance(twirl)>5.6f
                ? Intent.Move(twirl.Pos,"Step into Teary Twirl for Blind.")
                : Intent.Wait("Stay in Teary Twirl until Blind applies.");
            if (!b.InCombat)
            {
                if (b.Distance(plant)>4) return Intent.Move(plant.Pos,"Approach the mandragora first.");
                return Attack(b,plant,24,1,63,10,53);
            }
        }
        if (Heal(b,60) is {} heal && (blind<=0 || heal.Spell!=73)) return heal;
        if (b.Act==1 && (threat??plant) is {} target && AcrossDiamond(b.Pos,target.Pos))
        {
            // Arena layout 1 has a rotated 10-yalm square over the center.
            float side=b.Pos.X<100?-1:1;
            return Intent.Move(new(100+side*11,target.Pos.Y<100?91:109),"Move around the central screen.");
        }
        if (threat!=null) return Attack(b,threat,53,10,63,1);
        return plant==null?Intent.Wait("Waiting for the next eye."):Attack(b,plant,53,10,63,1);
    }

    private static bool AcrossDiamond(Vector2 a,Vector2 b)
    {
        // In this arena the screen is |x-100| + |z-100| <= sqrt(50).
        // Check the two axis crossings where the segment can be closest.
        a-=Center;
        b-=Center;
        var d=b-a;
        return (a.X*b.X<=0 && Math.Abs(d.X)>.01f && Math.Abs(a.Y-d.Y*a.X/d.X)<7.4f) ||
            (a.Y*b.Y<=0 && Math.Abs(d.Y)>.01f && Math.Abs(a.X-d.X*a.Y/d.Y)<7.4f);
    }

    private static Intent BombChain(Battle b,Foe[] foes)
    {
        var boss=foes.FirstOrDefault(e=>e.Is(0x270B));
        if (boss!=null && (!b.InCombat || boss.Hp==100 && boss.Cast==0))
            return Attack(b,boss,63,1) with {Reason="Engage Progenitrix before triggering the chain."};
        var cherry=foes.Where(e=>e.Is(0x2708,0x270C)).MinBy(e=>Vector2.DistanceSquared(e.Pos,Center));
        bool central=cherry!=null && Vector2.Distance(cherry.Pos,Center)<4;
        if (cherry!=null && (boss==null || central && !boss.Has(1731,1758)))
        {
            if (!central)
            {
                // The side cherries are behind the L-shaped screens. Shoot
                // up the outside lane once Burst no longer needs attention.
                Vector2 flank=new(cherry.Pos.X<100?79:121,102);
                if (Vector2.Distance(b.Pos,flank)>1)
                    return Intent.Move(flank,"Get a clear shot around the side screen.");
                return Attack(b,cherry,63,1,24);
            }
            // The center cherry starts the chain. Attack from the open south
            // lane so neither the cherry nor its adjacent snolls can reach us.
            if (Vector2.Distance(b.Pos,cherry.Pos)<11.5f ||
                foes.Any(e=>e.Is(0x2709,0x270A,0x270D) && b.Distance(e)<6.5f))
                return Intent.Move(new(100,114),"Back away from the chain reaction.");
            return Attack(b,cherry,63,1,24);
        }
        if (boss!=null) return Attack(b,boss,63,1);
        return Intent.Wait("Waiting for the explosions to resolve.");
    }

    private static Intent Slimes(Battle b)
    {
        var slimes=b.Targets.Where(e=>e.Is(0x2703,0x2705,0x2707)).ToArray();
        if (b.Act==3) return Nodes(b,slimes);
        if (slimes.Length==0) return Intent.Wait("Waiting for the slime explosions.");
        if (Heal(b,55) is {} heal) return heal;
        if (b.Act==1) return Detonate(b,slimes[0]);
        // Each quadrant has its own sprite, pillar and slime. Pull past
        // the side of the diamond, never straight through its center.
        var sprites=b.Enemies.Where(e=>e.Is(0x2704)).ToArray();
        if (sprites.Length==0) return Detonate(b,slimes[0]);
        foreach (var sprite in sprites.OrderBy(e=>e.Id))
        {
            Vector2 side=new(Math.Sign(sprite.Pos.X-100),Math.Sign(sprite.Pos.Y-100));
            var slime=slimes.Where(s=>(s.Pos.X-100)*side.X>0 &&
                (s.Pos.Y-100)*side.Y>0).MinBy(s=>Vector2.DistanceSquared(sprite.Pos,s.Pos));
            if (slime==null) continue;
            float gap=Vector2.Distance(sprite.Pos,slime.Pos);
            if (gap<=7.2f) return Detonate(b,slime);
            Vector2 pull=Center+side*new Vector2(6.7f,15);
            if (Vector2.Distance(b.Pos,pull)>.75f)
                return Intent.Move(pull,"Line up Sticky Tongue beside the sprite's pillar.");
            return Pull(b,slime);
        }
        return Intent.Pause("A slime has left its sprite's quadrant. Check their positions.");
    }

    private static Intent Pull(Battle b,Foe slime)
    {
        if (b.Since(31)<1200 || !b.Can(31)) return Intent.Wait("Waiting for the slime to finish moving.");
        return Intent.Cast(31,slime,"Draw the lava slime into position without damaging it.");
    }

    private static Intent Detonate(Battle b,Foe slime)
    {
        if (Vector2.Distance(b.Pos,slime.Pos)<9)
        {
            // After the last sprite or node dies there may be unused slimes
            // close to center. Back into the opposite lane before cleanup.
            var retreat=Vector2.Distance(Center,slime.Pos)>=10 ? Center
                : new Vector2(100,slime.Pos.Y<=100?112:88);
            return Intent.Move(retreat,"Leave the slime's blast radius.");
        }
        if (b.Since(31)<1200) return Intent.Wait("Confirming the slime's position.");
        return Intent.Cast(b.Pick(63,1,24),slime,"Detonate the positioned slime from range.");
    }

    private static Intent Nodes(Battle b,Foe[] slimes)
    {
        // AOZArrangement 11 and w1tz planmap. The two L-shaped walls stop
        // Low Voltage and the instant retaliation when a node dies. The open
        // lane between them permits a shot north while both nodes are hidden.
        Vector2 shelter=new(100,99.5f), forward=new(100,86);
        bool covered=Vector2.Distance(b.Pos,shelter)<=.75f;
        var nodes=b.Enemies.Where(e=>e.Is(0x2706)).ToArray();
        var primed=slimes.FirstOrDefault(e=>e.Pos.Y<91 && Math.Abs(e.Pos.X-100)<2);
        if (nodes.Any(e=>e.Casting(14710) && e.Left<5.5f) || primed!=null || slimes.Length==0)
        {
            if (!covered) return Intent.Move(shelter,"Hide behind the barricades for both tower blasts.");
            if (primed!=null) return Detonate(b,primed);
            return Intent.Wait("Hold cover while the nodes resolve Low Voltage.");
        }
        if (nodes.Length==0)
            return slimes.Length<=3 && b.LastUse.ContainsKey(31)
                ? Detonate(b,slimes[0]) : Intent.Wait("Confirming both towers before moving slimes.");
        if (b.Since(31)<1200) return Intent.Wait("Waiting for Sticky Tongue to resolve.");
        var staged=slimes.Where(s=>Math.Abs(s.Pos.X-100)<3.5f).MinBy(s=>s.Pos.Y);
        if (staged!=null)
        {
            if (Vector2.Distance(b.Pos,forward)>.7f)
                return Intent.Move(forward,"Move up the center lane between the nodes.");
            return Pull(b,staged);
        }
        if (!covered) return Intent.Move(shelter,"Line up a slime behind the barricades.");
        return Pull(b,slimes.MinBy(b.Distance)!);
    }
}
