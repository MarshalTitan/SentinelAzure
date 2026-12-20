using System.Numerics;
using static SentinelAzure.Tactics;

namespace SentinelAzure;

// Encounter IDs and geometry reviewed against the client sheets and the
// pinned BossMod Reborn stage links in docs/Integrations.md. Routes follow
// Blue Academy's stage guides. No action is inferred from a prior act.
internal static class LateActs
{
    internal static StageStrategy Plan(StageStrategy guide)
    {
        int[][] extra = guide.Number switch
        {
            23 => [[1,63]],
            26 => [[11,78,46],[1,63]],
            27 => [[31,97]],
            28 => [[58,108,13],[86,19,2],[1,63]],
            29 => [[63,50],[53,74,10]],
            30 => [[1,63]],
            31 => [[58,108,13],[1,63]],
            32 => [[30],[73],[1,63]],
            _ => []
        };
        int[] preferred = guide.Number switch
        {
            23 => [63,58,13,17],
            24 => [55,73,29,63],
            25 => [55,7,29,63],
            26 => [11,78,58],
            27 => [31,97,1],
            28 => [86,33,58,19],
            29 => [63,53,47,58],
            30 => [55,52,63,19],
            31 => [58,13,63,17],
            32 => [105,63,58,13,17],
            _ => []
        };
        return guide with { Required=[..guide.Required,..extra],
            Recommended=preferred.Concat(guide.Recommended).Distinct().ToArray() };
    }

    internal static Intent Decide(Battle b)
    {
        if (b.Stage is <23 or >32) return Intent.Pause("No late-stage route for this duty.");
        if (b.Has(960)) return Intent.Wait("Pyretic · stay still and stop all actions.");
        if (b.Has(1722)) return Intent.Wait("Hold Diamondback.");
        if (Casting(b,18691,23117) is {} heat)
        {
            if (heat.Cast==23117 && heat.Left>1.5f && Vector2.Distance(b.Pos,heat.Pos)<9)
                return Seek(b,heat.Pos+Unit(b.Pos-heat.Pos)*11,"Leave Blizzard range before Pyretic.");
            return Intent.Wait("Stop before Pyretic lands.");
        }
        if (b.Enemies.Any(e=>e.BaseId==12533 && (e.Casting(23097) || e.Has(2450))))
            return Intent.Wait("Gogo is mimicking targeted actions.");
        if (b.Enemies.Any(e=>e.Casting(14762,14768)))
            return Intent.Wait("Wait for Azulmagia's new reflection type.");

        if (Interrupt(b,15318,15321,18688,19053,18689,18961,23114,34589) is {} stop)
            return stop;

        return b.Stage switch
        {
            23 => Behemoth(b),
            24 => Fiends(b),
            25 => Azulmagia(b),
            26 => Papa(b),
            27 => Typhon(b),
            28 => Durinn(b),
            29 => Shikigami(b),
            30 => Siegfried(b),
            31 => Gogo(b),
            32 => Goldor(b),
            _ => Between()
        };
    }

    private static Intent Between() => Intent.Wait("Waiting for a recognized target in this act.");
    private static Foe? Target(Battle b,params uint[] ids) => b.Enemies
        .Where(e=>e.Targetable && ids.Contains(e.BaseId)).OrderBy(e=>e.Hp).ThenBy(e=>b.Distance(e)).FirstOrDefault();
    private static Foe? Casting(Battle b,params uint[] actions) => b.Enemies
        .Where(e=>actions.Contains(e.Cast)).MinBy(e=>e.Left);

    private static Intent Required(Battle b,int spell,string hint)
    {
        if (b.Can(spell)) return Intent.Cast(spell,null,hint);
        return b.Equipped.Contains(spell)?Intent.Wait(hint):Intent.Pause($"Equip spell #{spell}. {hint}");
    }

    private static Intent Shield(Battle b,string hint) => Required(b,29,hint);

