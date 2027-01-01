using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;
using static SentinelAzure.ApproachRules;

namespace SentinelAzure;

internal static class ApproachRules
{
    internal const uint Nald=130, Thal=131, Plaza=9;
    internal enum Leg { Start, Teleport, Shard, Crossing, Final }

    // Ul'dah w1t2/level/planevent.lgb, QST_JobAoz000, instances 7735774 and
    // 7875972. Coordinates are navigation hints, never proof of arrival.
    internal static readonly Vector3 Attendant=new(17.0069f,12,100.3143f);
    internal static bool IsAttendant(uint id,Vector3 pos) =>
        id is 1026926 or 1028432 && Vector3.DistanceSquared(pos,Attendant)<9;
    internal static bool InReach(uint zone,Vector3 here,uint id,Vector3 pos,bool targetable) =>
        zone==Thal && targetable && IsAttendant(id,pos) && Vector3.DistanceSquared(here,pos)<=2.75f*2.75f;

    // w1t1/level/planmap.lgb LVD_zone_01. Every one of these exit volumes
    // explicitly targets territory 131. Avoid gates into Thanalan (140,141).
    private static readonly Vector3[] Exits=[
        new(-9.751048f,12.18235f,-36.04076f),    // 2377071
        new(-114.642f,10.6998f,9.851842f),      // 2377078
        new(-115.583f,11.05299f,-8.992299f),    // 2377082
        new(64.33321f,11.81612f,-82.05218f),    // 2377068
        new(98.8899f,8.211078f,-105.4114f)      // 2377064
    ];
    internal static Vector3[] GatesFrom(Vector3 here) => Exits.OrderBy(p=>Vector3.DistanceSquared(here,p)).ToArray();

    // Miners' Guild is 21 yalms from the attendant. Prefer the lower city.
    private static readonly uint[] Destinations=[36,50,47,35,125];
    internal static uint SelectShard(uint active,Func<uint,bool> available) =>
        active is Plaza or 33 or 34 or 95 && available(active) ? Destinations.FirstOrDefault(available) : 0;
    internal static bool Affordable(uint fare,int limit) => limit>=0 && fare<=limit;
    internal static bool UseWalkingFallback(Leg leg,uint zone,bool busy,long elapsed) =>
        leg==Leg.Shard && zone==Nald && !busy && elapsed>=15000;
    internal static bool Expected(Leg leg,uint origin,uint zone) => leg switch
    {
        Leg.Teleport=>zone==origin || zone==Nald,
        Leg.Shard or Leg.Crossing=>zone is Nald or Thal,
        Leg.Final=>zone==Thal,
        _=>zone==origin
    };
    internal static bool ValidWalk(Vector3 start,Vector3 floor,Vector3 goal,List<Vector3>? path) =>
        HuntRules.ValidRoute(start,floor,path) && Vector3.DistanceSquared(path![^1],floor)<=4 &&
        Hunter.Horizontal(path[^1],goal)<=2 && MathF.Abs(path[^1].Y-goal.Y)<=5;
}

// Own only the movement from the current territory to the Celestium.
// Entry rechecks the live actor before any interaction or dialogue.
internal sealed class Approach(Services services) : IDisposable
{
    private readonly Services s=services;
    private Leg leg;
    private ulong owner;
    private uint origin;
    private long started,legAt,nearAt,walkAt,lastMove,queryAt,waitAt;
    private int interruptions;
    private Vector3 from,floor,previous;
    private Queue<Vector3> gates=new();
    private Vector3? endpoint;
    private CancellationTokenSource? cancel;
    private Task<List<Vector3>>? query;

    private static HuntResult Wait(string text)=>new(Activity.Running,text);
    private static HuntResult Pause(string text)=>new(Activity.Paused,text);
    private bool Loaded(string plugin)=>s.Pi.InstalledPlugins.Any(p=>p.IsLoaded &&
        p.InternalName.Equals(plugin,StringComparison.OrdinalIgnoreCase));
    private T Call<T>(string name)=>s.Pi.GetIpcSubscriber<T>(name).InvokeFunc();
    private bool Mine()=>HuntRules.Owns(endpoint,s.Nav.Waypoints);

