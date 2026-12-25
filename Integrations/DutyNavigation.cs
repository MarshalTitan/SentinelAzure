using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NativeObject=FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace SentinelAzure;

// Use the installed provider's reversible overrides. Never edit its profile,
// send a duty finder command to AutoDuty or run an unbounded provider loop.
internal sealed class DutyNavigation(Services s)
{
    private const string Prefix="AutoDuty.";
    private readonly Dictionary<uint,string?> paths=[];
    private bool managed,overrides;
    private uint duty;
    private object? handler;
    internal bool Owned=>managed;
    internal string Status {get; private set;}="Waiting for AutoDuty connection test.";
    internal bool Available(uint territory)=>paths.TryGetValue(territory,out var error) && error==null;
    internal string Reason(uint territory)=>paths.GetValueOrDefault(territory,Status)??"AutoDuty path verified";

    internal static Dictionary<string,string> Options()=>new()
    {
        ["Meta.AutoDutyModeEnum"]="Looping",["Meta.DutyModeEnum"]="Regular",
        ["Meta.Unsynced"]="True",["Meta.LoopTimes"]="1",
        ["DutyConfig.AutoManageRotationPluginState"]="False",
        ["DutyConfig.UsingAlternativeRotationPlugin"]="True",
        ["DutyConfig.AutoManageBossModAISettings"]="False",
        ["DutyConfig.AutoManageVnavAlignCamera"]="False",
        ["DutyConfig.AutoExitDuty"]="False",["DutyConfig.LootTreasure"]="False",
        ["DutyConfig.Stuck.StuckReturn"]="False",["DutyConfig.TreatUnsyncAsW2W"]="False",
        ["DutyConfig.W2WJobs"]="None"
    };

    private T Read<T>(string suffix)=>s.Pi.GetIpcSubscriber<T>(Prefix+suffix).InvokeFunc();
    internal bool Idle()=>Read<bool>("IsStopped") && !Read<bool>("IsNavigating") && !Read<bool>("IsLooping");
    // Read-only checks for the separate provider required by AutoDuty 0.0.0.409.
    // Azure never writes to its movement channels.
    private bool AutoDutyState(string key)=>s.Pi.GetIpcSubscriber<bool>("vnavmesh."+key).InvokeFunc();
    private bool Traversing()=>AutoDutyState("Path.IsRunning") || AutoDutyState("SimpleMove.PathfindInProgress");
    internal bool Moving()=>Traversing() || s.Nav.Busy;
    internal bool Mesh()=>s.Nav.IsReady && AutoDutyState("Nav.IsReady");
    private string Value(string name)=>s.Pi.GetIpcSubscriber<string,string>(Prefix+"GetConfig").InvokeFunc(name);
    internal static bool Matches(Func<string,string> read)=>
        Options().All(p=>p.Value.Equals(read(p.Key),StringComparison.OrdinalIgnoreCase));
    private object? Handler()=>s.Commands.Commands.TryGetValue("/autoduty",out var info) &&
        info.Handler.Method.Module.Assembly.GetName().Name=="AutoDuty" ? info.Handler : null;
    // Run sets Looping synchronously. Navigating is set later by the task queue.
    // Neither bit is cleared when AutoDuty pauses to let us get in range.
    internal bool StillOwned()=>managed && handler!=null && ReferenceEquals(handler,Handler()) &&
        !Read<bool>("IsStopped") && Read<bool>("IsLooping") && Matches(Value);

