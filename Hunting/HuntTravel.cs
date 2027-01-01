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
    private bool byAir, triedMount, awaitingMount;
    private int interruptions;

    private bool RouteChanged => s.Nav.Optimization is { Enabled:true, AdaptiveUpdates:true } &&
        (query?.IsCompleted==true || awaitingMount && s.Condition[Mounted]);

    private unsafe bool ActionPending()
    {
        var actions=ActionManager.Instance();
        return actions==null || actions->ActionQueued || s.Condition.Any(Casting,Casting87) ||
            s.Objects.LocalPlayer is not { IsCasting:false };
    }

    private T Call<T>(string endpointName) =>
        s.Pi.GetIpcSubscriber<T>(endpointName).InvokeFunc();

    private bool Loaded(string name) =>
        s.Pi.InstalledPlugins.Any(p=>p.IsLoaded && p.InternalName.Equals(name,StringComparison.OrdinalIgnoreCase));

    // The Core route is caller-owned. Cancel our query and stop only
    // a route whose destination still matches the one passed to Follow.
    private void Halt()
    {
        awaitingMount=false;
        var mine=endpoint;
        var sent=positionRoute;
        positionRoute=null;
        endpoint=null;
        query=null;
        routeCancel?.Cancel();
        routeCancel?.Dispose();
        routeCancel=null;
        if (mine.HasValue && s.Nav.Compatible && s.Nav.Owns &&
            s.Nav.Waypoints is {} remaining &&
            HuntRules.Owns(mine,remaining) && HuntPosition.Owned(sent,remaining))
            s.Nav.Stop();
    }

    private bool OtherMovement()
    {
        if (!s.Nav.Compatible) return false;
        if (s.Nav.Busy && !s.Nav.Owns) return true;
        if (!s.Nav.Owns || fieldEvasion?.OwnsPath()==true) return false;
        var remaining=s.Nav.Waypoints;
        return !HuntRules.Owns(endpoint,remaining) || !HuntPosition.Owned(positionRoute,remaining);
    }

    internal unsafe HuntResult Dismount(long now)
    {
        if (ActionPending()) return Running("Waiting for the current action before dismounting.");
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
        var prefs=s.Nav.TravelPreferences;
        if (!allowTeleport || prefs.UseAetherytes==false) return Blocked($"Travel to {destinationName} or enable paid teleports.");
        if (!Loaded("Lifestream")) return Blocked("Load Lifestream for cross-zone travel.");
        if (!s.Nav.Compatible) return Blocked("Load MappingTheRealm before traveling to a hunting location.");
        if (s.Condition[InCombat]) return Pause("Resolve combat before teleporting.");
        if (s.Condition[Mounted]) return Dismount(now);
        if (ActionPending() || s.Condition[InFlight]) return Running("Waiting for travel readiness.");
        var crystal=s.Aetherytes.Where(a=>a.TerritoryId==via && a.AetheryteId>0 && a.SubIndex==0 &&
                prefs.ExcludedAetheryteIds?.Contains(a.AetheryteId)!=true &&
                (!viaIdyllshire || a.AetheryteId==Hinterlands.Plaza) &&
                !a.IsSharedHouse && !a.IsApartment && a.Ward==0 && a.Plot==0)
            .OrderBy(a=>a.GilCost).ThenBy(a=>a.AetheryteId).FirstOrDefault();
        var ui=UIState.Instance();
        if (crystal==null || ui==null || !ui->IsAetheryteUnlocked(crystal.AetheryteId))
            return Blocked("No attuned field aetheryte in "+destinationName+".");
        if (prefs.MaximumCost>=0) maxGil=Math.Min(maxGil,prefs.MaximumCost);
        if (prefs.MinimumGilReserve>0)
        {
            var inventory=InventoryManager.Instance();
            var wallet=inventory==null?null:inventory->GetInventoryContainer(InventoryType.Currency);
            if (wallet==null || !wallet->IsLoaded || inventory->GetGil()<(long)crystal.GilCost+prefs.MinimumGilReserve)
                return Blocked("The teleport would leave too little gil or the current balance is unavailable.");
        }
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

    // Let Core land and dismount before scanning for a target or starting an action.
    // Keep the overall hunt and target deadlines, and defer only the local stall check.
    private HuntResult? FieldRecovery(long now,bool combat)
    {
        if (!endpoint.HasValue || positionRoute!=null) return null;
        if (!s.Nav.Owns)
            return s.Nav.ObstacleBlocked ? Pause("No safe detour to the hunt. Check the route and resume.") : null;
        if (!s.Nav.RecoveringObstacle) return null;
        if (combat || OtherMovement()) return Pause("Combat or another controller interrupted the hunting detour.");
        movedAt=now;
        return Running("Recovering the route to the hunting location.");
    }

    private unsafe HuntResult Navigate(Vector3 here,Vector3 goal,bool precise,long now,bool positioning=false,bool crossing=false)
    {
        if (!s.Nav.Compatible) return Blocked("Move within casting range or load MappingTheRealm.");
        var travel=s.Nav.TravelPreferences;
        var optimize=s.Nav.Optimization;
        var am=ActionManager.Instance();
        bool committed=ActionPending();
        bool transition=s.Condition.Any(Mounting,Mounting71,MountOrOrnamentTransition,BetweenAreas,BetweenAreas51);
        if (committed && (endpoint.HasValue || query!=null)) Halt();
        if (!HuntRules.RouteReady(optimize.Enabled,optimize.FastMounting,optimize.AdaptiveUpdates,
                awaitingMount,s.Condition[Mounted],query?.IsCompleted==true,committed,transition,now,nextRoute))
            return Running(committed?"Holding movement for the current action.":"Waiting for movement.");
        awaitingMount=false;
        nextRoute=now+200;
        if (!s.Nav.IsReady)
        {
            if (waitingMesh==0) waitingMesh=now;
            if (now-waitingMesh>45000) return Unavailable("Navigation mesh did not load.");
            return Running("Waiting for the navigation mesh.");
        }
        waitingMesh=0;
        if (OtherMovement()) return Pause("Another controller is using MappingTheRealm.");
        if (!s.Nav.Reserve("Field learning")) return Pause("Navigation control unavailable. "+s.Nav.Status);
        if (endpoint is { } end)
        {
            if (s.Nav.Owns)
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
            bool following=HuntRules.RecoverableApproach(positioning,crossing,s.Condition[InCombat])
                ? s.Nav.FollowRecoverable(task.Result,byAir,
                    validateDetour:(start,detour)=>HuntRules.ValidRoute(start,destination,detour))
                : s.Nav.Follow(task.Result,byAir);
            if (!following) return Pause("MTR could not start movement. "+s.Nav.Status);
            nextRoute=now+400;
            return Running(byAir?"Starting flight.":"Approaching on foot.");
        }
        float distance=Horizontal(here,goal);
        var state=PlayerState.Instance();
        bool flyingAllowed=travel.UseFlight!=false && state!=null && state->CanFly && s.Nav.CanFly;
        bool useful=optimize.Enabled && optimize.FastMounting ?
            optimize.ShouldMount(distance,flyingAllowed,afterTeleport:teleportAt!=0) : distance>55;
        if (!positioning && !crossing && !s.Condition[Mounted] && !s.Condition[InCombat] &&
            !triedMount && useful && travel.UseMount!=false && am!=null && am->AnimationLock<=0)
        {
            triedMount=true;
            bool sent=travel.UseMountRoulette!=true && travel.MountId is uint id && id>0 &&
                state!=null && state->IsMountUnlocked(id) && am->GetActionStatus(ActionType.Mount,id)==0
                ? am->UseAction(ActionType.Mount,id)
                : travel.UseMountRoulette!=false && am->GetActionStatus(ActionType.GeneralAction,9)==0 &&
                    am->UseAction(ActionType.GeneralAction,9);
            if (sent)
            {
                awaitingMount=true;
                nextRoute=now+3000;
                return Running("Mounting for the hunting route.");
            }
        }
        var floor=s.Nav.Floor(goal with {Y=goal.Y+3},false,precise?4f:24f);
        if (floor==null || !float.IsFinite(floor.Value.Y) || Horizontal(floor.Value,goal)>(precise?5:32))
            return Unavailable("No reachable ground at the indicated location.");
        byAir=!positioning && !crossing && (s.Condition[InFlight] || distance>40 && s.Condition[Mounted] &&
            flyingAllowed && (!optimize.Enabled || optimize.PreferFlight) && s.Nav.Landable(floor.Value)!=false);
        routeStart=here;
        destination=floor.Value;
        queryAt=now;
        routeCancel=new CancellationTokenSource();
        query=s.Nav.Calculate(here,destination,byAir,routeCancel.Token);
        _=query.ContinueWith(t=>{ _=t.Exception; },CancellationToken.None,TaskContinuationOptions.OnlyOnFaulted,TaskScheduler.Default);
        return Running("Requesting a route from MappingTheRealm.");
    }
}