    // Never call Lifestream.Abort. Its global task queue has no ownership token.
    private void Halt()
    {
        try
        {
            query=null;
            cancel?.Cancel();
            cancel?.Dispose();
            cancel=null;
            if (endpoint.HasValue && s.Nav.Compatible && s.Nav.Owns && Mine())
                s.Nav.Stop();
        }
        finally { endpoint=null; }
    }

    internal void Stop()
    {
        try { Halt(); }
        catch (Exception e) { s.Log.Warning("Could not verify the Celestium route stop ({Reason}).",e.GetType().Name); }
        owner=origin=0;
        started=legAt=nearAt=walkAt=lastMove=queryAt=waitAt=0;
        leg=Leg.Start;
        interruptions=0;
        gates.Clear();
    }
    public void Dispose()=>Stop();

    internal HuntResult Tick(Progress progress,bool allowTeleport,int maxGil,long now)
    {
        HuntResult result;
        try { result=Travel(progress,allowTeleport,maxGil,now); }
        catch (Exception ex)
        {
            s.Log.Warning(ex,"Azure stopped Celestium travel.");
            result=Pause("Celestium route interrupted. Check Lifestream and MappingTheRealm.");
        }
        if (result.State!=Activity.Running) Stop();
        return result;
    }

    private HuntResult Travel(Progress progress,bool allowTeleport,int maxGil,long now)
    {
        if (owner!=0 && now-started>240000) return Pause("Travel to the Celestium timed out. Check the route and resume.");
        if (!s.Client.IsLoggedIn || s.Condition[LoggingOut]) return Pause("Celestium travel stopped at logout.");
        if (s.Condition.Any(BetweenAreas,BetweenAreas51)) return Wait("Changing areas on the way to the Celestium.");
        if (!progress.Valid || !progress.OnBlue || s.Client.IsPvP || !s.Player.IsLoaded || s.Player.ContentId==0 ||
            s.Objects.LocalPlayer is not {IsDead:false} player)
            return Pause("Check Blue Mage and character readiness before traveling.");
        uint zone=s.Client.TerritoryType;
        if (owner==0)
        {
            owner=s.Player.ContentId;
            origin=zone;
            started=legAt=now;
        }
        if (owner!=s.Player.ContentId || !Expected(leg,origin,zone))
            return Pause("Character or destination changed. Check your location before resuming.");
        if (s.Condition.Any(InCombat,BoundByDuty,BoundByDuty56,BoundByDuty95,TradeOpen,InDutyQueue,Unconscious))
            return Pause("Leave combat, duty, queue or trade before traveling to the Celestium.");
        if (zone==0 || progress.Territory!=zone) return Wait("Verifying the new territory.");

        bool life=Loaded("Lifestream");
        bool busy=life && Call<bool>("Lifestream.IsBusy");
        bool nav=s.Nav.Compatible;
        // ArenaRun also checks combat, quest and duty controllers before this call.
        if (nav && (s.Nav.Busy && !s.Nav.Owns ||
                s.Nav.Owns && !Mine()))
            return Pause("Another controller is moving the character. Pause it and resume.");
        if (busy && leg is not (Leg.Teleport or Leg.Shard)) return Pause("Another Lifestream trip is active.");
        if (leg==Leg.Teleport && (zone!=Nald || busy))
            return now-legAt>90000 ? Pause("Ul'dah teleport not confirmed. Check travel prompts and resume.") :
                Wait("Waiting for arrival at Ul'dah Aetheryte Plaza.");
        bool walkInstead=UseWalkingFallback(leg,zone,busy,now-legAt);
        if (leg==Leg.Shard && (zone!=Thal || busy) && !walkInstead)
            return now-legAt>45000 ? Pause("Aethernet transfer not confirmed. Check the active shard and resume.") :
                Wait("Taking the aethernet to the Steps of Thal.");

        if (zone==Thal && s.Gui.GetAddonByName("AOZContentBriefing").IsVisible &&
            s.Objects.Any(o=>o.ObjectKind==ObjectKind.EventNpc && o.Address!=0 &&
                InReach(zone,player.Position,o.BaseId,o.Position,o.IsTargetable)))
            return new(Activity.Learned,"Checking the open Celestium briefing.");
        if (s.Condition.Any(Occupied,OccupiedInEvent,OccupiedInQuestEvent,WatchingCutscene,WatchingCutscene78,
                OccupiedInCutSceneEvent,Casting,Jumping,BeingMoved,MountOrOrnamentTransition))
        {
            if (endpoint.HasValue || query!=null) Halt();
            if (waitAt==0) waitAt=now;
            return now-waitAt>15000 ? Pause("Finish the active interaction before resuming travel.") :
                Wait("Waiting for movement to become available.");
        }
        waitAt=0;
        if (s.Condition.Any(Mounted,InFlight)) return Pause("Land and dismount to continue to the Celestium.");
        var here=player.Position;
        if (zone==Thal)
        {
            if (leg!=Leg.Final)
            {
                Halt();
                // Let MappingTheRealm retire the Nald mesh before asking for a floor
                // in Thal. A player already beside the NPC needs no path.
                walkAt=origin==Thal ? 0 : now+1200;
                leg=Leg.Final;
                legAt=now;
                interruptions=0;
                nearAt=0;
            }
            var npc=s.Objects.FirstOrDefault(o=>o.ObjectKind==ObjectKind.EventNpc && o.Address!=0 &&
                o.GameObjectId is not (0 or 0xE0000000) && o.IsTargetable && IsAttendant(o.BaseId,o.Position));
            if (npc!=null && InReach(zone,here,npc.BaseId,npc.Position,npc.IsTargetable))
            {
                Halt();
                return new(Activity.Learned,"Reached the Celestium attendant.");
            }
            if (npc==null && Vector3.DistanceSquared(here,Attendant)<=6.25f)
            {
                Halt();
                if (nearAt==0) nearAt=now;
                return now-nearAt>10000 ? Pause("No targetable Celestium attendant. Verify The Real Folk Blues.") :
                    Wait("Waiting for the Celestium attendant to appear.");
            }
            return nav ? Walk(here,npc?.Position??Attendant,now) : Pause("Enable MappingTheRealm or approach the Celestium attendant in the Steps of Thal.");
        }
        if (!nav) return Pause("Enable MappingTheRealm to walk to the Celestium.");
        if (zone!=Nald)
        {
            if (!allowTeleport || !life) return Pause("Enable Lifestream teleports or travel to Ul'dah manually.");
            return Teleport(maxGil,now);
        }
        if (leg==Leg.Teleport) { leg=Leg.Start; origin=Nald; legAt=now; }
        if (leg!=Leg.Crossing)
        {
            if (!walkInstead && allowTeleport && life)
            {
                uint active=Call<uint>("Lifestream.GetActiveAetheryte");
                if (active==0 && now-legAt<2200) return Wait("Checking the Ul'dah aethernet.");
                uint shard=SelectShard(active,Attuned);
                if (shard!=0 && s.Pi.GetIpcSubscriber<uint,bool>("Lifestream.AethernetTeleportById").InvokeFunc(shard))
                {
                    leg=Leg.Shard;
                    legAt=now;
                    return Wait("Transferring to the Steps of Thal by aethernet.");
                }
            }
            gates=new(GatesFrom(here));
            leg=Leg.Crossing;
            legAt=now;
        }
        var gate=gates.Peek();
        if (Hunter.Horizontal(here,gate)<=1.5f && MathF.Abs(here.Y-gate.Y)<=5f)
        {
            Halt();
            if (nearAt==0) nearAt=now;
            return now-nearAt>8000 ? Pause("Steps of Thal zone crossing not confirmed. Cross the gate and resume.") :
                Wait("Crossing into the Steps of Thal.");
        }
        return Walk(here,gate,now);
    }

