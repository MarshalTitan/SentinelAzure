using System.Numerics;
using static SentinelAzure.StageCombatRules;

namespace SentinelAzure;

internal sealed unsafe partial class StageCombat
{
    private List<Vector3>? route;
    private long movedAt;
    private Vector3 lastPosition;
    private bool Nav=>s.Pi.InstalledPlugins.Any(p=>p.IsLoaded &&
        p.InternalName.Equals("vnavmesh",StringComparison.OrdinalIgnoreCase));
    private T NavRead<T>(string name)=>s.Pi.GetIpcSubscriber<T>("vnavmesh."+name).InvokeFunc();
    private List<Vector3> Remaining()=>NavRead<List<Vector3>>("Path.ListWaypoints");
    private bool ExternalRoute()=>Nav && (NavRead<bool>("SimpleMove.PathfindInProgress") ||
        NavRead<bool>("Path.IsRunning") && !Owns(route,Remaining()));

    private void Halt()
    {
        var previous=route;
        route=null;
        movedAt=0;
        if (previous!=null && Nav && Owns(previous,Remaining()))
            s.Pi.GetIpcSubscriber<object>("vnavmesh.Path.Stop").InvokeAction();
    }

    private HuntResult Walk(Vector3 here,Vector2 point,string why,long now)
    {
        Vector2 center=new(100,100);
        float radius=SmallArena(active,Act)?15.6f:24.6f;
        if (Vector2.Distance(point,center)>radius) point=center+radius*Vector2.Normalize(point-center);
        Vector3 goal=new(point.X,here.Y,point.Y);
        if (Vector3.DistanceSquared(here,goal)<.16f)
        {
            Halt();
            return Running(why);
        }
        if (!Nav) return Pause("Stage positioning needs vnavmesh. "+why);
        if (route!=null && Vector3.DistanceSquared(goal,route[^1])>.64f) Halt();
        if (route!=null && NavRead<bool>("Path.IsRunning"))
        {
            if (Vector3.DistanceSquared(lastPosition,here)>.16f) { lastPosition=here; movedAt=now; }
            if (now-movedAt>3800) return Pause("Arena movement stalled. Check obstacles and navigation.");
            return Running(why);
        }
        var path=StageFloor.Path(active,Act,here,point);
        if (path.Count==0) return Pause("No safe route around the arena walls. "+why);
        if (ExternalRoute()) return Pause("Another plugin is moving the character.");
        route=path;
        lastPosition=here;
        movedAt=now;
        s.Pi.GetIpcSubscriber<List<Vector3>,bool,object>("vnavmesh.Path.MoveTo").InvokeAction(path,false);
        return Running(why);
    }
}

// The same map has different temporary walls depending on the act. Test
// visibility on the level floor using the encounter's actual layout, then
// provide vnavmesh with a short list of corners around any obstruction.
internal static class StageFloor
{
    private enum Walls { Open, Diamond, Pillars, Corners }
    private static Walls Layout(int stage,int act)=>(stage,act) switch
    {
        (6,1) or (14,2)=>Walls.Diamond,
        (7,2)=>Walls.Pillars,
        (7,3) or (8,2) or (14,1)=>Walls.Corners,
        _=>Walls.Open
    };
    private static bool Blocked(Vector2 point,Walls walls)
    {
        float x=Math.Abs(point.X-100),z=Math.Abs(point.Y-100);
        return walls switch
        {
            Walls.Diamond=>x+z<7.55f,
            Walls.Pillars=>Math.Abs(x-10)+Math.Abs(z-10)<3.55f,
            Walls.Corners=>x is >4.6f and <15.4f && point.Y is >94.1f and <95.4f ||
                x is >4.6f and <5.9f && point.Y is >88.6f and <95.4f,
            _=>false
        };
    }

    private static bool Clear(Vector2 a,Vector2 b,Walls walls)
    {
        int steps=(int)MathF.Ceiling(Vector2.Distance(a,b)*6);
        for (int i=1;i<=steps;i++)
            if (Blocked(Vector2.Lerp(a,b,(float)i/steps),walls)) return false;
        return true;
    }

    internal static List<Vector3> Path(int stage,int act,Vector3 location,Vector2 to)
    {
        Vector2 from=new(location.X,location.Z);
        if (!InArena(from) || !InArena(to) || !float.IsFinite(location.Y)) return [];
        var walls=Layout(stage,act);
        Vector3 Ground(Vector2 v)=>new(v.X,location.Y,v.Y);
        if (walls==Walls.Open || Clear(from,to,walls)) return [Ground(to)];
        if (Blocked(to,walls)) return [];
        List<Vector2> nodes=[from,to];
        void Corners(Vector2 center,float offset)
        {
            nodes.Add(center+Vector2.UnitX*offset);
            nodes.Add(center-Vector2.UnitX*offset);
            nodes.Add(center+Vector2.UnitY*offset);
            nodes.Add(center-Vector2.UnitY*offset);
        }
        if (walls==Walls.Diamond) Corners(new(100,100),8.5f);
        else if (walls==Walls.Pillars)
        {
            for (int x=90;x<=110;x+=20)
            for (int z=90;z<=110;z+=20) Corners(new(x,z),4.5f);
        }
        else foreach (int side in new[]{-1,1})
        {
            foreach (var p in new Vector2[]{new(4,88),new(6.5f,88),new(4,96),new(16,96),new(16,93),new(6.5f,93)})
                nodes.Add(new(100+side*p.X,p.Y));
        }
        var best=Enumerable.Repeat(float.PositiveInfinity,nodes.Count).ToArray();
        var parent=new int[nodes.Count];
        var queue=new PriorityQueue<int,float>();
        best[0]=0;
        queue.Enqueue(0,0);
        while (queue.TryDequeue(out var at,out var cost))
        {
            if (at==1) break;
            if (cost>best[at]) continue;
            for (int i=1;i<nodes.Count;i++)
            {
                float next=cost+Vector2.Distance(nodes[at],nodes[i]);
                if (next>=best[i] || !Clear(nodes[at],nodes[i],walls)) continue;
                best[i]=next;
                parent[i]=at;
                queue.Enqueue(i,next);
            }
        }
        if (!float.IsFinite(best[1])) return [];
        var path=new List<Vector3>();
        for (int i=1;i!=0;i=parent[i]) path.Add(Ground(nodes[i]));
        path.Reverse();
        return path;
    }
}