    private static Intent Full(Battle b)
    {
        if (b.Hp>=100) return Intent.Wait("Hold full HP until Doom Impending resolves.");
        int spell=b.Hp<50 ? b.Pick(58,108,73,13) : b.Pick(58,13,108,73);
        return Intent.Cast(spell,null,"Restore all HP before Doom Impending.");
    }

    private static Intent Hit(Battle b,Foe? enemy,bool physical=false)
    {
        if (enemy==null) return Between();
        return physical?Attack(b,enemy,55,38,5,105,15):Attack(b,enemy,63,1);
    }

    private static Intent Behemoth(Battle b)
    {
        var boss=Target(b,10034);
        if (Casting(b,15257) is {} meteor)
            return meteor.Left>6 ? Evade(b)??Heal(b,85)??Intent.Wait("Reserve Diamondback for Ecliptic Meteor.")
                : Shield(b,"Survive Ecliptic Meteor.");
        if (Evade(b) is {} step) return step;
        if (boss==null) return Between();
        if (boss.Cast==15258 && Vector2.Distance(b.Pos,Center)<11 && boss.Left>1)
            return Seek(b,Center+Unit(b.Pos-Center)*15,"Place Charybdis toward the edge.");
        if (boss.Hp>48 && b.Mp<4000 && b.Can(17))
            return Attack(b,boss,17);
        return Heal(b)??Basic(b,boss);
    }

    private static Intent Fiends(Battle b)
    {
        var scribe=Target(b,10038);
        if (scribe!=null && b.Has(56,126,200,493,657,695,934,2090) && b.Can(73))
            return Required(b,73,"Remove the Scribe's physical vulnerability.");
        if (scribe?.Cast==15320)
        {
            if (b.Can(73) && b.Since(73)>5000) return Required(b,73,"Cleanse before Triple Hit.");
            if (b.Since(73)>5000 && (b.Equipped.Contains(29) || b.Can(29)))
                return Shield(b,"Survive Triple Hit.");
        }
        if (Evade(b) is {} step) return step;
        if (Target(b,10037,10040,10042) is {} magus) return Hit(b,magus,true);
        if (Target(b,10036,10039) is {} viking) return Hit(b,viking);
        if (Heal(b) is {} heal) return heal;
        if (Target(b,10041) is {} boss)
        {
            if (Vector2.Dot(b.Pos-boss.Pos,boss.Forward)>0 && b.Distance(boss)<10)
                return Seek(b,boss.Pos-boss.Forward*4,"Stay behind the final pit fiend.");
            return Basic(b,boss);
        }
        return scribe==null?Between():Basic(b,scribe);
    }

    private static Intent Azulmagia(Battle b)
    {
        var boss=Target(b,9848,9855,9856);
        if (Casting(b,14771) is {} meteor)
        {
            var hit=meteor.CastPos??b.Pos;
            if (Vector2.Distance(b.Pos,hit)>15.5f) return Intent.Wait("Remain outside Meteor.");
            // Loom reaches 15 yalms. Finish with a step beyond the marker.
            if (Vector2.Distance(b.Pos,hit)>=13.5f)
            {
                if (b.Can(7) && Landing(b,p=>Vector2.Distance(p,b.Pos)<14.95f &&
                    Vector2.Distance(p,hit)>16,p=>Vector2.DistanceSquared(p,b.Pos)) is {} second)
                    return Intent.Cast(7,null,"Use Loom again to clear the Meteor marker.",second);
                return Seek(b,hit+Unit(b.Pos-hit)*17,"Leave the edge of Meteor.");
            }
            if (b.Can(7) && b.Since(7)>1500 && Landing(b,p=>Vector2.Distance(p,b.Pos)<14.95f,
                p=>-Vector2.DistanceSquared(p,hit)) is {} escape)
                return Intent.Cast(7,null,"Loom away from Meteor.",escape);
            if (b.Can(29)) return Shield(b,"Cover Meteor with Diamondback.");
            return Intent.Wait("Waiting for Loom or Diamondback.");
        }
        if (boss?.Cast==14770)
        {
            var edge=Center+Unit(b.Pos-Center)*15;
            return Vector2.Distance(b.Pos,Center)<13 ? Seek(b,edge,"Bait Web away from the middle.")
                :Intent.Wait("Reserve Loom for Meteor.");
        }
        if (Evade(b) is {} move) return move;
        if (Target(b,9858) is {} spear) return Hit(b,spear,true);
        if (boss==null) return Between();
        if (boss.Has(556) && boss.Has(1307)) return Intent.Wait("Confirm the new reflection.");
        bool physical=boss.Has(556) || boss.BaseId==9855 && !boss.Has(1307);
        if (Heal(b) is {} heal) return heal;
        return Hit(b,boss,physical);
    }

