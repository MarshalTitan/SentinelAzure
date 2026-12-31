using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using SentinelCore.UI;
using SentinelCore;
using SentinelCore.Ipc;
using Newtonsoft.Json;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace SentinelAzure;

public sealed class Plugin : IDalamudPlugin
{
    private readonly SentinelHost host;
    private readonly Feature feature;
    private readonly WorkflowPort workflow;
    private readonly PlanningPort plans;

    public Plugin(IDalamudPluginInterface pi,ICommandManager commands,IFramework framework,
        IClientState client,IPlayerState player,IObjectTable objects,ICondition condition,IGameGui gui,
        IDataManager data,ITextureProvider textures,ITargetManager targets,IPartyList party,IPluginLog log,
        IUnlockState unlock,IAetheryteList aetherytes,IDutyState duty,IFateTable fates)
    {
        var settings=pi.GetPluginConfig() as Settings ?? new Settings();
        var services=new Services(pi,commands,framework,client,player,objects,condition,gui,data,
            textures,targets,party,log,unlock,aetherytes,duty,fates);
        feature=new Feature(settings,services);
        try
        {
            host=new SentinelHost(pi,commands,"SentinelAzure", "Sentinel Azure", "/sazure",
                settings,feature.Changed,feature.Pages,feature.Draw,feature.Extra,feature.Command,feature.Summary);
            feature.Reveal=host.Reveal;
            workflow=new(pi,"SentinelAzure",feature.Workflow,feature.Control);
            plans=new(pi,"SentinelAzure",feature.Offers,snapshot:feature.ExportDisplay,restore:feature.RestoreDisplay);
        }
        catch { feature.Dispose(); throw; }
    }

    public void Dispose()
    {
        plans.Dispose();
        workflow.Dispose();
        host.Dispose();
        feature.Dispose();
    }
}

internal sealed partial class Feature : IDisposable
{
    private readonly Settings settings;
    private readonly GameIcons? gameIcons;
    private readonly SentinelSignals? signals;
    private readonly Services services;
    private readonly GameReader reader=null!;
    private readonly Hunter hunter=null!;
    private readonly QuestBridge bridge=null!;
    private readonly PlannerWorld world=new();
    private readonly SentinelActivityLease lease=new("SentinelAzure");
    private readonly Integrations integrations=null!;
    private PluginStatus[] providers=[];
    private readonly AzureSpell[] directory;
    private Character character=new();
    private Progress progress=new();
    private bool running, disposed, fresh;
    private ulong owner;
    private long tickAt,scanAt,saveAt,probesAt,invalidSince,saveRetry;
    private volatile string summary="Waiting for character data", snapshot="{}";
    private string status="Waiting for character data.";
    private readonly Dictionary<uint,string> stockHints=[];
    private long inventoryAt;
    private Action? unregister;
    internal Action? Reveal;

    internal static AzureSpell[] Directory()
    {
        using var stream=typeof(Feature).Assembly.GetManifestResourceStream("SentinelAzure.Spells.json")
            ?? throw new InvalidDataException("Missing Azure spell index.");
        using var text=new StreamReader(stream);
        var spells=JsonConvert.DeserializeObject<AzureSpell[]>(text.ReadToEnd())!;
        if (spells.Length<124 || spells.Select(s=>s.Number).Distinct().Count()!=spells.Length ||
            spells.Any(s=>s.Sources.Length==0)) throw new InvalidDataException("Incomplete Azure spell index.");
        return spells;
    }

    internal Feature(Settings options,Services? game=null,Progress? preview=null)
    {
        settings=options;
        directory=Directory();
        services=game!;
        progress=preview??new Progress { LiveSpells=directory };
        if (game==null) return;
        game.Nav.OnControl=NavigationControl;
        gameIcons=new(game.Textures,game.Data);
        signals=new(game.Pi,SentinelCore.Diagnostics.SignalSource.Azure);
        reader=new(game);
        hunter=new(game);
        navigation=new(game);
        entry=new(game);
        arena=new(game);
        bridge=new(game);
        integrations=new(game);
        try
        {
            var provider=game.Pi.GetIpcProvider<string>("Sentinel.SentinelAzure.Progress.v1");
            provider.RegisterFunc(()=>snapshot);
            unregister=provider.UnregisterFunc;
        }
        catch (Exception ex) { game.Log.Debug(ex,"Azure progress channel unavailable."); }
        game.Duty.DutyCompleted+=OnArenaCompleted;
        game.Framework.Update+=Update;
    }

