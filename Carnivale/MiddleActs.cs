using System.Numerics;
using static SentinelAzure.Tactics;

namespace SentinelAzure;

// AOZContent and Action rows, Blue Academy stages 12-22 and the encounter
// IDs and barrier positions documented by BossMod's MaskedCarnivale modules.
internal static class MiddleActs
{
    internal static StageStrategy Plan(StageStrategy guide)
    {
        StageStrategy Use(int[][] required, params int[] recommended) =>
            guide with { Required=required, Recommended=recommended };
        return guide.Number switch
        {
            12 => Use(guide.Required,1,19,16,58,13,24,29,7,20,12,121,104,109,100,
                47,124,45,44,60,63,97,49,17,23,9,90,69,108),
            13 => Use([[24,28,69,19,23,83],[1,63]],24,33,92,63,58),
            14 => Use([[7,29],[1,63]],7,29,63,58,73),
            15 => Use([[24],[18],[1,63]],33,92,11,58),
            16 => Use([[29,7],[63,1,74]],7,29,74,63,18,58),
            17 => Use([[55,15,105],[63,1,74]],55,74,24,33,92,58),
            18 => Use([[63,1]],33,92,63,58),
            19 => Use([[55,15,105],[37]],55,24,73,58),
            20 => Use([[29],[24,28],[63,1,74]],24,63,58,13,90,30),
            21 => Use([[24,28],[19,2,45],[1,63]],7,29,24,19,2,45,63,58,13),
            22 => Use([[31,97],[36,12],[1,63]],31,97,36,12,90,63,58),
            _ => guide
        };
    }

    internal static Intent Decide(Battle b)
    {
        if (b.Has(1722)) return Intent.Wait("Holding Diamondback.");
        if (b.Stage is 14 or 16 or 21 && b.Since(7)<1700)
            return Intent.Wait("Let Loom finish before moving.");
        return b.Stage switch
        {
            12 => Plants(b), 13 => Carmilla(b), 14 => Jams(b),
            15 => Node(b), 16 => Bulls(b), 17 => Claws(b),
            18 => Kegs(b), 19 => Rebekkah(b), 20 => Typhon(b),
            21 => Chimera(b), 22 => Grenades(b),
            _ => Intent.Pause("No matching Carnivale stage.")
        };
    }

    private static Foe? Enemy(Battle b,params uint[] ids) => b.Targets
        .Where(x=>x.Is(ids)).OrderBy(b.Distance).ThenBy(x=>x.Id).FirstOrDefault();
    private static Foe? Casting(Battle b,params uint[] ids) => b.Enemies
        .Where(x=>x.Casting(ids)).OrderBy(x=>x.Left).FirstOrDefault();
    private static Intent Waiting => Intent.Wait("Waiting for the next opponent.");
    private static Intent Away(Battle b,Foe caster) =>
        Intent.Face(b.Pos+Unit(b.Pos-caster.Pos)*10,"Look away from the gaze.");
    private static Intent Close(Battle b,Foe f,string reason) =>
        Intent.Move(Safe(f.Pos+Unit(b.Pos-f.Pos)*2,15),reason);
    private static Intent? Inside(Battle b,Foe? caster,float radius) =>
        caster!=null && Vector2.Distance(b.Pos,caster.Pos)>radius
            ? Close(b,caster,"Move inside the ring.") : null;
    private static bool Heavy(Battle b)=>b.Has(14,240,1107,1141,1344,1595,1796);
    private static bool CanLoom(Battle b)=>b.Can(7) && b.Mp>=200;
    private static bool CanShield(Battle b)=>b.Can(29) && b.Mp>=3000 && b.Since(29)>2500;

    // Bad Breath has a short cone and a two-second cast. Never walk into
    // an attack or hit protected adds to try to land a late interrupt.
    private static Intent? StopCast(Battle b,params uint[] actions)
    {
        if (Interrupt(b,actions) is {} interrupt) return interrupt;
        if (!b.Can(28) || b.Enemies.Any(x=>x.Is(0x272E,0x26FA))) return null;
        var caster=b.Targets.Where(x=>x.Casting(actions) && x.Left>2.3f && b.Distance(x)<7.8f)
            .OrderBy(x=>x.Left).FirstOrDefault();
        return caster==null?null:Attack(b,caster,28);
    }