    private static Intent Papa(Battle b)
    {
        var boss=Target(b,11396,11352);
        if (b.Has(271,269)) return Required(b,73,"Cleanse Electrocution or Windburn.");
        if (Evade(b) is {} move) return move;
        if (boss==null) return Between();
        if (boss.Has(63,1797))
        {
            if (b.Distance(boss)>5) return Seek(b,boss.Pos,"Approach for Eerie Soundwave.");
            return Required(b,57,"Dispel Alternate Plumage or Raw Instinct.");
        }
        if (Heal(b,boss.Cast==18603?85:60) is {} heal) return heal;
        if (boss.BaseId==11396) return Basic(b,boss);
        // Dad Joke has no cast bar. Keep the boss near the rim and stand on
        // its inward side for the subsequent 15-yalm knockback.
        if (Vector2.Distance(b.Pos,boss.Pos)>5 ||
            Vector2.Distance(boss.Pos,Center)>6 && Vector2.Dot(b.Pos-boss.Pos,Center-boss.Pos)<=0)
            return Seek(b,boss.Pos+3*Unit(Center-boss.Pos),"Aim the knockback toward the middle.");
        return Attack(b,boss,78,46,11);
    }

    private static Intent Typhon(Battle b)
    {
        var boss=Target(b,11512);
        var hazard=Target(b,11500);
        var bombs=b.Enemies.Where(e=>e.BaseId==11513).ToArray();
        if (Casting(b,19258)!=null && Evade(b) is {} dodge) return dodge;
        if (hazard!=null)
        {
            var threat=bombs.Where(e=>e.Targetable && Vector2.Distance(e.Pos,hazard.Pos)<9)
                .MinBy(e=>Vector2.Distance(e.Pos,hazard.Pos));
            if (Vector2.Distance(b.Pos,hazard.Pos)<9)
                return Seek(b,hazard.Pos+Unit(b.Pos-hazard.Pos)*12,"Keep Fireball away from the explosive.");
            if (threat!=null && b.Since(31)>1300 && b.Since(97)>1300)
            {
                if (b.Can(31)) return Attack(b,threat,31);
                if (b.Can(97) && b.Distance(threat)<15)
                    return Required(b,97,"Pull bombs away from the explosive.");
            }
        }
        if (Evade(b) is {} step) return step;
        if (hazard!=null) return Attack(b,hazard,1);
        if (boss==null) return Between();
        var loose=bombs.FirstOrDefault(e=>e.Targetable && Vector2.Distance(e.Pos,boss.Pos)>8);
        if (loose!=null && b.Since(31)>4000 && b.Since(97)>4000)
        {
            if (Vector2.Distance(b.Pos,boss.Pos)>6)
                return Seek(b,boss.Pos,"Set up the pull beside Typhon.");
            if (b.Distance(loose)<=14.5f && b.Can(97)) return Required(b,97,"Gather bombs onto Typhon.");
            if (b.Can(31)) return Attack(b,loose,31);
        }
        return Heal(b)??Basic(b,boss);
    }

