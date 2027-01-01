using System.Numerics;

namespace SentinelAzure;

// Keep action selection separate from transport and game services so a cast
// start, a target switch or a stale effect can never authorize a finisher.
internal static class HuntRules
{
    internal const uint Addle = 7560, WaterCannon = 11385, WhiteWind = 11406, PomCure = 18303,
        StickyTongue = 11412, Missile = 11405, Bristle = 11393;

    internal static bool ContinueAfterLesson(bool enabled,bool chaining,bool verified,bool combat,bool committed,bool wiped)
        => enabled && chaining && verified && !combat && !committed && !wiped;

    internal static bool RouteReady(bool enabled,bool fastMount,bool adaptive,bool awaitingMount,bool mounted,bool solved,
        bool committed,bool transition,long now,long next)
        => !committed && !transition && (now>=next || enabled &&
            (fastMount && awaitingMount && mounted || adaptive && solved));

    internal static bool KeepMount(bool enabled,bool stay,bool field,bool ready,bool sameSet,bool currentZone)
        => enabled && stay && field && ready && sameSet && currentZone;

    internal static string Key(string? text) =>
        string.IsNullOrWhiteSpace(text) ? "" : string.Concat(text.Where(char.IsLetterOrDigit)).ToUpperInvariant();

    internal static bool Later(uint current, uint previous) =>
        current != 0 && (previous == 0 || unchecked((int)(current - previous)) > 0);

    internal static bool Effect(ulong target, ulong actor, uint sequence, uint previous,
        uint actionId, uint alternate, Func<uint, bool> matches) =>
        target != 0 && actor == target && Later(sequence,previous) &&
        (actionId != 0 && matches(actionId) || alternate != 0 && matches(alternate));

    internal static bool Owns(Vector3? endpoint, IReadOnlyList<Vector3>? path) =>
        endpoint is { } end && path is {Count:>0} && path[^1] == end;

    // Combat positions and zone exits require the exact path checked by Azure.
    internal static bool RecoverableApproach(bool positioning,bool crossing,bool combat) =>
        !positioning && !crossing && !combat;

    internal static bool ValidRoute(Vector3 from, Vector3 to, List<Vector3>? route)
    {
        if (route is not {Count:>0 and <=4096} || !(Vector3.DistanceSquared(to,route[^1]) <= 25f))
            return false;
        float length=0;
        foreach (var point in route)
        {
            length+=Vector3.Distance(from,point);
            from=point;
        }
        return length is > 0 and <= 4800;
    }

    internal static bool ValidPoint(AzureSource s) =>
        s.X is > 0 and < 100 && s.Y is > 0 and < 100;

    internal static bool CanHunt(AzureSource source) =>
        (source.Kind=="World" || source.Kind=="Special" &&
            (source.Id=="73:t401:abalathianwamoura" ||
             source.Id.StartsWith("5:",StringComparison.Ordinal) ||
             source.Id.StartsWith("57:",StringComparison.Ordinal) ||
             source.Id.StartsWith("107:",StringComparison.Ordinal))) &&
        source.Enemy.Length>0 && (source.TerritoryId!=0 || source.Location.Length>0) &&
        source.Id.Length>0 && source.DutyId==0;

    internal static int Threshold(int number) => number switch { 5 => 50, 107 => 30, _ => 0 };

    internal static bool CanWeaken(int number, long hp, long maximum, int shots,
        bool missileEquipped, bool enemyCasting, int relativeLevel) =>
        !enemyCasting && missileEquipped && relativeLevel >= 0 && shots < 8 &&
        hp > 2 && maximum >= hp &&
        (number == 108 ? hp == maximum : Threshold(number) > 0 && hp * 100 >= maximum * Threshold(number));

    internal static bool AtRange(int number) => number is 7 or 11 or 31;

    internal static uint Pull(bool enemyCasting, bool tongue, bool missile, int relativeLevel,
        long hp, long maximum, int number, bool addleReady=false)
    {
        if (enemyCasting || hp <= 0 || maximum != hp) return 0;
        // Preserve the enemy's distance for ranged triggers.
        if (tongue && !AtRange(number)) return StickyTongue;
        if (addleReady) return Addle;
        if (missile && relativeLevel >= 0 && hp > 2) return Missile;
        return 0;
    }

    internal static uint Heal(int hpPercent, uint mp, bool pom, bool wind)
    {
        if (hpPercent is <= 0 or > 65) return 0;
        if (pom && mp >= 200) return PomCure;
        if (wind && mp >= 1500) return WhiteWind;
        return 0;
    }

    internal static bool MayFinish(bool confirmed, bool owned, bool alive, bool canAct, float distance) =>
        confirmed && owned && alive && canAct && distance <= 24.5f;

    internal static bool SelfSacrifice(int number) => number is 8 or 21;

    internal static bool VerifiedFight(int number,bool observed,bool issuedAttack,int pulls) =>
        observed && (issuedAttack || SelfSacrifice(number) && pulls>0);

    internal static Activity AfterKill(bool learned, bool combat, long elapsed, bool proof)
    {
        if (combat) return elapsed > 9000 ? Activity.Paused : Activity.Running;
        if (learned) return Activity.Learned;
        if (elapsed < 5000) return Activity.Running;
        return proof ? Activity.Attempt : Activity.Unavailable;
    }
}