    private static Intent Stun(Battle b,Foe f)
    {
        if (b.Can(23) && b.Distance(f)<3.8f) return Attack(b,f,23);
        if (b.Can(19) && Vector2.Distance(b.Pos,f.Pos)<24.8f) return Attack(b,f,19);
        if (b.Can(83) && b.Distance(f)<19.8f)
            return Intent.Cast(83,f,"Stun with Tatami-gaeshi.");
        if (b.Can(69)) return Attack(b,f,69);
        if (b.Can(19) || b.Can(83) || b.Can(23)) return Close(b,f,"Get in range to stun the caster.");
        return Intent.Wait("Waiting for the stun.");
    }

    // An active floor effect persists after its cast disappears. Include its
    // footprint in the same search as overlapping incoming telegraphs.
    private static Intent? Evade(Battle b,uint pool,uint source,float radius)
    {
        if (!b.Enemies.Any(e=>e.BaseId==pool)) return Dodge(b);
        var hazards=b.Enemies.Select(e=>e.BaseId!=pool ? e :
            e with {Cast=source,CastPos=e.Pos,Left=1,Range=radius,Shape=2}).ToArray();
        return Dodge(b with {Enemies=hazards});
    }

    // Never substitute a cleave, splash, counterattack or reflected damage type.
    private static Intent Single(Battle b,Foe f,bool physical=false) => physical
        ? Attack(b,f,55,105,15) : Attack(b,f,90,100,63,1,74);

    private static Intent? Freeze(Battle b,Foe f)
    {
        if (!b.Can(92) || b.Distance(f)>5.7f) return null;
        if (f.Status.Any(p=>(p.Key is 1 or 610 or 1731) && (p.Value>2.5f || p.Value<=0)))
            return Intent.Cast(92,null,"Shatter the immobilized target.");
        if (b.Can(33) && b.Since(33)>5000 && !f.Has(1731))
            return Intent.Cast(33,null,"Freeze nearby opponents.");
        return null;
    }

    private static Intent StopFumes(Battle b,Foe boss)
    {
        // Fumes fills the arena. Only use a silence if the live bar permits
        // it. Save the other stuns for this cast to avoid building resistance.
        if (boss.Interruptible && b.Since(24)>3000 && b.Can(24) && b.Distance(boss)<24.8f)
            return Attack(b,boss,24);
        if (boss.Left<=3 && CanShield(b))
            return Intent.Cast(29,null,"Mitigating Inflammable Fumes with Diamondback.");
        if (boss.Left<=2.25f)
            return Heal(b,85)??Intent.Wait("Waiting for Inflammable Fumes to resolve.");
        if (b.Since(19)<2500 || b.Since(23)<2500 || b.Since(83)<2500 || b.Since(69)<3500)
            return Intent.Wait("Checking that the stun stopped Inflammable Fumes.");
        if (b.Can(69) && boss.Left>3.5f && b.Distance(boss)<24.8f &&
            (b.Since(19)<9000 || b.Since(23)<9000 || b.Since(83)<9000))
            return Attack(b,boss,69);
        return Stun(b,boss);
    }