    private static Intent Durinn(Battle b)
    {
        var boss=Target(b,11474);
        if (Casting(b,19055)!=null)
        {
            var pool=b.Enemies.Where(e=>e.BaseId==2009594).MinBy(e=>Vector2.Distance(e.Pos,b.Pos));
            if (pool==null) return Intent.Wait("Locate Necrobane before Mega Death.");
            return Vector2.Distance(pool.Pos,b.Pos)<5 ? Intent.Wait("Stay in Necrobane until Mega Death resolves.")
                : Intent.Move(Safe(pool.Pos),"Enter Necrobane for Mega Death.");
        }
        if (Casting(b,19051)!=null && b.Hp<100) return Full(b);
        if (b.Has(1958,1959,1960,1961) && Casting(b,19082)!=null)
        {
            // Choose the landing first, then undo the forced quarter/half turn.
            Vector2? best=null;
            float distance=float.MaxValue;
            foreach (var dir in Directions)
            {
                var p=b.Pos+dir*12;
                float d=Vector2.Distance(p,Center);
                if (d>17.5f || d>=distance || !Clear(b,p)) continue;
                best=dir;
                distance=d;
            }
            if (best is {} v)
            {
                var face=b.Has(1959)?-v:b.Has(1960)?new Vector2(-v.Y,v.X):b.Has(1961)?new Vector2(v.Y,-v.X):v;
                return Intent.Face(b.Pos+face*5,"Face into the safe Brainstorm march.");
            }
        }
        if (Evade(b) is {} move) return move;
        if (Target(b,11475,11476,11477,11478,11479) is {} add)
        {
            if (b.Can(33) && b.Distance(add)<5.5f && !add.Has(1731) && b.Since(33)>6000)
                return Required(b,33,"Freeze the undead wave.");
            return Attack(b,add,86,19,2);
        }
        if (boss?.Cast==19051) return Full(b);
        if (boss==null) return Between();
        return Heal(b)??Basic(b,boss);
    }

    private static Intent Shikigami(Battle b)
    {
        if (b.Has(700)) return Required(b,73,"Cleanse Throttle.");
        if (Casting(b,18965,18966) is {} splash)
            return splash.Left>4.5f ? Evade(b)??Heal(b,90)??Intent.Wait("Prepare for Big Splash.")
                : Shield(b,"Protect against Big Splash.");
        if (Evade(b) is {} step) return step;
        if (Target(b,11355) is {} fire)
        {
            if (fire.Cast==18690 && Vector2.Distance(b.Pos,fire.Pos)<15)
                return Seek(b,Center+17*Unit(Center-fire.Pos),"Increase the distance before Rush.");
            return Heal(b)??Attack(b,fire,63,50);
        }
        if (Target(b,11359) is {} left) return Attack(b,left,47,53,74,10);
        if (Target(b,11358) is {} right) return Attack(b,right,47,53,74,10);
        if (Target(b,11357) is not {} water) return Between();
        if (water.Casting(18963,18962))
        {
            float target=water.Cast==18963?2.5f:14;
            var anchor=water.Pos+Unit(b.Pos-water.Pos)*target;
            if (Math.Abs(Vector2.Distance(b.Pos,water.Pos)-target)>1)
                return Seek(b,anchor,water.Cast==18963?"Close in for the push.":"Move out before the pull.");
            return Intent.Wait("Hold Ferrofluid position.");
        }
        return Heal(b)??Attack(b,water,47,53,74,10);
    }

