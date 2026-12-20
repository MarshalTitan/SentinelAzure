namespace SentinelAzure;

internal static class IdentityTests
{
    internal static void Run()
    {
        // These checks exercise the identity rules without a running game.
        var identity = new StageIdentity(null!);
        uint[] ids = [610,612,613,614,615,616,617,618,619,620,621,622,623,624,625,626,
            627,628,629,630,631,632,633,634,635,695,696,697,698,699,754,948];
        static void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidDataException("Stage identity " + label);
        }

        Check(StageIdentity.Territory == 796, "shared arena");
        foreach (int invalid in new[] { int.MinValue, -1, 0, 33, int.MaxValue })
            Check(identity.Duty(invalid) == 0 && !identity.Proves(invalid, 621, 35011),
                "invalid stage " + invalid);

        for (int stage = 1; stage <= ids.Length; ++stage)
        {
            uint duty = ids[stage-1], content = 35000u + (uint)stage;
            Check(identity.Duty(stage) == duty, "condition row for " + stage);
            Check(identity.Proves(stage, duty, content), "both IDs agree");
            Check(identity.Proves(stage, duty, 0), "manual entry with current duty only");
            Check(identity.Proves(stage, 0, content), "director alone during entry");
            Check(!identity.Proves(stage, 0, 0), "no identity from territory alone");
            Check(!identity.Proves(stage, content, duty), "wrong ID domains");
            Check(!identity.Proves(stage, 611, content), "unassigned condition");
            for (int other = 1; other <= ids.Length; ++other)
            {
                if (other == stage) continue;
                uint otherDuty = ids[other-1], otherContent = 35000u + (uint)other;
                Check(!identity.Proves(stage, otherDuty, otherContent), "another stage in this arena");
                Check(!identity.Proves(stage, duty, otherContent), "conflicting director");
                Check(!identity.Proves(stage, otherDuty, content), "conflicting current duty");
            }
        }
    }
}
