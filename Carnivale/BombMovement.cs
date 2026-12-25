using System.Numerics;
using Dalamud.Game.ClientState.Objects.SubKinds;
using static SentinelAzure.BombRules;

namespace SentinelAzure;

internal sealed partial class Bombs
{
    private List<Vector3>? route;
    private long walkingAt;

    private bool Navigator=>s.Nav.Compatible;
    private IReadOnlyList<Vector3> Waypoints()=>s.Nav.Waypoints;

    private void StopWalking()
    {
        var current=route;
        route=null;
        walkingAt=0;
        if (current!=null && Navigator && OwnsPath(current,Waypoints()))
            s.Nav.Stop();
    }

    // Routes stay entirely on the level arena floor. MappingTheRealm follows at
    // most two checked segments, never a blind path through the Act 2 pillars.
    private HuntResult? Position(IPlayerCharacter player,Vector2 here,GasBomb[] bombs,
        ISet<int> equipped,ISet<int> ready,long now)
    {
        bool nav=Navigator;
        bool urgent=bombs.Any(x=>x.SecondsLeft<=9);
        if (nav)
        {
            var live=Waypoints();
            if (s.Nav.Busy && !s.Nav.Owns || live.Count>0 && !OwnsPath(route,live))
                return Pause("Another controller is moving the character. Stop it before resuming.");
            if (route!=null)
            {
                Vector2 end=new(route[^1].X,route[^1].Z);
                if (now-walkingAt>8500) return Pause("Arena movement stalled. Move to the center before resuming.");
                if (urgent || Vector2.Distance(end,here)<.45f || live.Count==0)
                {
                    StopWalking();
                    return Action("Settling into casting position.");
                }
                return Action("Moving into casting position.");
            }
        }
        else if (route!=null) return Pause("MappingTheRealm stopped during arena movement.");

        if (Vector2.Distance(here,Center)<.65f) centered=true;
        int range=equipped.Overlaps([1,31,63])?25:15;
        bool outOfRange=bombs.Any(x=>!InReach(x,here,range));
        if (!centered || outOfRange && Vector2.Distance(here,Center)>1)
        {
            if (nav && (!urgent || outOfRange))
            {
                var movement=Walk(player.Position,Center,now,"Moving to the arena center.");
                if (movement!=null) return movement;
            }
            if (outOfRange && !urgent) return Action("Move to the arena center or enable MappingTheRealm.");
        }
        // A short step away from the cluster puts every bomb in front of the
        // caster for a wind line or a cone. Never step during a channel.
        if (nav && !shifted && !urgent && !equipped.Contains(97) && equipped.Contains(31) &&
            (equipped.Contains(50) || equipped.Contains(109) || act==2 && ready.Contains(103)) &&
            bombs.Length>1 && bombs.All(x=>InReach(x,Center,2)) && Vector2.Distance(here,Center)<1)
        {
            shifted=true;
            return Walk(player.Position,Center+new Vector2(0,4.5f),now,"Lining up the grouped bombs.");
        }
        // A volley can push a whole group against one wall. Close the gap
        // once for a second line or pull, without chasing scattered bombs.
        if (nav && equipped.Overlaps([97,50]) && CloseOnPack(here,bombs,equipped.Contains(97)) is {} stop)
            return Walk(player.Position,stop,now,"Closing on the group for another area attack.");
        return null;
    }

    private HuntResult? Walk(Vector3 start,Vector2 end,long now,string status)
    {
        var points=Route(start,end,act);
        if (points.Count==0) return null;
        route=points;
        walkingAt=now;
        if (!s.Nav.Follow(points,false)) return Pause("MTR could not start movement. "+s.Nav.Status);
        return Action(status);
    }
}