    private static Intent Siegfried(Battle b)
    {
        if (b.Has(564,13)) return Required(b,73,"Remove Ankle Graze's Bind.");
        if (Casting(b,18847) is {} shooter)
            return Knockback(b,shooter,20,"Aim Rubber Bullet at the gap between bombs.");
        if (Casting(b,18842) is {} steel)
            return Knockback(b,steel,10,"Line up the Swiftsteel knockback.");
        if (Evade(b) is {} move) return move;
        var boss=Target(b,11367,11370,11372);
        if (Target(b,11374,11373,11375) is {} clone)
        {
            if (clone.Has(2166)) return Intent.Wait("Wait out the clone's magic reflection.");
            if (boss!=null && (boss.Cast==18890 || boss.Has(2166)))
            {
                // Ground and cone spells can hit the reflecting boss even
                // while the clone is targeted. Aim away from the boss.
                Vector2 outward=Unit(clone.Pos-boss.Pos);
                if (clone.BaseId==11375 && b.Can(19))
                {
                    Vector2 offset=clone.Pos+outward*3.8f;
                    if (Vector2.Distance(offset,boss.Pos)>5+boss.Radius && Vector2.Distance(offset,b.Pos)<24.8f)
                        return Intent.Cast(19,null,"Place fire beyond the clone.",offset);
                }
                if (clone.BaseId==11374 && b.Distance(boss)<6.5f && b.Distance(clone)<6)
                {
                    // A cone aimed away from the boss can hit a close clone
                    // without clipping the field with a full circle.
                    var gap=Vector2.Distance(boss.Pos,clone.Pos);
                    if (b.Can(52) && gap>2)
                    {
                        var spot=clone.Pos-outward*Math.Min(4,gap/2);
                        if (Vector2.Distance(b.Pos,spot)>1)
                            return Seek(b,spot,"Aim Northerlies away from Magitek Field.");
                        return Attack(b,clone,52);
                    }
                    if (b.Can(33) && gap>2+boss.Radius)
                        return Seek(b,clone.Pos+outward*5,"Separate the ice attack from Magitek Field.");
                }
                if (clone.BaseId==11373 && b.Can(63)) return Attack(b,clone,63);
            }
            return clone.BaseId switch
            {
                11374 => Attack(b,clone,93,52,33),
                11373 => Attack(b,clone,63,50),
                _ => Attack(b,clone,19,2)
            };
        }
        if (boss==null) return Between();
        if (Heal(b) is {} heal) return heal;
        return Hit(b,boss,boss.Cast==18890 || boss.Has(2166,812));
    }

    private static Intent Gogo(Battle b)
    {
        if (b.Has(1107,268)) return Required(b,73,"Cleanse Icestorm.");
        if (Casting(b,23124) is { Left: <=5 } || Casting(b,23128) is { Left: <=4 })
            return Shield(b,"Cover Gogo's final Meteor or Flare.");
        if (Evade(b) is {} step) return step;
        var boss=Target(b,12533,12535);
        if (boss==null) return Between();
        if (boss.Cast==23113) return Full(b);
        if (boss.Cast==23130) return Heal(b,99)??Intent.Wait("Recover before Holy.");
        if (boss.Has(1797))
            return b.Distance(boss)>5 ? Seek(b,boss.Pos,"Approach to dispel Gogo.")
                : Required(b,57,"Dispel Mimicked Raw Instinct.");
        if (Casting(b,23124)!=null) return Intent.Wait("Save Diamondback for the final Meteor.");
        if (boss.Cast==23128) return Heal(b,90)??Intent.Wait("Prepare Diamondback for Flare.");
        if (b.Mp<4000 && b.Can(17) && b.Hp>65) return Attack(b,boss,17);
        return Heal(b,72)??Basic(b,boss);
    }

