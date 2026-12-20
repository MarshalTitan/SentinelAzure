using System.Numerics;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using MapRow=Lumina.Excel.Sheets.Map;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace SentinelAzure;

internal sealed partial class Hunter
{
    private Task<List<Vector3>>? query;
    private CancellationTokenSource? routeCancel;
    private Vector3 routeStart, destination, lastPosition;
    private Vector3? endpoint;
    private Vector3[]? positionRoute;
    private long queryAt, movedAt, nextRoute, waitingMesh, dismountAt;
    private bool byAir, triedMount;
    private int interruptions;

    private T Call<T>(string endpointName) =>
        s.Pi.GetIpcSubscriber<T>(endpointName).InvokeFunc();

    private bool Loaded(string name) =>
        s.Pi.InstalledPlugins.Any(p=>p.IsLoaded && p.InternalName.Equals(name,StringComparison.OrdinalIgnoreCase));

    // The route list belongs to vnavmesh. Cancel our own query and stop only
    // a route whose destination still matches the one passed to MoveTo.
    private void Halt()
    {
        var mine=endpoint;
        var sent=positionRoute;
        positionRoute=null;
        endpoint=null;
        query=null;
        routeCancel?.Cancel();
        routeCancel?.Dispose();
        routeCancel=null;
        if (mine.HasValue && Loaded("vnavmesh") && Call<bool>("vnavmesh.Path.IsRunning") &&
            Call<List<Vector3>>("vnavmesh.Path.ListWaypoints") is {} remaining &&
            HuntRules.Owns(mine,remaining) && HuntPosition.Owned(sent,remaining))
            s.Pi.GetIpcSubscriber<object>("vnavmesh.Path.Stop").InvokeAction();
    }

    private bool OtherMovement()
    {
        if (!Loaded("vnavmesh")) return false;
        if (Call<bool>("vnavmesh.SimpleMove.PathfindInProgress")) return true;
        if (!Call<bool>("vnavmesh.Path.IsRunning")) return false;
        var remaining=Call<List<Vector3>>("vnavmesh.Path.ListWaypoints");
        return !HuntRules.Owns(endpoint,remaining) || !HuntPosition.Owned(positionRoute,remaining);
    }

    internal unsafe HuntResult Dismount(long now)
    {
        if (dismountAt==0) dismountAt=now;
        if (now-dismountAt>12000) return Pause("Land and dismount before resuming.");
        if (now>=nextRoute)
        {
            var am=ActionManager.Instance();
            if (am!=null && am->GetActionStatus(ActionType.GeneralAction,23)==0)
                am->UseAction(ActionType.GeneralAction,23);
            nextRoute=now+1200;
        }
        return Running("Landing and dismounting.");
    }

    private unsafe HuntResult Travel(AzureSource site,bool allowTeleport,int maxGil,long now)
    {
        bool viaIdyllshire=Hinterlands.Poroggo(site);
        if (!arrived && viaIdyllshire && s.Client.TerritoryType==Hinterlands.City)
            return CrossHinterlands(now);
        uint via=viaIdyllshire ? Hinterlands.City : zone;
        string destinationName=viaIdyllshire ? "Idyllshire" : site.Location;
        if (arrived || s.Client.TerritoryType!=origin)
            return Pause("The zone changed unexpectedly. Review the destination.");
        if (teleportAt!=0)
            return now-teleportAt>90000 ? Pause("Teleport unconfirmed. Check your zone and any pending prompts.") :
                Running("Waiting for arrival in "+destinationName+".");
        if (!allowTeleport) return Blocked($"Travel to {destinationName} or enable paid teleports.");
        if (!Loaded("Lifestream")) return Blocked("Load Lifestream for cross-zone travel.");
        if (!Loaded("vnavmesh")) return Blocked("Load vnavmesh before traveling to a hunting location.");
        if (s.Condition[InCombat]) return Pause("Resolve combat before teleporting.");
        if (s.Condition[Mounted]) return Dismount(now);
        if (s.Condition[Casting] || s.Condition[InFlight]) return Running("Waiting for travel readiness.");
        var crystal=s.Aetherytes.Where(a=>a.TerritoryId==via && a.AetheryteId>0 && a.SubIndex==0 &&
                (!viaIdyllshire || a.AetheryteId==Hinterlands.Plaza) &&
                !a.IsSharedHouse && !a.IsApartment && a.Ward==0 && a.Plot==0)
            .OrderBy(a=>a.GilCost).ThenBy(a=>a.AetheryteId).FirstOrDefault();
        var ui=UIState.Instance();
        if (crystal==null || ui==null || !ui->IsAetheryteUnlocked(crystal.AetheryteId))
            return Blocked("No attuned field aetheryte in "+destinationName+".");
        if (crystal.GilCost>maxGil)
            return Blocked($"Teleport to {destinationName} costs {crystal.GilCost} gil, above your limit.");
        if (Call<bool>("Lifestream.IsBusy") || OtherMovement()) return Pause("Another travel provider is busy.");
        teleportAt=now;
        if (!s.Pi.GetIpcSubscriber<uint,byte,bool>("Lifestream.Teleport").InvokeFunc(crystal.AetheryteId,0))
            return Pause("Teleport was rejected. Check travel readiness and your gil balance.");
        return Running($"Teleporting to {destinationName} · {crystal.GilCost} gil.");
    }

