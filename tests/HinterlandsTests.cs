using System.Numerics;

namespace SentinelAzure;

internal static class HinterlandsTests
{
    internal static void Run()
    {
        int checks=0;
        void Check(bool ok,string label)
        {
            if (!ok) throw new InvalidDataException("Hinterlands - "+label);
            ++checks;
        }
        var site=new AzureSource { Id="62:t399:poroggo", Kind="World", TerritoryId=399, EnemyId=3607 };
        Check(Hinterlands.Poroggo(site),"Frog Legs field source");
        Check(!Hinterlands.Poroggo(site with {Id="19:t399:goblinbrandisher",EnemyId=3598}),"unrelated field hunts");
        Check(!Hinterlands.Poroggo(site with {Kind="Special"}) && !Hinterlands.Poroggo(site with {Kind="Fate"}),
            "exclude levequest and FATE variants");
        Check(!Hinterlands.Poroggo(site with {TerritoryId=478}) && !Hinterlands.Poroggo(site with {EnemyId=3710}) &&
            !Hinterlands.Poroggo(site with {DutyId=1}),"exact territory, enemy and activity");
        Check(Hinterlands.City==478 && Hinterlands.Field==399 && Hinterlands.Plaza==75,"Idyllshire crystal and field");
        foreach (bool east in new[] {false,true})
        {
            var gate=Hinterlands.Exit(east);
            var entry=Hinterlands.Entry(east);
            Check(Hinterlands.InGate(gate,gate),"reachable exit center");
            Check(Hinterlands.InGate(gate+Vector3.UnitX*2,gate),"walkable gate edge");
            Check(!Hinterlands.InGate(gate+Vector3.UnitY*8,gate),"wrong floor");
            Check(!Hinterlands.InGate(gate+Vector3.UnitZ*6,gate),"partial route");
            Check(!Hinterlands.InGate(new(float.NaN,0,0),gate),"invalid coordinates");
            Check(Hinterlands.AtEntry(east,399,entry+Vector3.UnitX*4),"crossing arrival randomized within spawn");
            Check(!Hinterlands.AtEntry(east,478,entry),"unchanged zone");
            Check(!Hinterlands.AtEntry(east,399,Hinterlands.Entry(!east)),"wrong gate arrival");
            Check(!Hinterlands.AtEntry(east,399,Vector3.Zero),"unexpected field arrival");
        }
        Console.WriteLine($"PASS {checks} Idyllshire to Hinterlands route checks");
    }
}