    private static Intent Goldor(Battle b)
    {
        var boss=Target(b,16293,16295);
        if (Target(b,16299) is {} slime)
        {
            if (b.Distance(slime)>5.5f)
                return Intent.Move(Safe(slime.Pos),"Close on the slime before Rupture.");
            if (slime.Status.GetValueOrDefault(1731u)>2.1f)
                return Required(b,92,"Shatter the frozen slime.");
            return Required(b,33,"Freeze the slime before using Ultravibration.");
        }
        if (Casting(b,34468)!=null)
            return Shield(b,"Absorb Goldor Rush and its knockback.");
        if (Casting(b,34464) is {} beam)
        {
            if (beam.Left>2.5f && Evade(b) is { Kind:Play.Move } safeBeam)
                return safeBeam;
            if (beam.Left<=4.5f) return Shield(b,"Mitigate the single remaining Golden Beam.");
        }
        if (Casting(b,34450) is {} line && b.Has(240) && InLine(line,b.Pos,5.5f))
        {
            if (b.Can(7) && Landing(b,p=>Vector2.Distance(p,b.Pos)<14.8f,
                    p=>Vector2.DistanceSquared(p,line.Pos-line.Forward*2)) is {} safe)
                return Intent.Cast(7,null,"Loom behind Goldor during Gravity.",safe);
            return Intent.Wait("Wait for Loom while slowed.");
        }
        if (Casting(b,34460) is {} aero)
            return Knockback(b,aero,10,"Aim Aero III into a clear lane.");
        if (Evade(b) is {} step) return step;
        if (b.Has(3779)) return Required(b,73,"Remove Electrocution.");
        if (Target(b,16294) is {} fireball)
            return Attack(b,fireball,63,50);
        if (boss==null) return Between();
        if (Heal(b,76) is {} heal) return heal;
        if (boss.BaseId==16295 && (boss.Has(3621) || boss.Cast==34469))
        {
            if (!b.Has(1719) && b.Can(30) && b.Since(30)>4000) return Required(b,30,"Prepare Mighty Guard for Goldor Rush.");
            return Attack(b,boss,105,55,38,5,15);
        }
        return Basic(b,boss);
    }

    // Solve knockbacks against the predicted endpoint. Markers such as the
    // Siegfried bombs only become dangerous after the displacement.
    private static Intent Knockback(Battle b,Foe source,float push,string reason)
    {
        bool LandingClear(Vector2 pos)
        {
            if (Vector2.DistanceSquared(pos,source.Pos)<1) return false;
            Vector2 end=pos+Unit(pos-source.Pos)*push;
            if (Vector2.Distance(end,Center)>18.5f || !Clear(b,end,true)) return false;
            return !b.Enemies.Any(e=>e.BaseId==11368 && Vector2.Distance(e.Pos,end)<8.7f ||
                e.BaseId==16294 && Vector2.Distance(e.Pos,end)<10.5f ||
                e.Cast==34465 && Cross(e,end));
        }
        if (LandingClear(b.Pos)) return Intent.Wait(reason);
        Vector2? best=null;
        float score=float.MaxValue;
        // Include radii close to the caster for long knockbacks.
        foreach (var dir in Directions)
            for (int r=2;r<=15;r++)
            {
                var point=source.Pos+dir*r;
                float distance=Vector2.DistanceSquared(b.Pos,point);
                if (distance>=score || Vector2.Distance(point,Center)>18 || !LandingClear(point)) continue;
                score=distance;
                best=point;
            }
        if (best.HasValue) return Intent.Move(best.Value,reason);
        if (source.Cast==34460 && Target(b,16294) is {} orb) return Attack(b,orb,63,50);
        return b.Can(29)?Shield(b,"No safe landing found."):Intent.Wait(reason);
    }

    private static readonly Vector2[] Directions=Enumerable.Range(0,48).Select(i=>
        new Vector2(MathF.Cos(i*MathF.Tau/48),MathF.Sin(i*MathF.Tau/48))).ToArray();

    // Compare all concurrent casts and persistent zones. Snap only to
    // locations inside the arena, preserving room at the damage wall.
    private static Vector2? Landing(Battle b,Func<Vector2,bool> allowed,Func<Vector2,float> cost)
    {
        float score=float.MaxValue;
        Vector2? result=null;
        void Try(Vector2 p)
        {
            float next=cost(p);
            if (next>=score || !allowed(p) || !Clear(b,p)) return;
            result=p;
            score=next;
        }
        Try(Center);
        for (int r=2;r<=18;r+=2)
            foreach (var dir in Directions)
                Try(Center+r*dir);
        return result;
    }