    internal string Summary()=>summary;
    internal void Changed() { if (saveAt==0) saveAt=Environment.TickCount64+600; }
    private void SaveNow()
    {
        services.Pi.SavePluginConfig(settings);
        saveAt=0;
    }
    private void Flush(long now)
    {
        if (saveAt==0 || now<saveAt || now<saveRetry) return;
        try { SaveNow(); }
        catch (Exception e)
        {
            saveRetry=now+5000;
            services.Log.Warning(e,"Azure will retry saving character settings.");
        }
    }
    private void Select(ulong id)
    {
        if (owner==id) return;
        if (running || active!=null || claim!=0) EndRun("Character changed. Resume the saved queue when ready.",false);
        soloScan=null; soloPlanAt=0;
        review=null; reviewIndex=0; reviewMessage=""; planScan=null; routePreview=[];
        manualPlan=null;
        restoreUntil=0;
        claim=0;
        scheduleAt=0;
        challenge=null;
        bookDetail=routeDetail=stageFocus=tuningStage=0;
        achievementFocus=0;
        manualSet=null;
        workflowInterrupted=false;
        owner=id;
        stockHints.Clear();
        inventoryAt=0;
        character=new();
        fresh=false;
        progress=new() {LiveSpells=directory};
        summary=status="Waiting for character data.";
        snapshot="{}";
        scanAt=probesAt=invalidSince=0;
        if (id==0) return;
        string key=Settings.Key(id);
        if (!settings.Characters.TryGetValue(key,out var saved)) settings.Characters[key]=saved=new();
        character=saved;
        character.Normalize();
        reader.Bind(character.Backup,SaveNow);
        status=character.Queue!=null ? "Queue saved. Resume when ready." : "Ready.";
        if (character.Backup.Pending) status="A saved spell set is available. Restore it on the queue page.";
    }
    private void Update(IFramework _)
    {
        long now=Environment.TickCount64;
        if (disposed || now<tickAt) return;
        // Only increase the sampling rate during a live encounter. Spellbook,
        // provider and inventory scans keep their independent wall-clock limits.
        tickAt=now+(running && (challenge!=null || expedition!=null) &&
            services.Nav.Optimization is {Enabled:true,AdaptiveUpdates:true} ? 75 : 110);
        try
        {
            services.Nav.Tick();
            if (running && lease.IsHeld && services.Nav.Blocked)
            {
                if (services.Nav.Owns && !services.Nav.Paused) return; // await caller-specific stop
                EndRun("Navigation interrupted. "+services.Nav.Status,false);
            }
            if (!services.Client.IsLoggedIn || services.Condition[LoggingOut]) { Select(0); return; }
            bool loading=services.Condition[BetweenAreas] || services.Condition[BetweenAreas51] ||
                !services.Player.IsLoaded || services.Player.ContentId==0 || services.Objects.LocalPlayer==null;
            if (!loading) Select(services.Player.ContentId);
            if (owner==0) return;
            if (loading) { fresh=false; scanAt=0; }
            else if (now>=scanAt)
            {
                scanAt=now+(running?850:2400);
                var next=reader.Read(directory);
                fresh=next.Valid;
                if (fresh)
                {
                    world.Refresh(services,next,next.LiveSpells);
                    progress=next;
                    if (character.Queue is {} currentOrder) SoloPlan.Reconcile(next,currentOrder);
                    if (character.Observe(next)) Changed();
                    summary=$"BLU {next.Level} · {next.Learned.Count}/{next.LiveSpells.Length} spells · {next.Cleared.Count} stages";
                    if (running) summary+="\n"+Current+" · "+(character.Queue?.Attempts.Values.Sum(a=>(long)a)??0)+" failed attempts";
                    if (summary.Length>160) summary=summary[..159]+"…";
                    snapshot=Companion(owner,character,next);
                }
                else if (!running) status=next.MissingData.FirstOrDefault()??"Waiting for a verified character scan.";
            }
            if (!fresh)
            {
                snapshot="{}";
                if (dungeon?.Active==true || expedition is {Recovering:false} && !loading)
                    EndRun("Dungeon data unavailable. Check your character before resuming.",false);
                if (challenge!=null && !loading && arena?.CanAwaitScan!=true)
                    EndRun("Stage scan unavailable. Verify your spellbook and resume.",false);
                if (!loading && (active!=null || leveling || claim!=0)) EndRun("Spellbook data unavailable. Check the character before resuming.",false);
                if (invalidSince==0) invalidSince=now;
                if (running && now-invalidSince>100000) EndRun("Character data timed out. Check the zone and resume.",false);
                if (running && loading && (active!=null || leveling || bridge.Active)) Execute(now);
                return;
            }
            invalidSince=0;
            if (expedition==null) entry.Restore(owner);
            if (now>=probesAt && (!running || providers.Length==0 || manualPlan!=null))
            {
                probesAt=now+15000;
                providers=integrations.Check();
                navigation.Refresh(providers);
            }
            if (settings.Page==7 && now>=inventoryAt)
            {
                inventoryAt=now+12000;
                stockHints.Clear();
                if (providers.Any(x=>x.Name=="Sentinel Inventory" && x.Enabled)) ReadStock();
            }
            RefreshSoloPlan(now);
            if (running)
            {
                Execute(now);
                ObserveSolo(now);
            }
            else if (claim>0) ClaimTick(now);
            else { ProcessSet(now); Scheduled(now); }
        }
        catch (Exception ex)
        {
            services.Log.Error(ex,"Azure stopped before sending another action.");
            EndRun("Game data or provider error. Check History and Plugins before resuming.",false);
            tickAt=now+4000;
        }
        finally { Flush(now); }
    }

