using System.Numerics;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace SentinelAzure;

internal static class Hinterlands
{
    internal const uint City=478, Field=399, Plaza=75;
    internal static bool Poroggo(AzureSource source) => source is
        { Id:"62:t399:poroggo",Kind:"World",TerritoryId:Field,EnemyId:3607,DutyId:0 };

    // Verified against ex1/02_dra_d2/{twn/d2t1,fld/d2f2}/level/planmap.lgb.
    // Idyllshire ExitRange 5865672 -> PopRange 5865604 (nearer Poroggo).
    // Fallback ExitRange 5865668 -> PopRange 5865598. No NPC or confirmation.
    internal static Vector3 Exit(bool east) => east ? new(164.6601f,207,129.0657f) : new(62.65954f,205,161.7556f);
    internal static Vector3 Entry(bool east) => east ? new(-220.5361f,104.2634f,-600.2249f) :
        new(-531.3094f,152.8909f,-486.9148f);
    internal static bool InGate(Vector3 here,Vector3 gate) =>
        Hunter.Horizontal(here,gate)<=4 && MathF.Abs(here.Y-gate.Y)<=6;
    internal static bool AtEntry(bool east,uint territory,Vector3 here) =>
        territory==Field && Vector3.DistanceSquared(here,Entry(east))<=60*60;
}

internal sealed partial class Hunter
{
    private long cityAt,gateAt;
    private bool eastGate;
    private void ResetHinterlands()
    {
        cityAt=gateAt=0;
        eastGate=false;
    }

    private HuntResult CrossHinterlands(long now)
    {
        if (zone!=Hinterlands.Field || origin!=Hinterlands.City && teleportAt==0)
            return Pause("Unexpected arrival in Idyllshire. Recheck the Frog Legs route.");
        if (s.Condition[InCombat] || s.Condition[InFlight] || s.Objects.LocalPlayer is not {} player)
            return Pause("Check character and movement before crossing Idyllshire.");
        if (cityAt==0)
        {
            if (teleportAt!=0 && Loaded("Lifestream") && Call<bool>("Lifestream.IsBusy"))
                return now-teleportAt>90000 ? Pause("Idyllshire transfer did not finish.") :
                    Running("Waiting for the Idyllshire teleport.");
            origin=Hinterlands.City;
            teleportAt=probeAt=0;
            cityAt=now;
            nextRoute=now+1200;
            return Running("In Idyllshire. Checking the gate to the Dravanian Hinterlands.");
        }
        if (now-cityAt>120000) return Unavailable("The Idyllshire crossing timed out.");
        var gate=Hinterlands.Exit(eastGate);
        HuntResult Retry()
        {
            Halt();
            if (eastGate) return Unavailable("Neither verified Idyllshire crossing was reachable. Enter the Hinterlands and resume.");
            eastGate=true;
            gateAt=waitingMesh=0;
            nextRoute=now+500;
            interruptions=0;
            return Running("Checking Idyllshire's eastern exit to the Hinterlands.");
        }
        if (Hinterlands.InGate(player.Position,gate))
        {
            Halt();
            if (gateAt==0) gateAt=now;
            return now-gateAt>9000 ? Retry() : Running("Waiting for the Dravanian Hinterlands zone change.");
        }
        if (gateAt!=0) return Pause("Moved away from the Idyllshire gate during transit.");
        var move=Navigate(player.Position,gate,true,now,crossing:true);
        return move.State switch
        {
            Activity.Unavailable=>Retry(),
            Activity.Running=>Running(eastGate ? "Taking Idyllshire's eastern exit." : "Taking Idyllshire's western exit toward Poroggo."),
            _=>move
        };
    }

    // Called only on reaching the field, before the ordinary hunter arrival
    // check. A direct start in the field needs no intermediate zone.
    private HuntResult? EnterHinterlands(long now)
    {
        if (origin==Hinterlands.Field) return null;
        if (cityAt==0 || origin!=Hinterlands.City || s.Objects.LocalPlayer is not {} player ||
            !Hinterlands.AtEntry(eastGate,s.Client.TerritoryType,player.Position))
            return Pause("The expected Idyllshire exit was not confirmed. Check your location before resuming.");
        Halt();
        origin=Hinterlands.Field;
        probeAt=waitingMesh=dismountAt=0;
        interruptions=0;
        triedMount=byAir=false;
        scanAt=nextRoute=now+1200;
        ResetHinterlands();
        return null;
    }
}