    private static Intent Plants(Battle b)
    {
        var boss=Enemy(b,0x271B);
        var plant=Enemy(b,0x271A,0x271C);
        if (Dodge(b) is {} dodge) return dodge;
        if (boss?.Cast==14753) return StopFumes(b,boss);
        if (boss==null && plant==null) return Waiting;
        bool spores=boss?.Cast==14752;
        bool shield=b.Has(1720,3631,1724);
        bool fading=spores && shield && !b.Status.Any(s=>s.Key is 1720 or 3631 or 1724 &&
            (s.Value<=0 || s.Value>boss!.Left+2));
        if ((plant!=null || spores) && (!shield || fading))
        {
            if (b.Since(16)<2400 || b.Since(107)<2400 || b.Since(49)<800)
                return Intent.Wait("Waiting for the damage shield to take effect.");
            int counter=spores || b.Act==2 ? b.Pick(49,16,107) : b.Pick(16,107,49);
            if (counter>0 && b.Since(16)>4500 && b.Since(107)>4500 && b.Since(49)>4500)
                return Intent.Cast(counter,null,"Countering the Roselets' seed volleys.");
        }
        if (Heal(b,68) is {} heal) return heal;
        if (boss==null)
        {
            // One ranged pull brings the pack into combat. Seedvolley is
            // instant and single-target. Running from plant to plant just
            // spends the shield duration and interrupts our own spells.
            if (plant==null) return Waiting;
            if (b.InCombat && shield && (b.Since(45)<3000 || b.Since(19)<4200 ||
                b.Since(44)<3000 || b.Since(63)<3500 || b.Since(1)<4200))
                return Intent.Wait("Letting the shield counter Seedvolley.");
            if (b.Distance(plant)>24.5f)
                return Intent.Move(Safe(plant.Pos+Unit(b.Pos-plant.Pos)*18,18),"Closing to ranged pull distance.");
            return b.InCombat ? Attack(b,plant,45,44,63,1) : Attack(b,plant,45,19,44,63,1);
        }
        if (!b.InCombat && b.Distance(boss)>9)
            return Intent.Move(Safe(boss.Pos+Unit(b.Pos-boss.Pos)*(boss.Radius+5),17),"Approaching Hydnora for the opening burst.");
        if (b.Mp<1400 && b.Can(17)) return Attack(b,boss,17);
        return Attack(b,boss,1,63);
    }

    private static Intent Carmilla(Battle b)
    {
        if (Casting(b,14951) is {} gaze) return Away(b,gaze);
        if (StopCast(b,15045) is {} stop) return stop;
        if (Inside(b,Casting(b,14887),8.5f) is {} ring) return ring;
        if (Dodge(b) is {} dodge) return dodge;
        if (Enemy(b,0x26F7) is {} add)
        {
            if (add.Cast==15045 && b.Pick(23,19,69,83)>0) return Stun(b,add);
            return Single(b,add);
        }
        if (Heal(b) is {} heal) return heal;
        if (Enemy(b,0x26F6) is {} statue && Freeze(b,statue) is {} kill) return kill;
        var foe=Enemy(b,0x26F8,0x26F5,0x26F6);
        return foe==null ? Waiting : Attack(b,foe,90,63,1);
    }

    // Stage 14 has two L-shaped screens in act one and a seven-yalm
    // diamond in act two. Require an unobstructed route to the hiding spot.
    private static bool Crosses(Vector2 a,Vector2 b,Vector2 c,Vector2 d)
    {
        static float Side(Vector2 p,Vector2 q,Vector2 r) =>
            (q.X-p.X)*(r.Y-p.Y)-(q.Y-p.Y)*(r.X-p.X);
        return Side(a,b,c)*Side(a,b,d)<0 && Side(c,d,a)*Side(c,d,b)<0;
    }
    internal static bool Covered(int act,Vector2 a,Vector2 b)
    {
        if (act==1) return Crosses(a,b,new(85,94.75f),new(94.75f,94.75f)) ||
            Crosses(a,b,new(94.75f,89),new(94.75f,95)) ||
            Crosses(a,b,new(105.25f,94.75f),new(115,94.75f)) ||
            Crosses(a,b,new(105.25f,89),new(105.25f,95));
        // Clip the segment against the diamond in rotated coordinates.
        float left=0,right=1;
        foreach (int sign in new[]{1,-1})
        {
            float p=a.X-100+sign*(a.Y-100), delta=b.X-a.X+sign*(b.Y-a.Y);
            if (Math.Abs(delta)<.001f) { if (Math.Abs(p)>=7) return false; continue; }
            float u=(-7-p)/delta,v=(7-p)/delta;
            left=Math.Max(left,Math.Min(u,v)); right=Math.Min(right,Math.Max(u,v));
        }
        return left<right;
    }
    private static readonly Vector2[] Corners=
    [
        new(83,93),new(83,97),new(90,97),new(93,93),new(97,93),new(97,87),new(93,87),
        new(117,93),new(117,97),new(110,97),new(107,93),new(103,93),new(103,87),new(107,87)
    ];
    private static readonly Vector2[] Diamond=Enumerable.Range(0,32)
        .Select(i=>Center+new Vector2(MathF.Sin(i*MathF.PI/16),MathF.Cos(i*MathF.PI/16))*8.5f).ToArray();