    private static Intent Seek(Battle b,Vector2 preferred,string reason)
    {
        Vector2 point=Safe(preferred);
        if (Clear(b,point)) return Intent.Move(point,reason);
        var safe=Landing(b,_=>true,p=>Vector2.DistanceSquared(p,point)+.04f*Vector2.DistanceSquared(p,b.Pos));
        return safe.HasValue?Intent.Move(safe.Value,reason):Intent.Wait("No safe path yet. "+reason);
    }

    private static Intent? Evade(Battle b)
    {
        if (Clear(b,b.Pos)) return null;
        return Seek(b,b.Pos,"Avoid active arena hazards.");
    }

    private static bool InLine(Foe e,Vector2 p,float halfWidth)
    {
        Vector2 d=p-e.Pos;
        return Vector2.Dot(d,e.Forward)>=-.5f && Math.Abs(d.X*e.Forward.Y-d.Y*e.Forward.X)<halfWidth;
    }
    private static bool Cross(Foe e,Vector2 p)
    {
        Vector2 d=p-e.Pos;
        return Math.Abs(Vector2.Dot(d,e.Forward))<4 || Math.Abs(d.X*e.Forward.Y-d.Y*e.Forward.X)<4;
    }
    private static bool Clear(Battle b,Vector2 p,bool afterPush=false)
    {
        int beams=0;
        foreach (var e in b.Enemies)
        {
            float d=Vector2.Distance(p,e.Pos);
            float floor=Vector2.Distance(p,e.CastPos??e.Pos);
            if (e.BaseId switch
            {
                10035 or 9857 or 11353 or 11513 or 12537 => d<8.7f,
                10043 => d<3.7f,
                2009275 => d<10.6f,
                2009594 or 2002331 or 2004612 => d<6.5f,
                11356 or 11360 => d<4.7f,
                11462 => d<10.5f && b.Enemies.Any(f=>f.Cast==19027),
                _ => false
            }) return false;
            if (e.Cast==0) continue;
            float dot=Vector2.Dot(e.Forward,p-e.Pos);
            bool bad=e.Cast switch
            {
                15258 or 15322 or 19059 or 19064 or 19067 or 18694 or 18840 or 23119 or 34455 => floor<6.7f,
                15261 or 19082 or 18698 => floor<10.6f,
                15317 or 18692 or 18969 or 18836 or 18837 or 18843 or 23121 => floor<5.6f,
                15327 or 19258 or 18696 or 18895 or 18841 or 18897 or 23101 or 23105 or 23131 or 23122 or 34448 or 34449 => floor<8.6f,
                18687 => floor<3.7f,
                18602 => floor<4.7f,
                15256 => dot>.85f*d-.5f,
                15316 => d<5.7f && dot>.7f*d-.5f,
                15324 => d<8.7f && dot>.7f*d-.5f,
                15325 or 14766 => InLine(e,p,4.6f),
                14767 => dot>.48f*d-.5f,
                14763 or 14773 or 14780 or 19027 or 23118 or 20056 => d<8.7f,
                14764 => d>5.2f,
                14765 => d<8,
                14774 or 34458 => d is >9.3f and <20.7f &&
                    !b.Enemies.Any(f=>f.Cast is 14765 or 34457 && f.Left<e.Left),
                14775 or 34459 => d>19.3f && !b.Enemies.Any(f=>f.Cast is 14774 or 34458 && f.Left<e.Left),
                18699 or 23110 => InLine(e,p,2.6f),
                18971 or 18984 or 23112 => dot>.96f*d-.7f,
                18985 => d<10.6f,
                18838 or 18839 => dot>.98f*d-.6f,
                18844 => d>7.3f && d<20.7f,
                18888 => (afterPush || !b.Enemies.Any(f=>f.Cast==18847)) && d<8.7f,
                18986 => d<10.6f,
                23123 or 23129 => floor<16.6f && e.Left<6,
                34450 => InLine(e,p,5.6f),
                34457 => d<10.7f,
                34465 => Cross(e,p),
                34467 => d<12.7f,
                34464 => dot>.48f*d && ++beams>1,
                _ => false
            };
            if (bad) return false;
        }
        return true;
    }
}
