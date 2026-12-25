using System.Numerics;
using static SentinelAzure.StageCombatRules;

namespace SentinelAzure;

// The tactic, lesson watch and burst selector run again every frame. Keep a
// failed attack's approach only while all three still choose that attack.
internal sealed class StageEngage
{
    private sealed record Goal(int Stage,int Act,ulong Target,uint Type,Vector2 At,int Spell,
        Vector2 Destination,long Start,string Reason);
    private Goal? pending;
    private (ulong Target,int Spell,long Until,string Reason) refusal;
    private (ulong Target,int Spell,long At,int Count) retries;
    internal bool Moving => pending!=null;

    internal void Reset()
    {
        pending=null;
        refusal=default;
        retries=default;
    }

    // GetActionInRangeOrLoS may return 565 until the game applies
    // auto-facing. GetActionStatus and UseAction still have final say.
    internal static bool FacingAllowed(uint code) => code is 0 or 565;
    internal static bool TooFar(uint code) => code==566;

    internal static string Describe(Battle b,Foe foe,int spell,string reason)
    {
        var name=string.IsNullOrWhiteSpace(foe.Name)?$"enemy {foe.BaseId}":foe.Name;
        float distance=Tactics.Ground(spell)?Vector2.Distance(b.Pos,foe.Pos):b.Distance(foe);
        return $"{name} {distance:0.0}y, #{spell} - {reason}";
    }

    internal void Remember(ulong target,int spell,long now,string reason)
    {
        if (target!=0) refusal=(target,spell,now+950,reason);
    }

    internal Intent Continue(Battle b,Intent command,IReadOnlyList<Vector3>? remaining=null)
    {
        if (pending is not {} goal)
        {
            if (command.Kind==Play.Wait && command.Target!=0 && command.Target==refusal.Target &&
                command.Spell==refusal.Spell && b.Now<refusal.Until)
                return command with { Reason=refusal.Reason };
            return command;
        }
        pending=null;
        if (goal.Stage!=b.Stage || goal.Act!=b.Act || MustHold(b) || b.Has(1722) ||
            command.Kind is not (Play.Cast or Play.Wait) || command.Spell!=goal.Spell ||
            b.Enemies.FirstOrDefault(x=>x.Targetable && x.Id==goal.Target && x.BaseId==goal.Type) is not {} foe ||
            command.Target!=goal.Target && !(command.Kind==Play.Cast && command.Target==0 &&
                command.Point is {} p && Vector2.DistanceSquared(p,foe.Pos)<.1f) ||
            Vector2.DistanceSquared(goal.At,foe.Pos)>4 ||
            Vector2.DistanceSquared(goal.Destination,b.Pos)<=.45f*.45f) return command;
        if (b.Now-goal.Start>9500)
            return Intent.Pause(Describe(b,foe,command.Spell,"approach timed out. Check navigation."));
        var path=remaining is {Count:>0}?remaining:Path(b,goal.Destination);
        if (!Clear(b,path))
            return Intent.Wait(Describe(b,foe,command.Spell,"stopping for an unsafe approach."));
        pending=goal;
        return Intent.Move(goal.Destination,Describe(b,foe,command.Spell,goal.Reason));
    }

    internal Intent Begin(Battle b,Foe target,int spell,float reach,bool sight,string reason)
    {
        pending=null;
        if (MustHold(b) || b.Has(1722)) return Intent.Wait("Holding still for the active mechanic.");
        if (!target.Targetable || target.Id==0 || !InArena(target.Pos) || !InArena(b.Pos) ||
            !float.IsFinite(reach) || reach<=0 || spell==7 || spell==31 && b.Stage==7)
            return Intent.Wait(Describe(b,target,spell,reason));
        int attempt=retries.Target==target.Id && retries.Spell==spell && b.Now-retries.At<20000
            ? retries.Count+1 : 1;
        if (attempt>3)
            return Intent.Pause(Describe(b,target,spell,reason+". Three approaches failed. Check the target and arena."));
        var end=Find(b,target,reach,sight,attempt);
        if (end==null)
            return Intent.Wait(Describe(b,target,spell,reason+". Waiting for a safe route."));
        retries=(target.Id,spell,b.Now,attempt);
        string why=reason+(sight?". Changing angle.":". Moving closer.");
        pending=new(b.Stage,b.Act,target.Id,target.BaseId,target.Pos,spell,end.Value,b.Now,why);
        return Intent.Move(end.Value,Describe(b,target,spell,why));
    }