    // Remote counts are hints only. The game reader verifies the item
    // in the player's bags before using it or acknowledging a claim.
    private void ReadStock()
    {
        try
        {
            var stock=services.Pi.GetIpcSubscriber<uint,string>(Production.Stock);
            foreach (var s in progress.LiveSpells.Where(x=>!progress.Learned.Contains(x.Number)))
            {
                uint id=s.Sources.FirstOrDefault(x=>x.Kind=="Totem")?.ItemId??0;
                if (id==0 || progress.Totems.Contains(s.Number)) continue;
                var observations=JsonConvert.DeserializeObject<Production.Observation[]>(stock.InvokeFunc(id));
                var last=observations?.Where(x=>x.Count>0 && x.ObservedUnix>0).MaxBy(x=>x.ObservedUnix);
                if (last!=null)
                    stockHints[id]=$"Last seen in {last.Location} · {DateTimeOffset.FromUnixTimeSeconds(last.ObservedUnix).LocalDateTime:g}. Check storage.";
            }
        }
        catch (Exception) { stockHints.Clear(); }
    }

    internal static string Companion(ulong id,Character journal,Progress scan)
    {
        if (id==0 || !scan.Valid || !journal.ShareProgress) return "{}";
        return JsonConvert.SerializeObject(new { Version=1,scan.Level,scan.MaxLevel,
            ObservedUnix=DateTimeOffset.UtcNow.ToUnixTimeSeconds(), CharacterKey=Settings.Key(id),
            Spells=journal.Known,Stages=journal.Clears,scan.Weekly,scan.Achievements,scan.Quests });
    }

    private string? Readiness()
    {
        if (character.RespectScheduler && SchedulerWindow()==-2)
            return "Sentinel Scheduler has a reservation or another activity is busy.";
        Production.Readiness? hub=null;
        try
        {
            if (services.Pi.InstalledPlugins.Any(p=>p.InternalName=="SentinelHub" && p.IsLoaded))
                hub=JsonConvert.DeserializeObject<Production.Readiness>(
                    services.Pi.GetIpcSubscriber<string>(Production.HubState).InvokeFunc());
        }
        catch (Exception) { /* Local gear checks remain available without Hub. */ }
        if (hub?.Busy==true) return "Hub readiness · "+hub.Status;
        bool automatic=character.Preferences.AutomaticRepair && hub?.RepairEnabled==true;
        int threshold=automatic ? Math.Max(character.RepairAt,hub!.RepairThreshold) : character.RepairAt;
        if (progress.Durability>=0 && progress.Durability<=threshold)
            return automatic && progress.Durability<=hub!.RepairThreshold ? $"Waiting for Hub auto-repair · {progress.Durability}% durability." :
                $"Repair equipment at {progress.Durability}% or check the repair thresholds in Azure and Hub.";
        return null;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed=true;
        if (services!=null)
        {
            services.Framework.Update-=Update;
            services.Duty.DutyCompleted-=OnArenaCompleted;
            try { unregister?.Invoke(); }
            catch (Exception e) { services.Log.Debug(e,"Azure IPC already released."); }
            if (running) EndRun("Queue saved at unload.",false);
            entry.Restore(owner);
            services.Nav.Dispose();
            arena.Dispose();
            hunter.Dispose();
            reader.RestoreOnDispose=character.Preferences.RestoreOriginal;
            reader.Dispose();
            Flush(long.MaxValue);
        }
        signals?.Dispose();
        lease.Dispose();
    }
}