    private unsafe bool Attuned(uint id)
    {
        var row=s.Data.GetExcelSheet<Aetheryte>().GetRowOrDefault(id);
        var ui=UIState.Instance();
        return ui!=null && row is {} a && a.AethernetGroup==3 &&
            a.Territory.RowId==(id is Plaza or 33 or 34 or 95 ? Nald : Thal) && ui->IsAetheryteUnlocked(id);
    }

    private HuntResult Teleport(int maxGil,long now)
    {
        var crystal=s.Aetherytes.FirstOrDefault(a=>a.TerritoryId==Nald && a.AetheryteId==Plaza &&
            a.SubIndex==0 && !a.IsSharedHouse && !a.IsApartment && a.Ward==0 && a.Plot==0);
        if (crystal==null || !Attuned(Plaza)) return Pause("Attune to Ul'dah Aetheryte Plaza or travel to Ul'dah first.");
        if (!Affordable(crystal.GilCost,maxGil))
            return Pause($"Ul'dah costs {crystal.GilCost} gil. Your teleport allowance is {maxGil} gil.");
        if (!s.Pi.GetIpcSubscriber<uint,byte,bool>("Lifestream.Teleport").InvokeFunc(Plaza,0))
            return Pause("Ul'dah teleport was rejected. Check your gil and travel readiness.");
        leg=Leg.Teleport;
        legAt=now;
        return Wait($"Teleporting to Ul'dah Aetheryte Plaza for {crystal.GilCost} gil.");
    }

