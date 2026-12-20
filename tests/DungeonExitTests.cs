using static SentinelAzure.DungeonExit.State;

namespace SentinelAzure;

internal static class DungeonExitTests
{
    internal static void Run()
    {
        int count=0;
        void Check(bool ok,string why)
        {
            if (!ok) throw new InvalidDataException("Dungeon exit - "+why);
            count++;
        }
        AzureSource tam=new() { Id="41:d2:galvanththedominator", Kind="Dungeon", Unrestricted=true,
            TerritoryId=1037, DutyId=2, EnemyId=73 };
        AzureSource vale=new() { Id="10:d5:coincounter", Kind="Dungeon", Unrestricted=true,
            TerritoryId=1331, DutyId=5, EnemyId=1533 };
        Check(DungeonExit.Approved(tam) && DungeonExit.Approved(vale),"approved lessons including a mid-dungeon target");
        Check(!DungeonExit.Approved(tam with { Unrestricted=false }) &&
            !DungeonExit.Approved(tam with { Kind="Trial" }) && !DungeonExit.Approved(tam with { Id="" }),
            "reject synced, non-dungeon or unidentifiable sources");
        Check(DungeonExit.Matches(tam,1037,2,2) && !DungeonExit.Matches(tam,1331,2,2) &&
            !DungeonExit.Matches(tam,1037,5,2) && !DungeonExit.Matches(tam,1037,2,5) &&
            !DungeonExit.Matches(tam,1037,2,0),"territory, live duty and director must all agree");

        var gate=new DungeonExit.Gate();
        bool Tick(long now,DungeonExit.State state=Ready,ulong owner=1,AzureSource? source=null,Activity expected=Activity.Running)
        {
            var result=gate.Advance(source??tam,owner,now,state,"Check the current duty.",out bool request);
            if (result.State!=expected) throw new InvalidDataException($"Dungeon exit at {now}: {result.Message}");
            return request;
        }

        Check(!Tick(0) && !Tick(499) && !Tick(500,Busy) && !Tick(700) && !Tick(1199),
            "combat, casting, dialogs or missing permission restart the stable interval");
        Check(Tick(1200) && gate.Sent && !Tick(1201) && !Tick(11199),"one ordinary leave followed by a cooldown");
        Check(!Tick(11200,Busy) && !Tick(11300) && Tick(11800),"one retry requires fresh stable permission");
        Check(!Tick(22000) && !Tick(26800,expected:Activity.Paused) && !Tick(27000,expected:Activity.Paused),
            "at most two requests and a latched timeout");
        gate.Reset();
        Check(!gate.Sent && !Tick(10) && Tick(510) && !Tick(511,Zoning) && !Tick(11000) && !Tick(30000),
            "a zone transition permanently disarms retries");
        Check(!Tick(45010,expected:Activity.Paused),"the driver must confirm the actual exit");
        gate.Reset();
        Check(!Tick(0,Busy) && !Tick(45000,Busy,expected:Activity.Paused),"bounded wait for game permission");
        gate.Reset();
        Check(!Tick(0) && !Tick(500,owner:2,expected:Activity.Paused) && !Tick(700,expected:Activity.Paused),
            "ownership cannot transfer or resume without reset");
        gate.Reset();
        Check(!Tick(0) && !Tick(500,source:vale,expected:Activity.Paused),"another approved dungeon cannot inherit the exit");
        gate.Reset();
        Check(!Tick(0) && !Tick(500,Invalid,expected:Activity.Paused),"invalid party or duty cancels the request");
        gate.Reset();
        Check(!Tick(0,owner:0,expected:Activity.Paused),"reject a missing character");
        Console.WriteLine($"Dungeon exit - {count} checks passed");
    }
}
