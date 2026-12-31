namespace SentinelAzure;

internal sealed record PluginStatus(string Name, string Version, bool Installed, bool Enabled,
    string Ipc, string Purpose, string Url, bool Required);

// All probes are read-only. An idle provider is a successful IPC result.
// None of these probes changes a combat profile, starts a quest or opens a UI.
internal sealed class Integrations(Services services)
{
    private sealed record Entry(string Id, string Name, string Repository, string Purpose,
        string? Gate = null, string? WhenTrue = null, string? WhenFalse = null, bool Required = false);

    private static readonly Entry[] Providers =
    [
        new("MappingTheRealm","MappingTheRealm","PunishXIV/MappingTheRealm","Field, Carnivale and direct solo trial and raid movement.",Required:true),
        new("vnavmesh","vnavmesh","awgil/ffxiv_navmesh","AutoDuty traversal only. Keep this dependency for AutoDuty."),
        new("Lifestream", "Lifestream", "NightmareXIV/Lifestream", "Cross-zone teleportation.",
            "Lifestream.IsBusy", "Traveling", "Idle"),
        new("Questionable", "Questionable", "PunishXIV/Questionable", "Single quest. Questionable 16.1 uses MTR and TextAdvance. Check older builds separately.",
            "Questionable.IsRunning", "Quest in progress", "Idle"),
        new("RotationSolver", "Rotation Solver Reborn", "FFXIV-CombatReborn/RotationSolverReborn",
            "BLU rotation. Disable automation during spell learning.",
            "RotationSolverReborn.AutorotationActive", "Rotation active", "Rotation off"),
        new("WrathCombo", "Wrath Combo", "PunishXIV/WrathCombo",
            "BLU combos. Disable automation during spell learning.",
            "WrathCombo.GetAutoRotationState", "Rotation active", "Rotation off"),
        new("BossMod", "BossMod", "awgil/ffxiv_bossmod", "AutoDuty dependency and encounter hints. Keep competing rotations and AI off.",
            "BossMod.Presets.GetForceDisabled", "Rotation suspended", "Presets available"),
        new("BossModReborn", "BossMod Reborn", "FFXIV-CombatReborn/BossmodReborn", "Encounter hints for stages 1–32.",
            "BossMod.Presets.GetForceDisabled", "Rotation suspended", "Presets available"),
        new("AutoDuty", "AutoDuty", "erdelf/AutoDuty", "Dungeon paths only. Requires vnavmesh and standard BossMod. Azure handles combat.",
            "AutoDuty.IsStopped", "Stopped", "Active"),
        new("BlueMageSetBuilder", "Blue Mage Set Builder", "joshua88wa/FFXIV-Dalamud-BlueMageSetBuilder",
            "Separate spell set editor."),
        new("CarnivaleMammet", "Carnivale Mammet", "RancourousIvory/CarnivaleMammet",
            "Read-only weekly and arena reference."),
        new("SentinelHub", "Sentinel Hub", "MarshalTitan/SentinelHub", "Readiness and dashboard.",
            "Sentinel.SentinelHub.Production.v1"),
        new("SentinelProfiles", "Sentinel Profiles", "MarshalTitan/SentinelProfiles", "Profile diagnostics.",
            "Sentinel.SentinelProfiles.Health.v1"),
        new("SentinelScheduler", "Sentinel Scheduler", "MarshalTitan/SentinelScheduler", "Reservations before hunts and scheduled preparation.",
            "Sentinel.SentinelScheduler.Window.v1"),
        Peer("Goals", "Blue Mage achievement browsing"),
        Peer("Reset", "Optional weekly challenge tracking"),
        Peer("Inventory", "Last known totem locations"),
        Peer("Rewind", "Capture from History for local review"),
        Peer("Duo", "Status only. Party coordination is manual")
    ];

    private static Entry Peer(string suffix, string purpose) =>
        new("Sentinel"+suffix, "Sentinel "+suffix, "MarshalTitan/Sentinel"+suffix,
            purpose+". Summary probe.", $"Sentinel.Sentinel{suffix}.Summary.v1");

    internal PluginStatus[] Check()
    {
        var plugins = services.Pi.InstalledPlugins.ToArray();
        bool both = plugins.Any(p=>p.IsLoaded && p.InternalName=="BossMod") &&
            plugins.Any(p=>p.IsLoaded && p.InternalName=="BossModReborn");
        return Providers.Select(entry =>
        {
            var matches = plugins.Where(p => p.InternalName.Equals(entry.Id, StringComparison.OrdinalIgnoreCase) ||
                entry.Id=="RotationSolver" && p.InternalName=="RotationSolverReborn").ToArray();
            var plugin = matches.OrderByDescending(p=>p.IsLoaded).FirstOrDefault();
            var state = entry.Id=="MappingTheRealm" ? services.Nav.Status : plugin == null ? "Missing" :
                plugin.IsOutdated ? "API outdated" : !plugin.IsLoaded ? "Disabled" :
                matches.Count(p=>p.IsLoaded)>1 || both && entry.Id is "BossMod" or "BossModReborn"
                    ? "Conflicting providers" : Probe(entry);
            return new PluginStatus(entry.Name, plugin?.Version.ToString() ?? "—", plugin != null,
                plugin?.IsLoaded == true, state, entry.Purpose, entry.Id=="MappingTheRealm" ? "" : "https://github.com/"+entry.Repository, entry.Required);
        }).ToArray();
    }

    private string Probe(Entry entry)
    {
        if (entry.Gate is not { } gate) return "No public IPC tested";
        try
        {
            if (entry.WhenTrue != null)
                return "IPC OK · " + (services.Pi.GetIpcSubscriber<bool>(gate).InvokeFunc()
                    ? entry.WhenTrue : entry.WhenFalse);
            if (entry.Id is "SentinelProfiles" or "SentinelScheduler")
                _ = services.Pi.GetIpcSubscriber<int>(gate).InvokeFunc();
            else
                _ = services.Pi.GetIpcSubscriber<string>(gate).InvokeFunc();
            return "IPC OK";
        }
        catch (Exception) { return "IPC unavailable"; }
    }
}
