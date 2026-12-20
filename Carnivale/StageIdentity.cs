using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.InstanceContent;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace SentinelAzure;

// All acts of all 32 stages use the same zone. A selected briefing row, queued
// duty, or the territory's default duty cannot identify the active stage.
internal sealed class StageIdentity(Services services)
{
    internal const uint Territory = 796;

    // InstanceContent[35000 + AOZContent.RowId].ContentFinderCondition.RowId
    // in the game sheets. Stage 1 is 610 and there is no stage assigned to 611.
    internal uint Duty(int stage) => stage switch
    {
        1 => 610,
        >= 2 and <= 25 => 610u + (uint)stage,
        >= 26 and <= 30 => 669u + (uint)stage,
        31 => 754,
        32 => 948,
        _ => 0
    };

    // Read the live director on the framework thread. Never keep its pointer
    // or a previous positive result across an act, wipe, or territory change.
    internal unsafe bool Matches(int stage)
    {
        if (Duty(stage) == 0 || !services.Client.IsLoggedIn ||
            services.Client.TerritoryType != Territory || services.Objects.LocalPlayer == null ||
            services.Condition.Any(BetweenAreas, BetweenAreas51, DutyRecorderPlayback) ||
            !services.Condition.Any(BoundByDuty, BoundByDuty56, BoundByDuty95))
            return false;

        uint duty = services.Duty.ContentFinderCondition.RowId;
        var framework = EventFramework.Instance();
        var director = framework == null ? null : framework->GetInstanceContentDirector();
        if (director != null && director->InstanceContentType != InstanceContentType.MaskedCarnivale)
            return false;

        return Proves(stage, duty, director == null ? 0 : director->ContentId);
    }

    // Dalamud reports the current duty from GameMain. It and the instance
    // director can populate on different frames. Either exact ID suffices,
    // but conflicting nonzero IDs always invalidate the match.
    internal bool Proves(int stage, uint currentDuty, uint instanceContent)
    {
        uint expected = Duty(stage);
        return expected != 0 && (currentDuty != 0 || instanceContent != 0) &&
            (currentDuty == 0 || currentDuty == expected) &&
            (instanceContent == 0 || instanceContent == 35000u + (uint)stage);
    }
}
