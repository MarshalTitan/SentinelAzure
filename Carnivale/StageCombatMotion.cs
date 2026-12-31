using System.Numerics;
using static SentinelAzure.StageCombatRules;

namespace SentinelAzure;

// Path.Stop only withdraws the movement command. Require several live
// position samples before assuming the character has actually stopped.
internal sealed class StageMotion
{
    private Vector3 anchor;
    private long since,last;
    private int samples;

    internal static bool NeedsStop(int cast100ms)=>cast100ms>0;
    internal void Reset() => samples=0;

    internal bool Sample(Vector3 position,long now,bool moving)
    {
        if (moving || !float.IsFinite(position.LengthSquared()))
        {
            Reset();
            return false;
        }
        if (samples==0 || now<last || now-last>500 ||
            Vector3.DistanceSquared(anchor,position)>.025f*.025f)
        {
            anchor=position;
            since=last=now;
            samples=1;
            return false;
        }
        if (now>last) samples++;
        last=now;
        return samples>=3 && now-since>=225;
    }
}

// Keep the same escape point until clear. Re-solving a relative displacement
// on each frame can stop and restart MappingTheRealm before it takes its first step.
internal sealed class StageDefense
{
    private (int Stage,int Act,ulong Actor,uint Cast,Vector2 Goal)? dodge;
    private long pendingUntil;

    internal void Reset()
    {
        dodge=null;
        pendingUntil=0;
    }

    // UseAction can succeed several frames before the game exposes IsCasting.
    // A missing acknowledgement must not hold the queue indefinitely.
    internal void Requested(bool hardcast,long now)=>pendingUntil=hardcast?now+1100:0;
    internal bool Committed(bool casting,bool queued,long now)
    {
        if (casting) pendingUntil=0;
        return casting || queued || now<pendingUntil;
    }

    private static bool Threat(Foe e,Vector2 pos)=>Tactics.Avoid(e) && Tactics.Unsafe(e,pos);

    internal static bool Urgent(Battle b,Intent intent,int current)
    {
        if (Cancel(b,intent.Kind)) return true;
        if (intent.Kind==Play.Move)
            return b.Enemies.Any(e=>Threat(e,b.Pos) || StageEngage.InPool(e,b.Pos) ||
                e.Cast!=0 && e.Left>0 && (b.Stage==12 ?
                    e.Cast==14753 && current is not (19 or 23 or 24 or 69 or 83) :
                    !Tactics.Avoid(e) && (e.Range>0 || e.Casting(14686,14704,18690,18963,18964))));
        if (intent.Kind!=Play.Cast || intent.Spell==current) return false;
        if (intent.Spell is 7 or 24 && b.Stage!=12) return true;
        if (intent.Spell==29 && b.Enemies.Any(e=>e.Cast!=0 && e.Left is >0 and <=3.5f)) return true;
        if (b.Stage!=12) return false;
        if (intent.Spell is 16 or 49 or 107)
            return current is not (16 or 49 or 107) && b.Enemies.Any(e=>e.Casting(14752));
        if (intent.Spell is 19 or 23 or 24 or 69 or 83)
            return current is not (19 or 23 or 24 or 69 or 83) &&
                b.Enemies.Any(e=>e.Casting(14753) || intent.Spell==24 && e.Interruptible);
        return intent.Spell==7 && b.Enemies.Any(e=>Threat(e,b.Pos));
    }

    internal Intent Resolve(Battle b,Intent command)
    {
        var prior=dodge;
        dodge=null;
        if (MustHold(b) || b.Has(1722) || command.Kind is Play.Pause or Play.Face ||
            command.Kind==Play.Cast && command.Spell is 7 or 29) return command;
        if (prior is {} old && old.Stage==b.Stage && old.Act==b.Act &&
            b.Enemies.Any(e=>e.Id==old.Actor && e.Cast==old.Cast && Tactics.Avoid(e)) &&
            !b.Enemies.Any(e=>Threat(e,old.Goal) || StageEngage.InPool(e,old.Goal)) &&
            (command.Kind==Play.Move || b.Stage==12 && !Urgent(b,command,0)) &&
            Vector2.DistanceSquared(b.Pos,old.Goal)>.55f*.55f)
        {
            dodge=old;
            return Intent.Move(old.Goal,"Clearing the enemy attack.");
        }
        if (command.Kind!=Play.Move || command.Point is not {} to) return command;
        var threat=b.Enemies.FirstOrDefault(e=>Threat(e,b.Pos));
        if (threat!=null && !b.Enemies.Any(e=>Threat(e,to)))
        {
            dodge=(b.Stage,b.Act,threat.Id,threat.Cast,to);
            return command;
        }
        // Stage 12 has no walls. Once safe, do not turn back into a cone
        // to reach a Roselet while Hydnora is still winding up the attack.
        if (b.Stage==12 && threat==null && !b.Enemies.Any(e=>StageEngage.InPool(e,b.Pos)))
        {
            int count=Math.Max(1,(int)MathF.Ceiling(Vector2.Distance(b.Pos,to)*4));
            for (int i=1;i<=count;i++)
            {
                Vector2 point=Vector2.Lerp(b.Pos,to,(float)i/count);
                foreach (var enemy in b.Enemies)
                    if (Threat(enemy,point) || StageEngage.InPool(enemy,point))
                        return Intent.Wait("Holding safe ground until the attack clears.");
            }
        }
        return command;
    }
}
