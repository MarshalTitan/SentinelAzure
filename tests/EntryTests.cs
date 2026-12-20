using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace SentinelAzure;

internal static class EntryTests
{
    internal static void Run()
    {
        int count=0;
        void Check(bool ok,string label)
        {
            if (!ok) throw new InvalidDataException("Carnivale entry · "+label);
            ++count;
        }
        Check(CarnivaleEntry.IsAttendant(1026926) && CarnivaleEntry.IsAttendant(1028432),
            "both live Celestium attendants");
        Check(!CarnivaleEntry.IsAttendant(1026925) && !CarnivaleEntry.IsAttendant(1029495),
            "nearby totem seller and announcer rejected");
        const string title="Some Like It Excruciatingly Hot";
        Check(CarnivaleEntry.MatchTitle("11. "+title,11,title),"numbered stage row");
        Check(CarnivaleEntry.MatchTitle(title.ToUpperInvariant(),11,title),"briefing title");
        Check(CarnivaleEntry.MatchTitle("02. Much Ado About Pudding",2,"Much Ado About Pudding"),
            "zero-padded stage number");
        Check(CarnivaleEntry.MatchTitle("11. 幻術の挑戦",11,"幻術の挑戦"),"localized stage title");
        Check(!CarnivaleEntry.MatchTitle("10. "+title,11,title),"wrong stage number");
        Check(!CarnivaleEntry.MatchTitle("11. Some Like It",11,title) &&
            !CarnivaleEntry.MatchTitle("",11,title) && !CarnivaleEntry.MatchTitle("",11,""),
            "partial and missing stage names");
        Check(CarnivaleEntry.MatchPop(true,621,ContentsType.Regular,621,36),"owned stage 11 invitation");
        Check(!CarnivaleEntry.MatchPop(false,621,ContentsType.Regular,621,36),"unowned matching invitation");
        Check(!CarnivaleEntry.MatchPop(true,621,ContentsType.Regular,620,36) &&
            !CarnivaleEntry.MatchPop(true,621,ContentsType.Regular,35011,36),
            "wrong stage or instance ID cannot replace the duty ID");
        Check(!CarnivaleEntry.MatchPop(true,621,ContentsType.Roulette,621,36) &&
            !CarnivaleEntry.MatchPop(true,621,ContentsType.None,621,36),"other invitation types");
        Check(!CarnivaleEntry.MatchPop(true,621,ContentsType.Regular,621,21) &&
            !CarnivaleEntry.MatchPop(true,0,ContentsType.Regular,0,36),"wrong job or unverified duty");
        var entry=new CarnivaleEntry(null!);
        entry.Reset();
        entry.Reset();
        Check(!entry.Pending,"reset is idempotent and touches no game state");
        Console.WriteLine($"Carnivale entry · {count} checks passed");
    }
}