    private static Intent Jams(Battle b)
    {
        var songs=b.Enemies.Where(x=>x.Cast==14756).ToArray();
        var points=b.Act==1 ? Corners : Diamond;
        var reachable=points.Where(p=>!Covered(b.Act,b.Pos,p));
        if (songs.Length!=0)
        {
            bool Hidden(Vector2 p) => songs.All(j=>Covered(b.Act,j.Pos,p));
            if (Hidden(b.Pos)) return Intent.Wait("Stay behind cover until The Last Song resolves.");
            var spot=reachable.Where(Hidden).OrderBy(p=>Vector2.DistanceSquared(p,b.Pos)).FirstOrDefault();
            if (spot!=default && b.Act==2 && CanLoom(b) && Vector2.Distance(spot,b.Pos)<=14.8f)
                return Intent.Cast(7,null,"Loom into cover through Heavy.",spot);
            if ((spot==default || Heavy(b)) && CanShield(b))
                return Intent.Cast(29,null,"Shield against The Last Song.");
            if (spot==default) return Intent.Pause("No safe route behind the screen for The Last Song.");
            return Intent.Move(spot,"Break line of sight to every singing jam.");
        }
        if (Heal(b,75) is {} heal) return heal;
        var jams=b.Targets.Where(x=>x.Is(0x271D,0x271E)).OrderBy(x=>x.Hp).ThenBy(x=>x.Id).ToArray();
        if (jams.Length==0) return Waiting;
        var jam=jams[0];
        bool CanHit(Vector2 p) => Vector2.Distance(p,jam.Pos)<24 && !Covered(b.Act,p,jam.Pos);
        bool Escape(Vector2 p) => points.Any(q=>Vector2.DistanceSquared(q,p)<210 &&
            !Covered(b.Act,p,q) && Covered(b.Act,q,jam.Pos));
        if (CanHit(b.Pos) && Escape(b.Pos)) return Single(b,jam);
        var firing=points.Where(p=>CanHit(p) && Escape(p)).OrderBy(p=>Vector2.DistanceSquared(p,b.Pos)).FirstOrDefault();
        if (firing==default) return Intent.Pause("No firing position with cover for this jam.");
        var next=reachable.OrderBy(p=>Vector2.DistanceSquared(p,firing)).FirstOrDefault();
        if (next==default) return Intent.Pause("Move clear of the wall before resuming.");
        if (b.Act==2 && Heavy(b) && CanLoom(b) && Vector2.Distance(b.Pos,next)<14.8f)
            return Intent.Cast(7,null,"Loom to the next firing position.",next);
        return Intent.Move(next,"Line up one jam and leave an escape route.");
    }

    private static Intent Node(Battle b)
    {
        if (Interrupt(b,14890) is {} stop) return stop;
        if (Inside(b,Casting(b,14971,14970),6.5f) is {} storm) return storm;
        if (Dodge(b) is {} dodge) return dodge;
        var node=Enemy(b,0x26F9);
        var shabti=Enemy(b,0x26FA);
        // A sleeping Shabti can wake from splash. Keep the node as the only
        // damage target until the initial twenty-second buff window has elapsed.
        if (shabti!=null)
        {
            bool asleep=shabti.Has(3,926,1348,1363,1596);
            bool protectedAdd=shabti.Has(61,300,1760,1766,1770,1781) || b.Since(18)<20500;
            if (!asleep && (b.Since(18)>35000 || protectedAdd) && b.Since(18)>3000)
                return Attack(b,shabti,18);
            if (protectedAdd || asleep && b.Since(18)==long.MaxValue)
                return Heal(b) ?? (node!=null ? Single(b,node) : Intent.Wait("Let the Shabti's strength fade."));
            return Single(b,shabti);
        }
        if (Heal(b) is {} heal) return heal;
        if (Enemy(b,0x26FB) is {} snake)
            return Freeze(b,snake) ?? Attack(b,snake,11,33,63,1);
        return node==null ? Waiting : Single(b,node);
    }

