using Lumina.Excel.Sheets;

namespace SentinelAzure;

internal sealed record DutyRules(bool Undersized, bool HighEnd, bool Alliance, int Capacity);

internal sealed partial class Progress
{
    internal Dictionary<uint,DutyRules> Rules = [];
}

// Read the current character's access and actual listed fares every refresh.
// A blank unlock field is deliberately different from a negative unlock check.
internal sealed class PlannerWorld
{
    internal void Refresh(Services services, Progress progress, IEnumerable<AzureSpell> spells)
    {
        progress.TeleportGil.Clear();
        progress.Duties.Clear();
        progress.DutyLevels.Clear();
        progress.DutyItems.Clear();
        progress.Rules.Clear();
        progress.PartySize = 1;
        if (!progress.Valid) return;
        progress.PartySize = Math.Max(1, services.Party.Length);
        try
        {
            foreach (var point in services.Aetherytes)
            {
                if (point.TerritoryId == 0 || point.IsApartment || point.IsSharedHouse ||
                    point.Ward > 0 || point.GilCost > int.MaxValue) continue;
                if (!progress.TeleportGil.TryGetValue(point.TerritoryId, out var cost) || cost > point.GilCost)
                    progress.TeleportGil[point.TerritoryId] = (int)point.GilCost;
            }
        }
        catch (Exception) { progress.TeleportGil.Clear(); } // The game's list can change while zoning.

        var conditions = services.Data.GetExcelSheet<ContentFinderCondition>();
        var instances = services.Data.GetExcelSheet<InstanceContent>();
        foreach (uint id in spells.SelectMany(s => s.Sources).Select(s => s.DutyId).Where(x => x > 0).Distinct())
        {
            if (conditions.GetRowOrDefault(id) is not { } row || row.PvP) continue;
            progress.DutyLevels[id] = row.ClassJobLevelRequired;
            progress.DutyItems[id] = row.ItemLevelRequired;
            // NeedsMemberInEveryParty also applies to regular light parties.
            // Use the duty's actual party structure to identify alliance raids.
            int capacity = row.ContentMemberType.ValueNullable is { } party
                ? party.MembersPerParty * Math.Max(1,(int)party.PartyCount) : row.QueueMaxPlayers;
            progress.Rules[id] = new(row.AllowUndersized, row.HighEndDuty,
                row.AllianceRoulette || capacity > 8, capacity);
            if (row.ContentLinkType != 1 || row.Content.RowId == 0 ||
                instances.GetRowOrDefault(row.Content.RowId) is not { } instance) continue;
            try { progress.Duties[id] = services.Unlock.IsInstanceContentUnlocked(instance); }
            catch (Exception) { progress.Duties.Remove(id); }
        }
    }
}
