using System.Numerics;

namespace SentinelAzure;

internal static class TeacherEncounterTests
{
    internal static void Run()
    {
        int count=0;
        void Check(bool ok,string why)
        {
            if (!ok) throw new InvalidDataException("Dungeon teacher test failed for "+why);
            count++;
        }
        static bool Frenzy(uint action)=>action==1489;
        const ulong id=1234;
        var watch=new TeacherWatch(id,4);
        watch.Read(id,90,1489,0,true,Frenzy);
        watch.EndSample();
        Check(!watch.Observed && !watch.CanFinish(id,true,true,true,true),"initial effect snapshot");
        watch.Read(id,90,1489,0,false,Frenzy);
        watch.Read(id,89,1489,0,false,Frenzy);
        watch.Read(id+1,99,1489,0,false,Frenzy);
        watch.Read(id,0,1489,0,false,Frenzy);
        watch.Read(id,91,1497,0,false,Frenzy);
        watch.EndSample();
        Check(!watch.Observed,"old, different actor, zero sequence and wrong action");
        watch.Read(id,93,1497,0,false,Frenzy);
        watch.Read(id,92,0,1489,false,Frenzy);
        watch.EndSample();
        Check(watch.Observed && !watch.CanFinish(id,true,true,true,true),"alternate action in same effect buffer");
        watch.Engaged=true;
        Check(watch.CanFinish(id,true,true,true,true),"fresh confirmed response on locked teacher");
        Check(!watch.CanFinish(id+1,true,true,true,true) && !watch.CanFinish(id,false,true,true,true),
            "never follow a replaced teacher");
        Check(!watch.CanFinish(id,true,false,true,true) && !watch.CanFinish(id,true,true,false,true) &&
            !watch.CanFinish(id,true,true,true,false),"alive, targetable and combat checks");
        var repeat=new TeacherWatch(id,4) {Engaged=true};
        Check(!repeat.CanFinish(id,true,true,true,true),"new pull has no proof");
        repeat.Read(id,uint.MaxValue,1489,0,true,Frenzy);
        repeat.EndSample();
        repeat.Read(id,1,1489,0,false,Frenzy);
        Check(repeat.CanFinish(id,true,true,true,true),"action sequence rollover");

        var zu=new TeacherWatch(id,4);
        Check(zu.Priority(1,2267,0x8F7,false,false,true)<0,"never start by attacking an egg");
        zu.Engaged=true;
        Check(zu.Priority(1,2267,0x8F7,false,false,true)==1,"Zu egg");
        zu.TriedEgg(1);
        zu.TriedEgg(1);
        Check(zu.Priority(1,2267,0x8F7,false,false,true)==0 &&
            zu.Priority(2,2267,0x8F8,false,false,true)==1,"finish first before second, retries do not consume eggs");
        zu.TriedEgg(2);
        Check(zu.Priority(3,2267,0x8F7,false,false,true)<0 && zu.Priority(2,2267,0x8F8,false,false,true)==0,
            "never pull a third egg");
        Check(zu.Priority(1,2267,0x8F6,false,false,true)<0 && zu.Priority(1,2268,0x8F7,false,false,true)<0,
            "exact egg identity");
        Check(watch.Priority(1,2267,0x8F7,false,false,true)<0 &&
            new TeacherWatch(id,63){Engaged=true}.Priority(1,2267,0x8F7,false,false,true)<0,
            "no eggs once observed or when learning Sonic Boom");
        Check(zu.Priority(id,2261,0x8F4,false,true,true)<0 &&
            zu.Priority(2,2261,0x8F4,true,true,true)<0,"exclude locked and other teachers from add targeting");
        Check(zu.Priority(3,1,1,false,false,true)<0 && zu.Priority(3,1,1,false,true,true)>=0,
            "only ordinary enemies directly attacking the player");
        var king=new TeacherWatch(id,15){Engaged=true};
        Check(king.Priority(2,1550,0x3A3,false,true,true)<0 && king.Priority(3,2180,0x8D5,false,true,true)<0 &&
            king.Priority(2,1550,0x3A3,false,true,false)>=0,"protect Tonberries until King disappears");
        var commander=new TeacherWatch(id,19){Engaged=true};
        Check(commander.Priority(2,2655,0xAF0,false,true,true)<0 &&
            commander.Priority(3,2654,0xAE8,false,false,true)==0,"avoid bombs and clear sniper");
        var angon=new TeacherWatch(id,38){Engaged=true};
        Check(angon.Priority(2,3092,0xDCB,false,false,true)==0 &&
            angon.Priority(2,3092,0xDCB,false,false,false)<0,"clear Fire Angon only during its encounter");
        static Progress Book()=>new(){Valid=true,OnBlue=true};
        var learned=Book();
        learned.Learned.Add(4);
        Check(watch.AfterFight(learned,1,false)==Activity.Learned &&
            watch.AfterFight(learned,1,true)==Activity.Running,"learned flag and no combat handoff");
        watch.Death(id+1,true,true,0);
        watch.Death(id,false,true,0);
        watch.Death(id,true,false,0);
        watch.Death(id,true,true,500);
        Check(!watch.Defeated && watch.AfterFight(Book(),30000,false)==Activity.Running,
            "vanished, replaced or still alive is never a confirmed defeat");
        watch.Death(id,true,true,0);
        var stale=Book();
        Check(watch.Defeated && !watch.CanFinish(id,true,true,true,true) &&
            watch.AfterFight(stale,32000,false)==Activity.Running &&
            watch.AfterFight(stale,40000,false)==Activity.Running &&
            watch.AfterFight(Book(),41000,false)==Activity.Running,"do not retry on a stale spellbook");
        Check(watch.AfterFight(Book(),42000,true)==Activity.Running &&
            watch.AfterFight(Book(),43000,false)==Activity.Running &&
            watch.AfterFight(Book(),48999,false)==Activity.Running &&
            watch.AfterFight(Book(),49000,false)==Activity.Attempt,"six continuous seconds out of combat");
        var siren=DungeonTeachers.All.Single(x=>x.SourceId=="9:d17:siren");
        var fight=new TeacherWatch(id,9){Engaged=true};
        fight.Completion(siren,17,160);
        Check(!fight.Defeated,"completion before teaching action");
        fight.Read(id,50,1486,0,false,siren.Teaches);
        fight.Completion(siren,18,160);
        fight.Completion(siren,17,161);
        Check(!fight.Defeated,"wrong completion event");
        fight.Completion(siren,17,160);
        Check(fight.Defeated,"matching final boss cutscene");
        Check(TeacherWatch.ReadyToFinish(true,null,0) && TeacherWatch.ReadyToFinish(true,true,-1) &&
            !TeacherWatch.ReadyToFinish(true,false,0) && !TeacherWatch.ReadyToFinish(false,true,0) &&
            !TeacherWatch.ReadyToFinish(true,null,500),"wait for every requested effect and delayed impact");
        Check(TeacherWatch.ChipVangob(5500,10000,true,false,true) &&
            !TeacherWatch.ChipVangob(4500,10000,true,false,true) &&
            !TeacherWatch.ChipVangob(1000,1200,true,false,true) &&
            !TeacherWatch.ChipVangob(5500,10000,true,true,true) &&
            !TeacherWatch.ChipVangob(5500,10000,true,false,false),"safe bounded HP reduction");
        var ifrit=new TeacherWatch(id,45){Engaged=true};
        Check(ifrit.Priority(2,1186,0xD0,false,false,true)==0 &&
            ifrit.Priority(2,1186,0xD1,false,false,true)<0,"infernal nail only");
        var bubble=new TeacherWatch(id,43){Engaged=true};
        Check(bubble.Priority(2,1383,0x428,false,false,true)==0,"break Queer Bubble");
        var mistress=new TeacherWatch(id,28){Engaged=true};
        Check(mistress.Priority(2,1536,0x4B10,false,false,true)<0,"no fruit before Bad Breath");
        mistress.Read(id,1,45996,0,false,x=>x==45996);
        Check(mistress.Priority(2,1536,0x4B10,false,false,true)==0 &&
            mistress.Priority(3,1535,0x4B0F,false,false,true)==1,"fruit before seedling after Bad Breath");
        HashSet<int> slots=[1,2,17,24,33,63,97];
        Check(TeacherWatch.Shot(slots,10000,true)==24 && TeacherWatch.Shot(slots,10000,false)==63,
            "interrupt an add but never a teacher");
        Check(TeacherWatch.Shot(slots,900,false)==17 &&
            TeacherWatch.Shot(new HashSet<int>{1,2,33,97},900,false)==1,"Blood Drain and no-cleave fallback");
        Vector3 here=new(0,0,23),teacher=Vector3.Zero;
        var remote=new Vector3(0,0,67);
        Check(TeacherApproach.Prefix(here,remote,[remote]) is {Count:1} limited &&
            Math.Abs(Vector3.Distance(here,limited[0])-15)<.01f,"bounded MTR opening approach");
        Check(TeacherApproach.Prefix(here,remote,[teacher])==null &&
            TeacherApproach.Prefix(here,remote,[new Vector3(0,8,30),remote])==null &&
            TeacherApproach.Prefix(here,remote,[new Vector3(float.NaN),remote])==null,
            "no partial, unsafe or invalid path");
        var melee=TeacherApproach.Goal(here,teacher,3,2,true,1);
        Check(melee is {} near && near.Z is >3 and <5 && near.X==0,"melee approach outside the hitbox");
        var range=TeacherApproach.Goal(here,teacher,3,12,true,1);
        Check(range is {} distance && distance.Z is >13 and <15,"respect the preferred ranged opening");
        Check(!TeacherApproach.Needed(10,TeacherApproach.Range(12,false),true) &&
            TeacherApproach.Needed(10,TeacherApproach.Range(2,false),true) &&
            !TeacherApproach.Needed(10,TeacherApproach.Range(2,true),true),"stop closing after the action resolves");
        Check(TeacherApproach.Needed(3,9,false) &&
            TeacherApproach.Goal(new(0,0,5),teacher,3,9,false,1) is {} around &&
            Math.Abs(around.X)>2 && Vector3.Distance(teacher,around)<6,"look for a clear shot when blocked");
        Check(TeacherApproach.Goal(new(0,6,10),teacher,3,2,true,1)==null &&
            TeacherApproach.Goal(new(0,0,50),teacher,3,2,true,1)==null &&
            TeacherApproach.Goal(new(float.NaN,0,5),teacher,3,2,true,1)==null,
            "no floor changes, long chases or invalid coordinates");
        var goal=melee!.Value;
        Vector3[] sent=[new(0,0,15),goal];
        Check(TeacherApproach.Safe(here,goal,[..sent],[]) &&
            !TeacherApproach.Safe(here,goal,[..sent],[(new Vector3(0,0,10),1f)]) &&
            !TeacherApproach.Safe(here,goal,[new Vector3(9,0,20),goal],[]) &&
            !TeacherApproach.Safe(here,goal,[new Vector3(0,0,7)],[]),"short mesh route avoids unrelated enemies");
        Check(TeacherApproach.Owns(sent,[goal]) && !TeacherApproach.Owns(null,[goal]) &&
            !TeacherApproach.Owns(sent,[new(1,0,15),goal]) && !TeacherApproach.Owns(sent,[]),
            "stop only the remaining suffix of our route");
        Console.WriteLine($"PASS {count} selected dungeon encounter checks");
    }
}