    // Choose a reachable tangent rather than walking into the opposite cyclops
    // or trying to retreat past the arena edge.
    private static Intent Kite(Battle b,Foe[] threats,float edge)
    {
        var best=b.Pos;
        float score=float.NegativeInfinity;
        for (int i=0;i<24;i++)
        {
            float angle=MathF.Tau*i/24;
            var p=Safe(b.Pos+new Vector2(MathF.Sin(angle),MathF.Cos(angle))*10,edge);
            float distance=threats.Min(e=>Vector2.Distance(p,e.Pos)-e.Radius);
            if (distance>score) { best=p; score=distance; }
        }
        return Intent.Move(best,"Keep out of reach of the cyclopes.");
    }
    // Predatorial Instinct draws the player to Tikbalang. At the rim, a
    // second Loom can reach the narrow strip beyond the 20y + hitbox swing.
    private static Intent GiantSwing(Battle b,Foe swing)
    {
        float radius=20+Math.Max(4,swing.Radius)+.6f;
        if (Vector2.Distance(b.Pos,swing.Pos)>=radius)
            return Intent.Wait("Stay beyond the giant swing.");
        var safe=Center+Unit(Center-swing.Pos)*15.3f;
        var delta=safe-b.Pos;
        bool reachable=Vector2.Distance(safe,swing.Pos)>=radius;
        if (reachable && (Heavy(b) || !CanShield(b)))
        {
            int hops=(int)MathF.Ceiling(delta.Length()/14.8f);
            if (CanLoom(b) && b.Mp>=200*hops && swing.Left>1.35f+2.5f*(hops-1))
                return Intent.Cast(7,null,"Loom toward the far edge of the giant swing.",
                    hops==1?safe:b.Pos+Unit(delta)*14.8f);
            if (!CanShield(b) || swing.Left>5)
                return Intent.Move(safe,"Retreat beyond the giant swing.");
        }
        if (swing.Left>5) return Intent.Wait("Save Diamondback for the giant swing.");
        if (CanShield(b)) return Intent.Cast(29,null,"Block the giant swing.");
        if (reachable) return Intent.Move(safe,"Retreat beyond the giant swing.");
        if (b.Equipped.Contains(29) && b.Mp>=3000) return Intent.Wait("Waiting for Diamondback.");
        return Intent.Pause("No safe strip outside the giant swing and Diamondback is unavailable.");
    }
    private static Intent Bulls(Battle b)
    {
        if (Casting(b,14875) is {} gaze) return Away(b,gaze);
        if (Casting(b,14686) is {} swing) return GiantSwing(b,swing);
        if (Casting(b,14873) is {} zoom && zoom.Left<=4 && CanShield(b))
            return Intent.Cast(29,null,"Block the Zoom In knockback.");
        if (Inside(b,Casting(b,15268),8) is {} wave) return wave;
        if (Dodge(b) is {} dodge) return dodge;
        var cyclopes=b.Targets.Where(x=>x.Is(0x26F2,0x26F3)).OrderBy(b.Distance).ToArray();
        var adds=cyclopes.Where(x=>!x.Has(3,926,1348,1363,1596)).ToArray();
        // Acorn Bomb can put both cyclopes to sleep. Wake only one at range.
        if (b.Act==1 && adds.Length==0 && cyclopes.Length!=0)
            return b.Distance(cyclopes[0])<8 ? Kite(b,cyclopes,22) : Single(b,cyclopes[0]);
        if (adds.Length!=0)
        {
            var first=adds[0];
            if (b.Distance(first)<8) return Kite(b,adds,b.Act==1 ? 22 : 14);
            if (adds.Length>1 && b.Can(18) && b.Since(18)>20000 && b.Distance(adds[1])<24.8f)
                return Attack(b,adds[1],18);
            if (b.Can(74) && !first.Has(14) && b.Since(74)>4500) return Attack(b,first,74);
            return Attack(b,first,90,63,1,74);
        }
        if (Heal(b) is {} heal) return heal;
        if (Enemy(b,0x26F4) is not {} bull) return Waiting;
        if (b.InCombat && bull.Cast==0 && Vector2.Distance(bull.Pos,Center)<10 &&
            Vector2.Distance(b.Pos,Center)<14.5f)
            return Intent.Move(Center+Unit(b.Pos-Center)*15.2f,"Draw the minotaur toward the rim.");
        return Single(b,bull);
    }

