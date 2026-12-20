using System.Numerics;
using static SentinelAzure.Tactics;

namespace SentinelAzure;

// The act controller has first choice of target and damage type. Extend only
// its ordinary attacks. A mechanic, interrupted cast or spell hunt owns its turn.
internal static class Burst
{
    private static bool PhysicalPhase(int stage)=>stage is 17 or 19 or 24 or 25 or 30 or 32;
    private static bool Ordinary(int stage)=>stage is 1 or 2 or 3 or 4 or 9 or 10 or 12 or 13 or 15 or 16
        or 17 or 19 or 20 or 21 or 23 or 24 or 25 or 26 or 28 or 30 or 31 or 32;

    internal static int[] Loadout(StageStrategy plan)
    {
        List<int> list=[..plan.Recommended,24,7,58,13];
        if (PhysicalPhase(plan.Number)) list.AddRange([64,81,105]);
        if (Ordinary(plan.Number))
            list.AddRange([20,12,121,100,90,47,44,104,109,60,124,9,45,63,1]);
        list.AddRange([63,1,17]);
        return list.Distinct().ToArray();
    }

    internal static Intent Movement(Battle b,Intent step)
    {
        if (step.Kind!=Play.Move || step.Point is not {} point || !b.Has(13,14,240,280,564,1107,1344,1345) ||
            !b.Can(7) || b.Since(7)<1700 || b.Has(960,1722) || b.Stage is 7 or 14 ||
            !StageCombatRules.InRange(b.Pos,point,14.9f) || Vector2.Distance(b.Pos,point)<1.5f ||
            Vector2.Distance(point,Center)>(StageCombatRules.SmallArena(b.Stage,b.Act)?15.5f:18.5f))
            return step;
        // Use the encounter solver's destination. Never shorten a teleport
        // across a wall or land inside a second telegraph.
        if (!b.Enemies.Any(e=>e.Cast!=0 && e.Left>0) || b.Enemies.Any(e=>
            StageCombatRules.Hazard(e.BaseId) && Vector2.Distance(e.Pos,point)<7 ||
            e.Cast!=0 && e.Left>0 && e.Range>0 && Unsafe(e,point))) return step;
        return Intent.Cast(7,null,"Loom to the safe position while movement is impaired.",point);
    }

    internal static Intent Choose(Battle b,Intent primary)
    {
        if (primary.Kind==Play.Move) return Movement(b,primary);
        if (primary.Kind is not (Play.Cast or Play.Wait) || primary.Target==0 ||
            !Ordinary(b.Stage) || b.Has(960,1722) || StageCombatRules.MustHold(b) ||
            b.Targets.FirstOrDefault(e=>e.Id==primary.Target) is not {} target ||
            b.Distance(target)>24.7f || b.Mp<1300) return primary;

        bool physical=primary.Spell is 55 or 105 or 15 or 38 or 5;
        bool hydnora=b.Stage==12 && b.Act==2 && target.BaseId==0x271B;
        // The Roselets die to counter damage. Keep cooldowns for Hydnora
        // where every living add can safely be caught by the same attacks.
        if (b.Stage==12 && !hydnora) return primary;
        if (!physical && primary.Spell is not (63 or 1 or 90 or 100)) return primary;
        if (physical && (!PhysicalPhase(b.Stage) || target.Has(1307))) return primary;
        if (!physical && (target.Has(556,2166,3621) || b.Stage==19 || b.Stage==30 &&
            !target.Is(11367,11370,11372) || b.Stage==32 && target.BaseId==16294)) return primary;
        if (b.Stage is 2 or 9 && target.Is(0x25C0,0x25C1,0x25C2,0x25C3,0x25C4,0x2711,0x2712,0x2713,0x2714,0x2715))
            return primary;

        // Keep the next global available for the interrupt or a required
        // movement. Never fill the time before a hostile cast with a long cast.
        if (b.Enemies.Any(e=>e.Cast!=0 && (e.Interruptible || e.Left is >0 and <2.6f))) return primary;
        bool window=primary.Kind==Play.Cast;
        bool durable=target.Hp>=28 && (target.MaxHp==0 || target.CurrentHp>=6000);
        bool boosted=b.Has(1716) || b.Since(12)<3200;
        bool protectedAdds=b.Stage==20 && b.Act==3 || b.Enemies.Any(e=>e.BaseId==0x272E ||
            e.Id!=target.Id && e.Has(3,926,1348,1363,1596));
        bool splash=!protectedAdds && (hydnora || b.Stage is 1 or 3 or 4 or 10 or 13 or 16 or 20 or 21 or 23 or 26 or 28 or 31 ||
            b.Targets.Length==1 && b.Stage is not (15 or 17 or 19 or 30));
        float distance=b.Distance(target);
        Intent? Try(int n)
        {
            if (!b.Can(n) || b.Since(n)<1300) return null;
            var hit=Attack(b,target,n);
            return hit.Kind==Play.Cast?hit:null;
        }
        if (physical)
        {
            if (!window || distance>2.75f || !b.Can(81)) return primary;
            if (b.Can(64) && !b.Has(880) && b.Since(64)>7000 && durable)
                return Intent.Cast(64,null,"Whistle before Triple Trident.");
            return Try(81)??primary;
        }
        bool fresh=durable && b.Can(121) && !target.Has(3643) && b.Since(121)>b.Elapsed;
        bool breath=durable && splash && b.Can(109) && distance<9.6f &&
            target.Status.GetValueOrDefault(3712u)<3 && b.Since(109)>57000;
        bool song=durable && b.Can(9) && !b.Can(104) && b.Since(104)>60000 &&
            target.Status.GetValueOrDefault(1714u)<3 && b.Since(9)>28000;
        if (durable && !target.Has(1717) && b.Since(20)>55000 && Try(20) is {} debuff) return debuff;

        // Abilities with no cast time can be woven between global cooldowns.
        if (splash && (!window || !boosted))
        {
            foreach (var n in new[]{104,124,47,44,45})
                if (Try(n) is {} instant) return instant;
        }
        if (!window) return primary;
        int heavy=fresh?121:breath?109:b.Can(100)?100:song?9:0;
        if (heavy!=0)
        {
            if (!boosted && b.Can(12) && b.Since(12)>6500 && durable)
                return Intent.Cast(12,null,"Bristle before a high-potency spell.");
            if (Try(heavy) is {} hit) return hit;
        }
        if (Try(90) is {} rose) return rose;
        if (splash && Try(60) is {} hammer) return hammer;
        if (hydnora && splash && Try(97) is {} water) return water;
        return primary;
    }
}
