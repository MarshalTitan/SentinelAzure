namespace SentinelAzure;

internal static class FieldLessonsTests
{
    internal static void Run()
    {
        int checks=0;
        void Check(bool pass,string rule)
        {
            if (!pass) throw new InvalidDataException("Field lessons · "+rule);
            checks++;
        }
        var book=Feature.Directory();
        AzureSource Source(int number,string id)=>book.Single(x=>x.Number==number).Sources.Single(x=>x.Id==id);
        var p=new Progress{Valid=true,OnBlue=true,Level=80,LiveSpells=book,Learned=[1]};
        var frog=Source(31,"31:t140:gigglinggigantoad");
        var oil=Source(32,"32:t140:gigglinggigantoad");
        var trident=Source(81,"81:t614:ebisucatfish");
        Check(FieldSources.Companion(31,frog,p,null)?.Ability=="Toad Oil","same teacher for two objectives");
        Check(FieldSources.Companion(32,oil,p,[31,32])?.Ability=="Sticky Tongue","reverse primary lesson");
        Check(FieldSources.Companion(81,trident,p,null)?.Ability=="Tingle","catfish double lesson");
        Check(FieldSources.Companion(81,trident,p,[81])==null,"respect selected numbers");
        var tingle=Source(82,"82:t614:ebisucatfish");
        Check(FieldSources.Review(Activity.Learned,tingle,p,true,true,true).Miss==tingle.Id &&
            FieldSources.Review(Activity.Attempt,tingle,p,true,true,true).Miss==tingle.Id,
            "independent missed roll for the second lesson");
        Check(FieldSources.Review(Activity.Learned,tingle,p,false,true,true).Miss==null &&
            FieldSources.Review(Activity.Learned,tingle,p,true,false,true).Miss==null &&
            FieldSources.Review(Activity.Learned,tingle,p,true,true,false).Miss==null,
            "never invent an unconfirmed second roll");
        p.Learned.Add(82);
        Check(FieldSources.Review(Activity.Attempt,tingle,p,true,true,true).Learned==82 &&
            FieldSources.Review(Activity.Learned,tingle,p,true,true,true).Miss==null,
            "live second acquisition overrides an unsuccessful primary roll");
        Check(FieldSources.Companion(81,trident,p,null)==null,"skip learned companion");
        Check(FieldSources.Companion(31,frog with {TerritoryId=99999},p,null)==null &&
            FieldSources.Companion(31,frog with {EnemyId=0},p,null)==null,"zone and identity required");
        Check(FieldSources.PositionSpell(32,false,false,0)==31 &&
            FieldSources.PositionSpell(32,false,true,700)==32 &&
            FieldSources.PositionSpell(32,false,false,14000)==32,"ranged lesson then melee with fallback");
        Check(FieldSources.PositionSpell(31,true,false,700)==32,"melee second");
        Check(FieldSources.WaitForSecond(true,false,100,5000),"delay after primary confirmation");
        Check(!FieldSources.WaitForSecond(true,false,18000,50000) &&
            !FieldSources.WaitForSecond(true,false,100,71000) &&
            !FieldSources.WaitForSecond(true,true,100,30000),"bound the companion wait");
        Check(HuntPosition.Need(57,false,true,7,Stance.Hold)==Stance.Melee &&
            HuntPosition.Need(57,true,true,7,Stance.Hold)==Stance.Hold,"Empuse requires melee until its effect");

        var loom=Source(7,"7:t147:flamesergeantdalvag");
        Check(FieldSources.Nearby(loom) && FieldSources.RankB(loom) && !HuntRules.CanHunt(loom),
            "rank B is a live-only opportunity");
        Check(!FieldSources.Nearby(loom with {EnemyId=0}) && !FieldSources.Nearby(loom with {Kind="Special"}) &&
            !FieldSources.Nearby(loom with {Condition="Rank A elite mark."}),"no generic hunt or ambiguous identity");
        var fate=Source(17,"17:t135:cavebat:cavingin");
        bool Active(int level=5,string name="Caving In",bool running=true,long left=100,bool start=true,uint territory=135)=>
            FieldSources.Event(fate,territory,name,level,3,8,running,left,start);
        Check(Active(),"current matching FATE");
        Check(!Active(level:9) && !Active(level:2),"no forced sync or underlevel FATE");
        Check(!Active(name:"Caving Into Danger") && !Active(territory:138),"verify name and territory");
        Check(!Active(running:false) && !Active(left:45) && Active(left:45,start:false) &&
            !Active(left:0,start:false),"refuse short or ended events");
        bool Safe(ulong id=4,bool attacking=true,bool claimed=false,ushort eventId=0,int relative=1,float gap=12)=>
            FieldDefense.CanDefend(id,2,3,true,attacking,claimed,eventId,relative,gap);
        Check(Safe() && !Safe(id:2) && !Safe(id:3),"preserve the teacher and helper");
        Check(!Safe(id:0) && !Safe(id:0xE0000000) && !Safe(claimed:true) && !Safe(attacking:false),
            "directly threatening actors only");
        Check(!Safe(eventId:22) && !Safe(relative:-1) && !Safe(gap:25),"do not chase or cross events");

        var scans=new FieldScanProof();
        Progress Reading()=>new(){Valid=true,OnBlue=true};
        var first=Reading();
        Check(!scans.Sample(first,false) && !scans.Sample(first,false) && !scans.Sample(first,false),
            "never count stale spellbook readings");
        Check(!scans.Sample(Reading(),false) && scans.Sample(Reading(),false),"two new readings");
        Check(!scans.Sample(Reading(),true) && !scans.Sample(Reading(),false) &&
            !scans.Sample(new(),false),"reset on combat or missing data");
        Console.WriteLine($"Field learning · {checks} checks passed");
    }
}
