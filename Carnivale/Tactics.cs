using System.Numerics;

namespace SentinelAzure;

internal static class Tactics
{
    internal static readonly Vector2 Center=new(100,100);
    internal static Vector2 Unit(Vector2 delta)=>delta.LengthSquared()<.0001f ? Vector2.UnitX : Vector2.Normalize(delta);
    internal static Vector2 Safe(Vector2 pos,float radius=18) =>
        Vector2.DistanceSquared(pos,Center)<=radius*radius ? pos : Center+Unit(pos-Center)*radius;

    // BLU spellbook numbers joined to Action rows. Ranged attacks use Range,
    // self-centered attacks use EffectRange and need an aim point for cones.
    internal static int Reach(int n)=>n switch
    {
        8 or 15 or 56 or 71 or 75 or 81 or 105 => 3,
        23 or 36 or 62 => 4,
        11 or 14 or 25 or 27 or 33 or 37 or 41 or 43 or 46 or 52 or 54 or 57 or 67 or 73 or 92 => 6,
        2 or 3 or 28 or 103 or 106 => 8,
        61 or 104 or 109 or 110 or 115 or 122 or 124 => 10,
        6 or 48 or 113 => 12,
        7 or 10 or 13 or 51 or 68 or 79 or 85 or 97 or 98 or 114 => 15,
        78 => 16,
        4 or 5 or 21 or 34 or 50 or 59 or 65 or 66 or 82 or 83 or 87 or 88 or 96 or 101 or 102 => 20,
        1 or 9 or 17 or 18 or 19 or 20 or 22 or 24 or 26 or 31 or 35 or 38 or 40 or 42 or 45 or 47 or 53 or 55 or 60 or 63 or 69 or 70 or 72 or 74 or 76 or 77 or 80 or 86 or 90 or 93 or 94 or 99 or 100 or 111 or 112 or 116 or 118 or 119 or 120 or 121 or 123 => 25,
        44 or 58 => 30,
        _=>0
    };
    internal static bool Ground(int n)=>n is 7 or 19 or 26 or 44 or 45;
    internal static bool Cone(int n)=>n is 2 or 3 or 14 or 23 or 25 or 27 or 28 or 37 or 46 or 48 or 51 or 52 or 54 or 78 or 98 or 103 or 109 or 113 or 114;
    internal static bool Hostile(int n)=>n is 1 or 4 or 5 or 8 or 9 or 10 or 15 or 17 or 18 or 20 or 24 or 31 or 35 or 38 or 40 or 42 or 47 or 50 or 53 or 55 or 60 or 63 or 65 or 66 or 69 or 71 or 74 or 75 or 76 or 80 or 81 or 82 or 83 or 86 or 87 or 90 or 93 or 94 or 96 or 99 or 100 or 101 or 105 or 111 or 112 or 116 or 118 or 119 or 120 or 121;

    internal static Intent Attack(Battle b,Foe target,params int[] priority)
    {
        if (!target.Targetable || target.Id==0) return Intent.Wait("Waiting for a valid target.");
        int picked=0;
        foreach (int n in priority)
        {
            if (n is 8 or 21 or 22 || !b.Can(n) || Reach(n)==0) continue;
            if (picked==0) picked=n;
            float distance=Ground(n)?Vector2.Distance(b.Pos,target.Pos):b.Distance(target);
            if (distance>Reach(n)-.2f) continue;
            return Intent.Cast(n,Hostile(n)?target:null,$"Using #{n} on {target.Name}.",
                Ground(n)||Cone(n)?target.Pos:null);
        }
        // Preserve the selected target during a recast. Only ordinary damage
        // windows may use an instant secondary action during that time.
        if (picked==0) return Intent.Wait("Waiting for a suitable spell or recast.") with
            { Target=target.Id, Spell=priority.FirstOrDefault(b.Equipped.Contains) };
        float gap=Math.Max(.6f,Reach(picked)-1.5f)+(Ground(picked)?0:target.Radius);
        return Intent.Move(Safe(target.Pos+Unit(b.Pos-target.Pos)*gap,21),$"Moving into range for #{picked}.");
    }

    internal static Intent Basic(Battle b,Foe target,bool physical=false) =>
        physical ? Attack(b,target,55,105,15,38,5) : Attack(b,target,63,1,17);

    internal static Intent? Heal(Battle b,int below=60)
    {
        if (b.Hp<=0 || b.Hp>below || b.Has(1722)) return null;
        int n=b.Pick(58,13,108,73);
        if (n==13 && b.Mp<1500) n=b.Pick(108,73);
        return n==0?null:Intent.Cast(n,null,$"Restoring health at {b.Hp}%.");
    }