    // Paths can be chosen per job. Reject a path set containing commands,
    // combat actions or changes to the equipped spellbook, even on branches
    // which AutoDuty might skip. Do not deserialize third-party CLR types.
    internal static bool RouteSafe(string json,uint territory=0)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length>2097152) return false;
        JObject root;
        try { root=JObject.Parse(json,new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error}); }
        catch (JsonException) { return false; }
        if (root["Actions"] is not JArray {Count:>0 and <=4096} steps) return false;
        // AutoDuty reads these with case-insensitive Json.NET type binding.
        // Do not allow aliases, reference metadata or alternate CLR types.
        foreach (var obj in root.DescendantsAndSelf().OfType<JObject>())
        {
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in obj.Properties())
            {
                if (!seen.Add(prop.Name)) return false;
                if (!prop.Name.StartsWith('$')) continue;
                if (prop.Name!="$type" || obj.Parent?.Parent is not JProperty { Name:"Conditions" } ||
                    prop.Value.Type!=JTokenType.String || (string?)prop.Value is not
                    ("AutoDuty.Data.PathActionConditionItemCount, AutoDuty" or
                     "AutoDuty.Data.PathActionConditionObjectData, AutoDuty" or
                     "AutoDuty.Data.PathActionConditionJob, AutoDuty")) return false;
            }
        }
        bool route=false;
        for (int i=0;i<steps.Count;i++)
        {
            if (steps[i] is not JObject step || step["Name"]?.Type!=JTokenType.String ||
                step.Properties().Any(p=>p.Name is not ("Tag" or "Name" or "Position" or "Arguments" or "Conditions" or
                    "ConditionsUntil" or "ConditionsWhile" or "Flags" or "Note"))) return false;
            if (step["Arguments"] is not (null or JArray)) return false;
            var args=step["Arguments"] as JArray;
            if (args!=null && args.Any(a=>a.Type!=JTokenType.String)) return false;
            string? arg=args?.Count==1?(string?)args[0]:null;
            switch ((string?)step["Name"])
            {
                case "Boss": case "MoveTo": route=true; break;
                case "<-- Comment -->": case "WaitFor": case "TreasureCoffer": case "JumpTo": break;
                case "StopForCombat" when bool.TryParse(arg,out _): break;
                case "Interactable" when uint.TryParse(arg,out uint obj) && obj>0: break;
                case "KillInRange" when int.TryParse(arg,out int range) && range is >0 and <=50: break;
                case "Wait" when int.TryParse(arg,out int delay) && delay is >=0 and <=30000: break;
                case "Jump" when int.TryParse(arg,out int jump) && jump is >=0 and <=500: break;
                case "Revival" when args is null or {Count:0}: break;
                // Haukke Manor (Hard) clears the sentry target before the door.
                case "Target" when territory is 0 or 350 && arg=="247": break;
                case "ModifyIndex" when step["Conditions"] is JArray {Count:>0} conditions &&
                    conditions.All(c=>c is JObject cond && cond["$type"]!=null) &&
                    arg is [ '+' or '-', .. ] && int.TryParse(arg,out int offset) && offset!=0 &&
                    (long)i+offset>=0 && (long)i+offset<steps.Count: break;
                default: return false;
            }
        }
        return route;
    }
    private string? CheckPath(uint territory)
    {
        if (!s.Pi.GetIpcSubscriber<uint,bool>(Prefix+"ContentHasPath").InvokeFunc(territory))
            return "No AutoDuty path for this dungeon.";
        string directory=Path.Combine(s.Pi.ConfigDirectory.Parent!.FullName,"AutoDuty","paths");
        if (!Directory.Exists(directory)) return "Cannot verify AutoDuty's paths folder.";
        // FileHelper.Update uses (territory)*.json in ALL subdirectories.
        // A job-selected path may be nested below the stock paths.
        var pending=new Stack<DirectoryInfo>();
        pending.Push(new(directory));
        int count=0,folders=0;
        while (pending.TryPop(out var folder))
        {
            if (++folders>512 || folder.Attributes.HasFlag(FileAttributes.ReparsePoint))
                return "Unable to verify linked or excessive AutoDuty path folders.";
            foreach (var sub in folder.EnumerateDirectories()) pending.Push(sub);
            foreach (var file in folder.EnumerateFiles($"({territory})*.json"))
                if (++count>128 || file.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                    file.Length is 0 or >2097152 || !RouteSafe(File.ReadAllText(file.FullName),territory))
                    return "AutoDuty path has unsupported steps. Check custom paths and combat commands.";
        }
        return count==0?"No readable AutoDuty route.":null;
    }

    internal void Refresh(PluginStatus[] providers)
    {
        if (managed || overrides) return;
        paths.Clear();
        bool Has(string name)=>providers.Any(p=>p.Name==name && p.Enabled);
        if (!Has("AutoDuty")) { Status="Install AutoDuty to automate dungeon paths."; return; }
        if (!s.Nav.Compatible || !Has("vnavmesh") || !Has("BossMod") || Has("BossMod Reborn"))
        { Status="Use MTR for Azure and vnavmesh with standard BossMod for AutoDuty. Turn off AI, rotations and auto-targeting."; return; }
        try
        {
            if (Handler()==null ||
                !s.Pi.GetIpcSubscriber<object,bool>(Prefix+"PushConfigOverrides").HasFunction ||
                !s.Pi.GetIpcSubscriber<bool>(Prefix+"PopConfigOverrides").HasFunction ||
                !s.Pi.GetIpcSubscriber<uint,int,bool,object>(Prefix+"Run").HasAction ||
                !s.Pi.GetIpcSubscriber<object>(Prefix+"Stop").HasAction ||
                Options().Keys.Any(k=>string.IsNullOrWhiteSpace(Value(k))))
            { Status="Update AutoDuty for temporary navigation settings."; return; }
            if (!Idle()) { Status="Another AutoDuty session is active."; return; }
            foreach (uint id in DungeonTeachers.All.Where(t=>t.Automatic).Select(t=>t.TerritoryId).Distinct())
            {
                try { paths[id]=CheckPath(id); }
                catch { paths[id]="Unable to read this AutoDuty path."; }
            }
            Status=$"AutoDuty · {paths.Values.Count(x=>x==null)} compatible dungeon paths";
        }
        catch { Status="AutoDuty IPC unavailable. Check its version and connections."; }
    }

    internal string? Preflight(uint territory)
    {
        if (!Available(territory)) return Reason(territory);
        if (managed || overrides || !Idle() || Moving()) return "Another route is already active.";
        if (Handler()==null) return "Check AutoDuty's command registration.";
        // AutoDuty unconditionally enables movement on Run. Respect a user's
        // existing movement block instead of releasing it on their behalf.
        if (s.Nav.Blocked || !s.Nav.Compatible) return s.Nav.Status;
        if (!AutoDutyState("Path.GetMovementAllowed")) return "Movement is disabled in vnavmesh.";
        return CheckPath(territory);
    }

    internal string? Begin(uint territory)
    {
        if (s.Client.TerritoryType!=territory || !s.Duty.IsDutyStarted || !Mesh())
            return "The selected duty or navigation mesh is unavailable.";
        if (Preflight(territory) is {} error) return error;
        if (!s.Nav.Reserve("AutoDuty traversal")) return "Navigation is busy. Check the active route.";
        handler=Handler();
        if (!s.Pi.GetIpcSubscriber<object,bool>(Prefix+"PushConfigOverrides").InvokeFunc(Options()))
        {
            handler=null;
            return "AutoDuty rejected temporary navigation settings. Update AutoDuty.";
        }
        overrides=true;
        bool launched=false;
        try
        {
            if (!Matches(Value) || !Idle()) return "AutoDuty did not confirm exclusive Azure combat control.";
            duty=territory;
            managed=true;
            s.Pi.GetIpcSubscriber<uint,int,bool,object>(Prefix+"Run").InvokeAction(territory,1,true);
            if (!StillOwned()) return "AutoDuty could not start a single supervised path.";
            launched=true;
            overrides=false; // AutoDuty now owns restoration on every route stop.
            return null;
        }
        finally
        {
            if (!launched) Stop();
        }
    }

    // AutoDuty/Managers/ActionsManager.KillInRange stops its path at 30y,
    // even while the target remains out of spell range or behind a corner.
    // Pause that specific running instance before issuing a bounded route.
    private ulong approachId,lastId;
    private long approachAt;
    private int attempts;
    private Vector3 origin,anchor;
    private CancellationTokenSource? cancel;
    private Task<List<Vector3>>? query;
    private Vector3[]? sent;
    private long releaseDeadline;
    internal bool Approaching=>approachId!=0 || releaseDeadline!=0;
    private bool combatPaused;

    // Pause only the AutoDuty instance that Azure started. AutoDuty suspends
    // its task queue and releases movement when paused. Verify that release
    // before giving the controller permission to sidestep.
    internal bool PauseCombat()
    {
        if (combatPaused) return true;
        if (!StillOwned() || Approaching || !Read<bool>("IsNavigating") ||
            !s.Commands.ProcessCommand("/autoduty pause") || !StillOwned()) return false;
        combatPaused=true;
        return true;
    }
    internal bool ResumeCombatRoute()
    {
        if (!combatPaused) return true;
        if (!StillOwned() || Moving() || !s.Commands.ProcessCommand("/autoduty resume") ||
            !StillOwned()) return false;
        combatPaused=false;
        return true;
    }

    // Truncate the computed path along its segments. Never walk the entire
    // route to a mob, cut across a corner, or approach a protected teacher.
    internal static Vector3[]? ShortPath(Vector3 from,Vector3 to,float radius,
        IReadOnlyList<Vector3> path,Vector3[] avoid)
    {
        if (path.Count is 0 or >128 || !(Vector3.Distance(path[^1],to)<=3) ||
            !(radius is >=0 and <=20)) return null;
        float gap=Vector3.Distance(from,to)-radius;
        if (!(gap is >2 and <=32)) return null;
        float budget=gap>24.7f?Math.Clamp(gap-22,3,10):Math.Min(4,gap-2);
        Vector3 prev=from;
        List<Vector3> points=[];
        foreach (var node in path)
        {
            float length=Vector3.Distance(prev,node);
            if (!float.IsFinite(length)) return null;
            if (length<.01f) continue;
            var next=Vector3.Lerp(prev,node,Math.Min(1,budget/length));
            if (Math.Abs(next.Y-from.Y)>3) return null;
            var delta=next-prev;
            foreach (var other in avoid)
            {
                var nearest=prev+delta*Math.Clamp(Vector3.Dot(other-prev,delta)/delta.LengthSquared(),0,1);
                if (Vector3.DistanceSquared(other,nearest)<Math.Min(144,Vector3.DistanceSquared(other,from))-.01f)
                    return null;
            }
            points.Add(next);
            budget-=length;
            if (budget<=.01f) break;
            prev=node;
        }
        return points.Count>0 && Vector3.DistanceSquared(from,points[^1])>.25f?points.ToArray():null;
    }

    internal static bool OwnPath(Vector3[]? issued,List<Vector3> remaining)=>
        issued!=null && remaining.Count>0 && remaining.Count<=issued.Length &&
        issued.AsSpan(issued.Length-remaining.Count).SequenceEqual(remaining.ToArray());

    private void HaltApproach()
    {
        cancel?.Cancel();
        cancel?.Dispose();
        cancel=null;
        query=null;
        if (sent!=null && s.Nav.Owns && OwnPath(sent,s.Nav.Waypoints.ToList()))
            s.Nav.Stop();
        sent=null;
        approachId=0;
    }

    internal unsafe HuntResult Approach(ulong id,Func<IBattleNpc,bool> protectedMob,long now)
    {
        HuntResult Pause(string message)=>new(Activity.Paused,message);
        HuntResult Wait(string message)=>new(Activity.Running,message);
        HuntResult Finish()
        {
            if (approachId!=0)
            {
                HaltApproach();
                releaseDeadline=now+3500;
            }
            // Native StopAsync can outlive this tick. Do not restart the
            // delegated controller until both movement providers are idle.
            if (releaseDeadline!=0 && Moving())
                return now<releaseDeadline ? Wait("Waiting for the short approach to stop.") :
                    Pause("Navigation is still active. Check the paused AutoDuty route.");
            bool resume=releaseDeadline!=0;
            releaseDeadline=0;
            if (resume && (!StillOwned() || !s.Commands.ProcessCommand("/autoduty resume") || !StillOwned()))
                return Pause("AutoDuty could not resume the dungeon route.");
            return new(Activity.Unavailable,"Rechecking the selected dungeon target.");
        }
        try
        {
            if (combatPaused || !StillOwned() || s.Client.TerritoryType!=duty || !s.Duty.IsDutyStarted ||
                !s.Framework.IsInFrameworkUpdateThread || !Mesh() || !AutoDutyState("Path.GetMovementAllowed") ||
                s.Objects.LocalPlayer is not {IsDead:false,Address:not 0} player ||
                s.Condition.Any(BetweenAreas,BetweenAreas51,LoggingOut,Occupied,WatchingCutscene,WatchingCutscene78))
                return Pause("The supervised dungeon route is no longer available.");
            if (releaseDeadline!=0 || !Read<bool>("IsNavigating")) return Finish();
            if (Approaching) id=approachId;
            if (id is 0 or 0xE0000000 || s.Condition[InCombat] || player.IsCasting ||
                s.Targets.Target is not IBattleNpc { IsTargetable:true,IsDead:false,Address:not 0,CurrentHp:>0 } mob ||
                mob.GameObjectId!=id || mob.BattleNpcKind!=BattleNpcSubKind.Combatant ||
                mob.CurrentHp!=mob.MaxHp || mob.TargetObjectId is not (0 or 0xE0000000) ||
                (mob.StatusFlags&(StatusFlags.Friend|StatusFlags.InCombat))!=0 || protectedMob(mob))
                return Finish();
            var here=player.Position;
            float gap=Vector3.Distance(here,mob.Position)-mob.HitboxRadius;
            if (gap>32 || gap<=24.7f && DungeonCombat.MayFace(ActionManager.GetActionInRangeOrLoS(
                11385,(NativeObject*)player.Address,(NativeObject*)mob.Address))) return Finish();
            if (!Approaching)
            {
                if (Moving()) return Wait("AutoDuty is approaching the selected target.");
                if (id!=lastId || now-approachAt>30000) attempts=0;
                if (++attempts>3) return Pause("Could not reach the selected enemy. Check the dungeon route.");
                if (!s.Commands.ProcessCommand("/autoduty pause") || !StillOwned() || Traversing())
                    return Pause("AutoDuty did not accept a short pause for the approach.");
                lastId=approachId=id;
                approachAt=now;
                anchor=mob.Position;
                origin=here;
                cancel=new();
                query=s.Nav.Calculate(origin,anchor,false,cancel.Token);
                _=query.ContinueWith(t=>{ _=t.Exception; },CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted,TaskScheduler.Default);
            }
            if (now-approachAt>6000) return Pause("The short dungeon approach timed out.");
            if (Vector3.DistanceSquared(anchor,mob.Position)>9) return Finish();
            if (Traversing() || s.Nav.Busy && !s.Nav.Owns ||
                s.Nav.Owns && !OwnPath(sent,s.Nav.Waypoints.ToList()))
                return Pause("Another route started during the dungeon approach.");
            if (sent!=null) return Moving()?Wait("Closing to casting range."):Finish();
            if (query is { IsCompleted:false }) return Wait("Checking the path into casting range.");
            if (query is not { IsCompletedSuccessfully:true } || query.Result==null ||
                Vector3.DistanceSquared(here,origin)>1) return Pause("Could not verify a path into casting range.");
            var teachers=s.Objects.OfType<IBattleNpc>().Where(x=>x.Address!=0 && !x.IsDead &&
                protectedMob(x)).Select(x=>x.Position).ToArray();
            sent=ShortPath(here,anchor,mob.HitboxRadius,query.Result,teachers);
            if (sent==null) return Pause("No short path into range that avoids the spell teacher.");
            if (!s.Nav.Follow(sent,false)) return Pause("MTR could not start movement. "+s.Nav.Status);
            return Wait("Stepping into casting range.");
        }
        catch (Exception e)
        {
            s.Log.Warning(e,"Unable to verify a short approach on the AutoDuty route.");
            return Pause("Check MappingTheRealm and the AutoDuty traversal dependencies before resuming.");
        }
    }

    internal bool Stop()
    {
        try
        {
            HaltApproach();
            releaseDeadline=0;
            lastId=0;
            attempts=0;
            if (!managed && !overrides) return true;
            if (handler==null || !ReferenceEquals(handler,Handler())) return false;
            if (managed && !Idle())
            {
                // A different session must never be cancelled by Azure.
                if (!StillOwned()) return false;
                s.Pi.GetIpcSubscriber<object>(Prefix+"Stop").InvokeAction();
                if (!Idle()) return false;
                overrides=false;
            }
            // AutoDuty automatically pops its overrides on stop. Only pop
            // here if we applied a set and never launched the route.
            if (overrides && (!Idle() || !Read<bool>("PopConfigOverrides"))) return false;
            managed=overrides=false;
            combatPaused=false;
            handler=null;
            duty=0;
            return true;
        }
        catch(Exception e)
        {
            s.Log.Warning(e,"Unable to confirm AutoDuty stop. Check the route.");
            return false;
        }
    }
}