    private static List<Vector3> Path(Battle b,Vector2 to) =>
        StageFloor.Path(b.Stage,b.Act,new(b.Pos.X,0,b.Pos.Y),to);

    private static Vector2? Find(Battle b,Foe foe,float reach,bool sight,int attempt)
    {
        var delta=b.Pos-foe.Pos;
        float distance=delta.Length();
        float margin=Math.Max(.8f,Math.Min(2,reach*.2f));
        float preferred=Math.Max(.8f,Math.Min(reach-margin,distance-(sight?.5f:2f)*attempt));
        float radius=SmallArena(b.Stage,b.Act)?15.4f:20.5f;
        var direction=Tactics.Unit(delta);
        // Try a nearer point first for range, or change angle for sight.
        // Require a direct firing line around the temporary arena walls.
        ReadOnlySpan<int> angles=[0,1,-1,2,-2,3,-3,4,-4,6,-6];
        foreach (float factor in new[]{1f,.68f,.38f})
        foreach (int step in angles)
        {
            if (sight && step==0) continue;
            float angle=step*(attempt==2?-1:1)*MathF.PI/8;
            Vector2 radial=direction*MathF.Cos(angle)+new Vector2(-direction.Y,direction.X)*MathF.Sin(angle);
            var point=Tactics.Safe(foe.Pos+radial*(preferred*factor),radius);
            if (Vector2.DistanceSquared(point,b.Pos)<.8f*.8f ||
                Vector2.Distance(point,foe.Pos)>reach-.2f ||
                !sight && Vector2.Distance(point,foe.Pos)>distance-.6f ||
                !Clear(b,Path(b,point))) continue;
            var shot=StageFloor.Path(b.Stage,b.Act,new(point.X,0,point.Y),foe.Pos);
            if (shot.Count==1) return point;
        }
        return null;
    }

    internal static bool InPool(Foe e,Vector2 point)
    {
        float radius=e.BaseId switch
        {
            0x1E972A or 2009275 => 10.6f,
            10035 or 9857 or 11353 or 11513 or 12537 => 8.7f,
            10043 => 3.7f, 11356 or 11360 => 4.7f,
            _=>Hazard(e.BaseId)?6.6f:0
        };
        return radius>0 && Vector2.DistanceSquared(e.Pos,point)<radius*radius;
    }

    internal static bool Clear(Battle b,IReadOnlyList<Vector3> path)
    {
        if (path.Count==0 || !InArena(b.Pos)) return false;
        var from=b.Pos;
        float limit=Math.Max(SmallArena(b.Stage,b.Act)?15.6f:20.6f,Vector2.Distance(from,Tactics.Center));
        foreach (var node in path)
        {
            Vector2 to=new(node.X,node.Z);
            if (!InArena(to) || Vector2.Distance(to,Tactics.Center)>limit) return false;
            int samples=Math.Max(1,(int)MathF.Ceiling(Vector2.Distance(from,to)*3));
            for (int i=1;i<=samples;i++)
            {
                Vector2 point=Vector2.Lerp(from,to,(float)i/samples);
                foreach (var e in b.Enemies)
                {
                    if (InPool(e,point)) return false;
                    if (Tactics.Avoid(e) && Tactics.Unsafe(e,point)) return false;
                }
            }
            from=to;
        }
        return true;
    }
}