    internal static Intent? Interrupt(Battle b,params uint[] actions)
    {
        if (!b.Can(24)) return null;
        var caster=b.Targets.Where(m=>m.Cast!=0 && (actions.Length==0?m.Interruptible:actions.Contains(m.Cast)))
            .OrderBy(m=>m.Left).FirstOrDefault();
        return caster==null?null:Attack(b,caster,24);
    }

    // Stage policies handle gaze, arena-wide damage, knockback and puzzle casts.
    // Compare candidate positions against every overlapping telegraph.
    internal static bool Avoid(Foe e) => e.Cast!=0 && e.Left>0 && (e.Casting(14751,14754) ||
        e.Range>0 && (e.Range<45 || e.Shape is 4 or 8) &&
        !e.Casting(14752,14753,14756,15078,14875,14951) && e.Shape is 2 or 3 or 4 or 5 or 8 or 10 or 13);
    internal static bool Unsafe(Foe e,Vector2 pos)
    {
        var delta=pos-e.Pos;
        float length=delta.Length();
        // Hydnora's two attacks have different arcs despite the same cast type.
        // Both ranges start at the boss hitbox. Add space for the player's
        // collision radius and movement between scans along both boundaries.
        if (e.Cast is 14751 or 14754)
        {
            float radius=(e.Cast==14751?10:40)+e.Radius+1.2f;
            float forward=Vector2.Dot(e.Forward,delta);
            float side=MathF.Abs(e.Forward.X*delta.Y-e.Forward.Y*delta.X);
            float margin=e.Cast==14751 ? side*.5f-forward*.8660254f : side*.8660254f-forward*.5f;
            return length<=radius && margin<1.2f;
        }
        float reach=e.Range+.75f;
        switch(e.Shape)
        {
            case 2: return Vector2.Distance(pos,e.CastPos??e.Pos)<reach;
            case 13:
            case 3: return length<=reach+e.Radius && (length<1 || Vector2.Dot(e.Forward,delta)>.45f*length-.75f);
            case 4:
            case 8:
                float along=Vector2.Dot(e.Forward,delta);
                return along>=-.75f && along<=reach+e.Radius &&
                    Math.Abs(e.Forward.X*delta.Y-e.Forward.Y*delta.X)<=Math.Max(1.5f,e.Width*.5f)+.85f;
            case 5: return length<reach+e.Radius;
            case 10: return length>=Math.Max(2,e.Radius+1) && length<reach;
            default: return false;
        }
    }

    internal static Intent? Dodge(Battle b)
    {
        var active=b.Enemies.Where(Avoid).ToArray();
        if (!active.Any(e=>Unsafe(e,b.Pos))) return null;
        Vector2? best=null;
        float bestScore=float.MaxValue;
        for (int ring=1;ring<=15;ring++)
        {
            float offset=ring*1.6f;
            if (offset>bestScore) break;
            for (int i=0;i<32;i++)
            {
                float angle=i*MathF.Tau/32;
                var point=b.Pos+new Vector2(MathF.Cos(angle),MathF.Sin(angle))*offset;
                float fromCenter=Vector2.Distance(point,Center);
                if (fromCenter>(StageCombatRules.SmallArena(b.Stage,b.Act)?15.5f:18.5f) ||
                    active.Any(e=>Unsafe(e,point))) continue;
                float score=offset+fromCenter*.08f;
                if (score>=bestScore) continue;
                best=point;
                bestScore=score;
            }
        }
        return best is {} dest?Intent.Move(dest,"Moving out of overlapping enemy attacks."):null;
    }

    internal static StageStrategy Plan(StageStrategy guide,Progress p)
    {
        if (guide.Number==11)
        {
            var spells=Bombs.Spells(p);
            return guide with {Required=spells.Required,Recommended=spells.Recommended};
        }
        var plan=guide.Number switch
        {
            >=1 and <=10=>EarlyActs.Plan(guide),
            >=12 and <=22=>MiddleActs.Plan(guide),
            >=23 and <=32=>LateActs.Plan(guide),
            _=>throw new ArgumentOutOfRangeException(nameof(guide))
        };
        return plan with {Recommended=Burst.Loadout(plan)};
    }

    internal static Intent Decide(Battle b)
    {
        if (b.Act<1 || b.Act>(AzureStages.Find(b.Stage)?.Acts.Length??0))
            return Intent.Pause("Cannot verify the current Carnivale act.");
        if (b.Has(960)) return Intent.Wait("Pyretic · holding still.");
        if (b.Has(1722)) return Intent.Wait("Diamondback active.");
        return b.Stage switch
        {
            >=1 and <=10=>EarlyActs.Decide(b),
            >=12 and <=22=>MiddleActs.Decide(b),
            >=23 and <=32=>LateActs.Decide(b),
            _=>Intent.Pause("This encounter requires a different controller.")
        };
    }
}