    private static Intent Claws(Battle b)
    {
        if (Interrupt(b,15049,15048) is {} stop) return stop;
        if (Evade(b,0x1E8D9B,15048,6) is {} dodge) return dodge;
        if (Heal(b) is {} heal) return heal;
        if (Enemy(b,0x271F,0x2723) is {} right) return Single(b,right);
        if (Enemy(b,0x2720,0x2722) is {} left) return Single(b,left,true);
        if (Enemy(b,0x2721) is not {} boss) return Waiting;
        return Freeze(b,boss) ?? Attack(b,boss,74,63,1);
    }

    private static Intent Kegs(Battle b)
    {
        var barrels=b.Enemies.Where(e=>e.Is(0x2726)).ToArray();
        var blasts=barrels.Where(x=>x.Cast==15054).ToArray();
        if (blasts.Any(e=>Vector2.Distance(b.Pos,e.Pos)<10.8f)) return Kite(b,blasts,23)
            with { Reason="Get clear of the exploding kegs." };
        if (Dodge(b) is {} dodge) return dodge;
        if (Heal(b) is {} heal) return heal;
        var foes=b.Targets.Where(x=>x.Is(0x2724,0x2725)).OrderBy(b.Distance).ToArray();
        if (foes.Length==0)
        {
            // Firesand Kegs count toward the clear. Set off one at a time
            // from outside its blast, including after the last manticore.
            var kegs=barrels.Where(x=>x.Targetable && x.Cast==0).OrderBy(b.Distance).ToArray();
            if (kegs.Length==0 || blasts.Length>0) return Waiting;
            var keg=kegs.FirstOrDefault(x=>Vector2.Distance(b.Pos,x.Pos)>11);
            if (keg==null) return Kite(b,kegs,23) with {Reason="Back away from the remaining kegs."};
            return Single(b,keg);
        }
        var boss=foes[0];
        if (Freeze(b,boss) is {} kill) return kill;
        if (boss.Casting(15055))
        {
            var delta=boss.CastPos is {} aim ? Unit(aim-boss.Pos) : boss.Forward;
            var side=new Vector2(-delta.Y,delta.X);
            float lateral=Vector2.Dot(side,b.Pos-boss.Pos);
            if (Math.Abs(lateral)<5)
            {
                var options=new[]{Safe(b.Pos+side*7,23),Safe(b.Pos-side*7,23)};
                return Intent.Move(options.OrderByDescending(p=>Math.Abs(Vector2.Dot(side,p-boss.Pos))).First(),
                    "Sidestep the manticore charge.");
            }
        }
        if (b.InCombat && boss.Cast==0 && b.Since(33)>3000 && (!b.Can(92) || !b.Equipped.Contains(33)))
        {
            var bait=barrels.Where(e=>e.Cast==0 && Vector2.Distance(e.Pos,boss.Pos)>6)
                .OrderBy(x=>Vector2.DistanceSquared(x.Pos,b.Pos)).FirstOrDefault() ?? foes.Skip(1).FirstOrDefault();
            if (bait!=null)
            {
                var spot=Safe(bait.Pos+Unit(bait.Pos-boss.Pos)*3,23);
                if (Vector2.Distance(spot,b.Pos)>2) return Intent.Move(spot,"Bait the manticore into its next target.");
            }
        }
        return Single(b,boss);
    }

