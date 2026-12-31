using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using QueueState = FFXIVClientStructs.FFXIV.Client.Enums.ContentsFinderQueueState;
using static SentinelAzure.DungeonEntry;

namespace SentinelAzure;

internal static unsafe class DungeonEntryTests
{
    internal static void Run()
    {
        int count=0;
        void Check(bool ok,string label)
        {
            if (!ok) throw new InvalidDataException("Dungeon registration - "+label);
            ++count;
        }
        var source=new AzureSource { Id="41:d2:galvanththedominator",Kind="Dungeon",Unrestricted=true,
            TerritoryId=1037,DutyId=2,EnemyId=73 };
        var ready=new ContentsFinderQueueInfo
        {
            QueueState=QueueState.Ready,QueuedClassJobId=36,EnteredQueueTimestamp=1800000000,
            PoppedQueueEntry=new() { Id=2,ContentType=ContentsType.Regular },
            PoppedContentIsUnrestrictedParty=true
        };
        ready.QueuedEntries[0]=ready.PoppedQueueEntry;
        var gate=new Gate();
        Request sent;
        HuntResult Step(ContentsFinderQueueInfo queue,bool visible=true,bool clickable=true,long now=1000,
            ulong owner=123,AzureSource? site=null,Options? settings=null) =>
            gate.Advance(site??source,owner,now,ref queue,settings??Options.Solo,visible,clickable,out sent);
        void Register()
        {
            gate.Reset();
            Check(Step(default,false,false,0).State==Activity.Running && sent==Request.Register,"single duty submission");
        }
        void Block(ContentsFinderQueueInfo queue,string label)
        {
            Register();
            Check(Step(queue).State==Activity.Paused && sent==Request.None,label);
            Check(Step(ready).State==Activity.Paused && sent==Request.None,"latched pause");
        }

        foreach (var state in Enum.GetValues<QueueState>())
        {
            gate.Reset();
            Check(Step(ready with {QueueState=state},state==QueueState.None).State==Activity.Paused &&
                sent==Request.None,"pre-existing registration or invitation "+state);
        }
        Register();
        Check(Step(default,false).State==Activity.Running && sent==Request.None,"no repeat registration");
        Check(Step(ready with { QueueState=QueueState.Queued },false).State==Activity.Running && sent==Request.None,
            "matching single queue");
        Check(Step(ready,false).State==Activity.Running && sent==Request.None,"missing button");
        Check(Step(ready,true,false).State==Activity.Running && sent==Request.None,"disabled button");
        Check(Step(ready).State==Activity.Running && sent==Request.Accept,"verified invitation");
        Check(Step(ready).State==Activity.Running && sent==Request.None,"no repeat confirmation");
        Check(Step(ready with {QueueState=QueueState.Accepted},false).State==Activity.Running &&
            sent==Request.None,"load after acceptance");
        Block(ready with { QueuedClassJobId=23 },"wrong job");
        Block(ready with { QueuedContentRouletteId=2 },"queued roulette");
        Block(ready with { PoppedQueueEntry=new() {Id=2,ContentType=ContentsType.Roulette} },"roulette pop");
        Block(ready with { PoppedQueueEntry=new() {Id=5,ContentType=ContentsType.Regular} },"another duty");
        Block(ready with { PoppedContentIsUnrestrictedParty=false },"synced party");
        Block(ready with { PoppedContentIsLevelSync=true },"level sync");
        Block(ready with { PoppedContentIsMinimalIL=true },"minimum item level");
        Block(ready with { PoppedContentIsExplorerMode=true },"explorer");
        Block(ready with { PoppedContentIsInProgress=true },"duty in progress");
        Block(ready with { PoppedContentIsLimitedLeveling=true },"limited leveling");
        Block(ready with { QueueState=QueueState.Accepted },"external acceptance");
        var multiple=ready;
        multiple.QueuedEntries[1]=new() {Id=5,ContentType=ContentsType.Regular};
        Block(multiple,"two queued duties");
        Register();
        Check(Step(ready,owner:124).State==Activity.Paused && sent==Request.None,"different owner");
        Register();
        Check(Step(ready,site:source with {TerritoryId=1331}).State==Activity.Paused && sent==Request.None,
            "different territory");
        Register();
        Check(Step(ready,settings:default(Options)).State==Activity.Paused && sent==Request.None,"changed settings");
        Register();
        Check(Step(ready,now:91000).State==Activity.Paused && sent==Request.None,"late pop");
        Register();
        Check(Step(default,false,now:13000).State==Activity.Paused && sent==Request.None,"no queue");
        Register();
        Step(ready with { QueueState=QueueState.Queued },false);
        Check(Step(ready with {EnteredQueueTimestamp=1800000001}).State==Activity.Paused && sent==Request.None,
            "replaced registration");
        Register();
        Step(ready with { QueueState=QueueState.Queued },false);
        Check(Step(default,false).State==Activity.Paused && sent==Request.None,"manual withdrawal");
        var sourceSync=Feature.Directory().SelectMany(x=>x.Sources).Single(x=>x.Id=="16:d6:manorjester");
        var flags=Options.For(true);
        var popSync=ready;
        popSync.PoppedContentIsLevelSync=true;
        popSync.PoppedQueueEntry=new(){Id=6,ContentType=ContentsType.Regular};
        popSync.QueuedEntries[0]=popSync.PoppedQueueEntry;
        HuntResult SyncStep(ContentsFinderQueueInfo data,bool sync=true,bool visible=true) =>
            gate.Advance(sourceSync,123,visible?1000:0,ref data,flags,visible,visible,out sent,sync);
        void SyncRegister()
        {
            gate.Reset();
            Check(SyncStep(default,true,false).State==Activity.Running && sent==Request.Register &&
                flags.Unrestricted && flags.LevelSync,"synced mode remains unrestricted");
        }
        SyncRegister();
        Check(SyncStep(popSync).State==Activity.Running && sent==Request.Accept,"accept matching solo sync");
        SyncRegister();
        Check(SyncStep(popSync with {PoppedContentIsUnrestrictedParty=false}).State==Activity.Paused &&
            sent==Request.None,"never accept a matched party");
        SyncRegister();
        Check(SyncStep(popSync with {PoppedContentIsLevelSync=false}).State==Activity.Paused &&
            sent==Request.None,"unexpected unsynced invitation");
        SyncRegister();
        Check(SyncStep(popSync,false).State==Activity.Paused && sent==Request.None,"changed sync preference");
        var empty=new DungeonEntry(null!);
        empty.Reset();
        empty.Reset();
        Check(empty.Restore(0),"reset without settings is idempotent");
        for (int i=0;i<16;i++)
        {
            ContentsFinder finder=default;
            finder.IsSilenceEcho=true;
            var options=new Options((i&1)!=0,(i&2)!=0,(i&4)!=0,(i&8)!=0);
            options.Apply(&finder);
            var previous=Options.Read(&finder);
            Options.Solo.Apply(&finder);
            Check(Options.Read(&finder)==Options.Solo,"solo settings");
            previous.Apply(&finder);
            Check(Options.Read(&finder)==options && finder.IsSilenceEcho,"restore flags without touching echo");
        }
        Console.WriteLine($"PASS {count} dungeon registration checks");
    }
}