    private Vector3? MapPoint(AzureSource source)
    {
        if (!HuntRules.ValidPoint(source)) return null;
        var map=s.Data.GetExcelSheet<MapRow>().GetRowOrDefault(s.Client.MapId);
        if (!map.HasValue || map.Value.TerritoryType.RowId!=zone || map.Value.SizeFactor==0) return null;
        var link=new MapLinkPayload(zone,map.Value.RowId,source.X,source.Y);
        var point=new Vector3(link.RawX/1000f,1000f,link.RawY/1000f);
        return MathF.Abs(point.X)<1050 && MathF.Abs(point.Z)<1050 ? point : null;
    }

    internal static float Horizontal(Vector3 a, Vector3 b) =>
        Vector2.Distance(new(a.X,a.Z),new(b.X,b.Z));

    private unsafe HuntResult Navigate(Vector3 here,Vector3 goal,bool precise,long now,bool positioning=false,bool crossing=false)
    {
        if (!Loaded("vnavmesh")) return Blocked("Move within casting range or load vnavmesh.");
        if (now<nextRoute) return Running("Waiting for movement.");
        nextRoute=now+200;
        if (!Call<bool>("vnavmesh.Nav.IsReady"))
        {
            if (waitingMesh==0) waitingMesh=now;
            if (now-waitingMesh>45000) return Unavailable("Navigation mesh did not load.");
            return Running("Waiting for the navigation mesh.");
        }
        waitingMesh=0;
        if (OtherMovement()) return Pause("Another controller is using vnavmesh.");
        if (endpoint is { } end)
        {
            if (Call<bool>("vnavmesh.Path.IsRunning"))
            {
                if (Vector3.DistanceSquared(lastPosition,here)>=4f)
                { movedAt=now; lastPosition=here; }
                if (now-movedAt>12000) return Unavailable("Movement stalled on the way to the enemy.");
                if (precise && Horizontal(end,goal)>12f)
                { Halt(); return Running("Updating the route to the moving enemy."); }
                return Running(byAir?"Flying to the hunting location.":"Following the hunting route.");
            }
            endpoint=null;
            if (Vector3.Distance(here,end)>6f && ++interruptions>1)
                return Unavailable("Movement ended short of the destination.");
        }
        if (query is { } task)
        {
            if (now-queryAt>15000) return Unavailable("The route calculation timed out.");
            if (!task.IsCompleted) return Running("Calculating a route.");
            query=null;
            routeCancel?.Dispose();
            routeCancel=null;
            if (!task.IsCompletedSuccessfully || !HuntRules.ValidRoute(routeStart,destination,task.Result))
                return Unavailable("No valid route to this enemy. Check terrain or coordinates.");
            if (crossing && !Hinterlands.InGate(task.Result[^1],goal))
                return Unavailable("The path ends outside the Idyllshire gate.");
            if (Vector3.DistanceSquared(routeStart,here)>16 || byAir && !s.Condition[Mounted])
                return Pause("Movement or mount changed while calculating the route.");
            if (precise && Horizontal(destination,goal)>12f) return Running("Enemy moved. Rechecking route.");
            if (positioning && !PathClear(here,task.Result))
                return Pause("No short clear route to the learning position. Check nearby enemies or terrain.");
            movedAt=now;
            lastPosition=here;
            endpoint=task.Result[^1];
            positionRoute=positioning || crossing ? task.Result.ToArray() : null;
            s.Pi.GetIpcSubscriber<List<Vector3>,bool,object>("vnavmesh.Path.MoveTo").InvokeAction(task.Result,byAir);
            nextRoute=now+400;
            return Running(byAir?"Starting flight.":"Approaching on foot.");
        }
        float distance=Horizontal(here,goal);
        if (!positioning && !crossing && !s.Condition[Mounted] && !triedMount && distance>55)
        {
            triedMount=true;
            var am=ActionManager.Instance();
            if (am!=null && am->GetActionStatus(ActionType.GeneralAction,9)==0 &&
                am->UseAction(ActionType.GeneralAction,9))
            {
                nextRoute=now+3000;
                return Running("Mounting for the hunting route.");
            }
        }
        var floor=s.Pi.GetIpcSubscriber<Vector3,bool,float,Vector3?>("vnavmesh.Query.Mesh.PointOnFloor")
            .InvokeFunc(goal with {Y=goal.Y+3},false,precise?4f:24f);
        if (floor==null || !float.IsFinite(floor.Value.Y) || Horizontal(floor.Value,goal)>(precise?5:32))
            return Unavailable("No reachable ground at the indicated location.");
        var state=PlayerState.Instance();
        byAir=!positioning && !crossing && (s.Condition[InFlight] || distance>40 && s.Condition[Mounted] && state!=null && state->CanFly);
        routeStart=here;
        destination=floor.Value;
        queryAt=now;
        routeCancel=new CancellationTokenSource();
        query=s.Pi.GetIpcSubscriber<Vector3,Vector3,bool,CancellationToken,Task<List<Vector3>>>("vnavmesh.Nav.PathfindCancelable")
            .InvokeFunc(here,destination,byAir,routeCancel.Token);
        _=query.ContinueWith(t=>{ _=t.Exception; },CancellationToken.None,TaskContinuationOptions.OnlyOnFaulted,TaskScheduler.Default);
        return Running("Requesting a route from vnavmesh.");
    }
}