    private static Intent Rebekkah(Battle b)
    {
        if (Enemy(b,0x2727,0x2728) is not {} boss) return Waiting;
        var gaze=Casting(b,15078);
        bool blind=b.Has(15,571,1088);
        if (!blind && (gaze!=null || boss.Cast==15077 && boss.Left<3))
        {
            if (b.Since(37)<2500) return Intent.Wait("Allow Ink Jet to apply Blind.");
            if (boss.Has(518) && b.Can(37) && b.Since(37)>2500)
                return Attack(b,boss,37);
            if (gaze!=null)
            {
                var outward=Unit(b.Pos-Center);
                if (Vector2.Distance(b.Pos,Center)<14 && gaze.Left>2)
                    return Intent.Move(Center+outward*15,"Reach the edge for the Hot Hips gaze.");
                return Intent.Face(b.Pos+outward*8,"Face out of the arena for Hot Hips.");
            }
        }
        if (Interrupt(b,15076) is {} stop) return stop;
        if (Evade(b,0x1EA9F9,15076,6) is {} dodge) return dodge;
        if (blind && gaze==null && !boss.Casting(15077) && b.Since(37)>6500 && b.Can(73))
            return Intent.Cast(73,null,"Clear Blind after the gaze.");
        if (!blind && Heal(b) is {} heal) return heal;
        // Keep physical pressure even during Reflect's cast and refresh.
        return Single(b,boss,true);
    }

    private static Intent Typhon(Battle b)
    {
        if (Casting(b,14704) is {} snort)
        {
            if (snort.Left>4.6f)
                return Heal(b,80) ?? Intent.Wait("Time Diamondback to cover the three Fireballs.");
            return Intent.Cast(b.Pick(29),null,"Block Snort and the follow-up Fireballs.");
        }
        if (StopCast(b,14712,14744) is {} stop) return stop;
        if (Dodge(b) is {} dodge) return dodge;
        if (Heal(b,72) is {} heal) return heal;
        // Octopath Traveler requires all four tentacles to survive.
        if (Enemy(b,0x272A,0x272C) is {} typhon) return Single(b,typhon);
        if (Enemy(b,0x272B) is {} ultros) return Attack(b,ultros,19,45,2,63,1,74);
        return Enemy(b,0x272D) is {} last ? Single(b,last) : Waiting;
    }

    // The Voices are uninterruptible and lack floor indicators. Test their
    // actual radii alongside Icefall and the persistent Ram's Keeper pools.
    private static bool InIce(Foe f,Vector2 p) => f.BaseId==0x1E972A
        ? Vector2.Distance(p,f.Pos)<9.8f : f.Cast switch
        {
            15079=>Vector2.Distance(p,f.Pos)<10,
            15080=>Vector2.Distance(p,f.Pos)>7,
            15081=>Vector2.Distance(p,f.CastPos??f.Pos)<9.8f,
            15064=>Vector2.Distance(p,f.CastPos??f.Pos)<5.8f,
            _=>false
        };
    private static Intent? IceEscape(Battle b)
    {
        var threats=b.Enemies.Where(x=>x.Is(0x1E972A) || x.Casting(15079,15080,15081,15064)).ToArray();
        if (!threats.Any(x=>InIce(x,b.Pos))) return null;
        bool heavy=Heavy(b);
        float limit=b.Act==1 ? 23.5f : 15.3f;
        for (int ring=1;ring<=32;ring++)
        for (int i=0;i<32;i++)
        {
            float theta=MathF.Tau*i/32;
            var point=b.Pos+new Vector2(MathF.Cos(theta),MathF.Sin(theta))*ring;
            if (Vector2.Distance(point,Center)>limit || threats.Any(x=>InIce(x,point))) continue;
            if (heavy && CanLoom(b) && ring<=14) return Intent.Cast(7,null,"Loom clear of the ice and Voices.",point);
            if (heavy && CanShield(b) && threats.Any(x=>x.Cast!=0 && InIce(x,b.Pos)))
                return Intent.Cast(29,null,"Block the incoming attack while slowed.");
            return Intent.Move(point,"Get clear of the ice and Voices.");
        }
        if (CanShield(b)) return Intent.Cast(29,null,"Block the overlapping ice attacks.");
        return Intent.Wait("No clear landing outside the ice.");
    }
    private static Intent Chimera(Battle b)
    {
        if (StopCast(b,15081) is {Kind:Play.Cast} stop && Casting(b,15079,15080,15064)==null &&
            !b.Enemies.Any(x=>x.Is(0x1E972A) && InIce(x,b.Pos)))
            return stop;
        if (IceEscape(b) is {} dodge) return dodge;
        if (StopCast(b,15063) is {Kind:Play.Cast} ice) return ice;
        if (Heal(b,b.Has(268,285,535,605,1788)?88:60) is {} heal) return heal;
        if (Casting(b,15079,15080)!=null) return Intent.Wait("Stay in the safe area until the Voice resolves.");
        if (Enemy(b,0x272F,0x2731) is {} imp) return Attack(b,imp,45,19,2,63,1);
        return Enemy(b,0x2730) is {} boss ? Single(b,boss) : Waiting;
    }