    private HuntResult Walk(Vector3 here,Vector3 goal,long now)
    {
        string label=leg==Leg.Final?"the Celestium attendant":"the Steps of Thal gate";
        HuntResult Unreachable()
        {
            if (leg!=Leg.Crossing || gates.Count<2) return Pause("No complete walking path to "+label+". Check the city level.");
            gates.Dequeue();
            nearAt=0;
            return Wait("Checking another gate to the Steps of Thal.");
        }
        if (now<walkAt) return Wait("Approaching "+label+".");
        walkAt=now+200;
        if (!s.Nav.IsReady)
            return now-legAt>45000 ? Pause("The Ul'dah navigation mesh did not load.") : Wait("Loading the Ul'dah navigation mesh.");
        if (endpoint.HasValue)
        {
            if (s.Nav.Owns)
            {
                if (s.Nav.RecoveringObstacle)
                {
                    lastMove=now;
                    return Wait("Walking around an obstacle on the way to "+label+".");
                }
                if (Vector3.DistanceSquared(here,previous)>1) { previous=here; lastMove=now; }
                return now-lastMove>12000 ? Pause("Walking stalled. Check the route to "+label+".") : Wait("Walking to "+label+".");
            }
            endpoint=null;
            if (s.Nav.ObstacleBlocked) return Unreachable();
            if (++interruptions>2) return Pause("Movement ended before reaching "+label+".");
        }
        if (query is {} path)
        {
            if (now-queryAt>15000) return Pause("Route calculation timed out.");
            if (!path.IsCompleted) return Wait("Calculating the route to "+label+".");
            query=null;
            cancel?.Dispose();
            cancel=null;
            if (!path.IsCompletedSuccessfully || !ValidWalk(from,floor,goal,path.Result)) return Unreachable();
            if (Vector3.DistanceSquared(from,here)>16) return Pause("You moved during route calculation. Resume to replan.");
            endpoint=path.Result[^1];
            previous=here;
            lastMove=now;
            bool following=leg==Leg.Final
                ? s.Nav.FollowRecoverable(path.Result,false,allowFlight:false,
                    validateDetour:(start,detour)=>ValidWalk(start,floor,goal,detour))
                : s.Nav.Follow(path.Result,false);
            if (!following) return Pause("MTR could not start movement. "+s.Nav.Status);
            walkAt=now+450;
            return Wait("Walking to "+label+".");
        }
        var point=s.Nav.Floor(goal with {Y=goal.Y+3},false,4f);
        if (point is not {} ground || !(Vector3.DistanceSquared(goal,ground)<=25) || Hunter.Horizontal(goal,ground)>2)
            return Unreachable();
        floor=ground;
        from=here;
        queryAt=now;
        cancel=new CancellationTokenSource();
        query=s.Nav.Calculate(here,floor,false,cancel.Token);
        _=query.ContinueWith(t=>{ _=t.Exception; },CancellationToken.None,TaskContinuationOptions.OnlyOnFaulted,TaskScheduler.Default);
        return Wait("Calculating the route to "+label+".");
    }
}