    private static Intent Grenades(Battle b)
    {
        var boss=Enemy(b,0x26FE);
        var blue=Enemy(b,0x26FD);
        if (blue!=null && boss!=null)
        {
            if (Vector2.Distance(boss.Pos,blue.Pos)>5.5f)
            {
                if (b.Since(31)<=2000 || b.Since(97)<=2600) return Intent.Wait("Check the Gas Bomb's landing.");
                bool tongue=b.Can(31) || b.Equipped.Contains(31);
                float reach=tongue?24.5f:14.5f;
                float gap=Vector2.Distance(boss.Pos,blue.Pos);
                // A distant bomb may take two Hydro Pulls. Move back toward
                // the boss after the first landing before pulling again.
                var spot=boss.Pos+Unit(blue.Pos-boss.Pos)*Math.Max(2.5f,gap-reach+1);
                if (Vector2.Distance(b.Pos,boss.Pos)>3.5f && Vector2.Distance(b.Pos,spot)>.8f ||
                    b.Distance(blue)>reach)
                    return Intent.Move(Safe(spot,15.3f),"Position for the Gas Bomb pull.");
                if (b.Can(31)) return Attack(b,blue,31);
                if (b.Can(97) && b.Distance(blue)<14.8f) return Intent.Cast(97,null,"Pull the Gas Bomb toward the Forefather.");
                return Intent.Wait("Waiting for a pull spell.");
            }
            if (Vector2.Distance(blue.Pos,b.Pos)<8)
                return Intent.Move(Safe(blue.Pos+Unit(b.Pos-blue.Pos)*10,15),"Move clear of Flashthoom.");
            return Intent.Wait("Let Flashthoom interrupt Burst without resetting the cast.");
        }
        if (Dodge(b) is {} dodge) return dodge;
        if (Enemy(b,0x26FC) is {} grey)
        {
            // 1000 Needles splits damage, so only use it on one isolated grenade.
            bool isolated=b.Targets.All(x=>x.Id==grey.Id || b.Distance(x)>4.5f);
            if (b.Can(36) && isolated && grey.CurrentHp is >0 and <=1000 &&
                (boss==null || boss.Cast!=15040 && b.Distance(grey)<3.8f))
                return Attack(b,grey,36);
            if (!b.Has(1716) && b.Can(12) && b.Since(12)>3000 && boss?.Cast!=15040)
                return Intent.Cast(12,null,"Bristle before the one-hit grenade.");
            // Matra Magic's separate hits can set off an undestroyed grenade.
            return Attack(b,grey,90,63,1);
        }
        if (boss==null) return Waiting;
        if (boss.Cast==14905 && !b.Has(1716) && b.Can(12) && b.Since(12)>3000)
            return Intent.Cast(12,null,"Prepare to destroy the next grenade.");
        if (boss.Cast==14904) return Intent.Wait("Locate the Gas Bomb for Burst.");
        return Heal(b) ?? Single(b,boss);
    }
}
