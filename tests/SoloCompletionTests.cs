using Newtonsoft.Json;
using SentinelCore.Diagnostics;

namespace SentinelAzure;

internal static class SoloCompletionTests
{
    internal static void Run()
    {
        int checks=0;
        void Check(bool ok,string reason)
        {
            if (!ok) throw new InvalidDataException("Solo Completion · "+reason);
            checks++;
        }
        var p=Program.Sample();
        p.Learned=[1,30,13,31,35,58];
        var ch=new Character();
        var pref=ch.Preferences;
        Check(pref.SoloOnly && !pref.AllowGroups && pref.RepeatUntilLearned && pref.RestoreOriginal &&
            pref.AutomaticEntry && pref.AutomaticExit && pref.AutomaticRetry && pref.DeathRecovery &&
            pref.AutomaticRepair && pref.SyncMode==DutySyncMode.Unsynced && ch.AutoEquip,"new character defaults");
        var old=JsonConvert.DeserializeObject<Character>("""{"AutoEquip":false,"Preferences":{"RepeatDungeonsUntilLearned":false,"AllowGroups":true}}""")!;
        old.Normalize();
        Check(!old.AutoEquip && !old.Preferences.RepeatDungeonsUntilLearned && !old.Preferences.SoloOnly,"keep legacy choices");
        Check(Feature.HubStart(old.Preferences)==(RunMode.Complete,"Complete Blue Mage"),"legacy Hub start");
        old.Preferences.HubStartsSolo=true;
        var saved=JsonConvert.DeserializeObject<Character>(JsonConvert.SerializeObject(old))!;
        saved.Normalize();
        Check(Feature.HubStart(saved.Preferences)==(RunMode.Solo,"Complete All Solo Spells") &&
              !pref.HubStartsSolo,"solo Hub start persists only for the selected character");
        var q=new WorkOrder {Mode=RunMode.Solo};
        ch.Queue=q;
        q.StartedMissing=SoloPlan.Missing(p,q);
        q.Initial=q.StartedMissing.Length;
        var ctx=new PlannerContext(p,q.Attempts,[],_=>true) {Misses=q.Misses, Failures=q.Failures};
        AzureSpell Spell(int n)=>p.LiveSpells.Single(x=>x.Number==n);
        foreach (var (n,teacher) in new[]{(63,"Anzu"),(91,"Master Coeurl"),(19,"Goblin"),(24,"Apkallu")})
        {
            var first=Planner.Route([Spell(n)],ctx,pref,true).Single().Pick;
            Check(first.Tier==2 && first.Source.Kind=="World" && first.Source.Enemy.Contains(teacher),
                $"field priority for #{n}");
        }
        var field=Spell(24).Sources.First(s=>s.Kind=="World");
        var only=Spell(24) with {Sources=[field]};
        for (int i=0;i<21;i++) q.Miss(field.Id);
        Check(Planner.Route([only],ctx,pref,true).Length==1 && SoloPlan.Attempts(only,q)==21,
            "qualified misses survive the old cap");
        pref.RepeatUntilLearned=false;
        Check(Planner.Route([only],ctx,pref,true).Length==0,"repeat opt-out keeps the cap");
        pref.RepeatUntilLearned=true;
        q.Reject(field.Id,"Path unavailable",100,true);
        Check(SoloPlan.NextRetry(q,p,pref,110)==280 &&
            Planner.Route([only],ctx with {Unavailable=q.Unavailable(110)},pref,true).Length==0,"temporary deferral");
        Check(Planner.Route([only],ctx with {Unavailable=q.Unavailable(281)},pref,true).Length==1,"retry after cooldown");
        for(int i=1;i<pref.MaxAttempts;i++) q.Reject(field.Id,"Path unavailable",100,true);
        Check(Planner.Route([only],ctx,pref,true).Length==0 && SoloPlan.NextRetry(q,p,pref,110)==0,
            "broken movement has a finite retry budget");
        q.RetryDeferred();
        Check(SoloPlan.Attempts(only,q)==21 && Planner.Route([only],ctx,pref,true).Length==1,"retry preserves miss history");
        Check(q.Credit(24) && !q.Credit(24),"single credit");
        SoloPlan.Reconcile(p,q);
        Check(q.Completed==0,"no credit from callback alone");
        p.Learned.UnionWith([24,81,82]);
        SoloPlan.Reconcile(p,q);
        Check(q.Completed==3 && !Planner.Route([only],ctx,pref,true).Any(),"confirmed and paired unlocks");
        var reload=JsonConvert.DeserializeObject<Character>(JsonConvert.SerializeObject(ch))!;
        Check(reload.Queue is {SoloRun:true,Completed:3} restored && restored.Misses[field.Id]==21 &&
            restored.StartedMissing!.SequenceEqual(q.StartedMissing),"resume queue after reload");
        p.Valid=false;
        p.Learned.Clear();
        SoloPlan.Reconcile(p,q);
        Check(q.Completed==3,"bad scan cannot erase a verified checkpoint");
        p.Valid=true;
        p.Learned.Add(1);
        foreach (var mode in new[]{RunMode.Dungeons,RunMode.Trials,RunMode.Raids})
        {
            var pool=SoloPlan.Pool(p.LiveSpells,new(){Mode=mode},pref).ToArray();
            Check(pool.Length>0 && pool.SelectMany(s=>s.Sources).All(x=>SoloPlan.Accept(mode,x)),mode+" cannot leak another category");
        }
        var a=Spell(12) with {Sources=[field with {Id="a",Prerequisites=[24]}]};
        var b=Spell(24) with {Sources=[field with {Id="b",Prerequisites=[12]}]};
        p.LiveSpells=[a,b];
        Check(SoloPlan.Prerequisites([a],ctx,ch).Length==0,"cyclic prerequisites terminate");
        p.LiveSpells=[a,only];
        Check(SoloPlan.Prerequisites([a],ctx,ch).Single().Spell.Number==24,"reachable prerequisite");
        Check(Feature.FaultKind("Teleport timeout")==SignalKind.TeleportFailed &&
            Feature.FaultKind("Navigation stopped")==SignalKind.NavigationFailed &&
            Feature.FaultKind("Rotation conflict")==SignalKind.ControllerFailed,"Rewind cause classification");
        Check(Feature.MayReturn(true,true,true,false,false,5000) &&
            !Feature.MayReturn(false,true,true,false,false,5000) &&
            !Feature.MayReturn(true,false,true,false,false,5000) &&
            !Feature.MayReturn(true,true,false,false,false,5000) &&
            !Feature.MayReturn(true,true,true,true,false,5000) &&
            !Feature.MayReturn(true,true,true,false,true,5000) &&
            !Feature.MayReturn(true,true,true,false,false,90000),"field death recovery guards");
        Check(SoloPlan.InParty(1,2) && SoloPlan.InParty(2,0) && !SoloPlan.InParty(1,0) && SoloPlan.InParty(-1,0),
            "party change and stale session guards");
        var index=Feature.Directory();
        foreach (var s in index)
            Check(s.Sources.Any() && s.Sources.All(x=>x.Id.Length>0),"acquisition records #"+s.Number);
        var supported=index.Where(s=>s.Sources.Any(SoloPlan.Supported)).ToArray();
        foreach (var kind in index.SelectMany(s=>s.Sources).Select(s=>s.Kind).Distinct())
        {
            bool Supported(AzureSource site)=>site.Kind==kind && SoloPlan.Supported(site);
            Console.WriteLine($"Scope {kind} · {index.Count(s=>s.Sources.Any(Supported))} spells, {index.SelectMany(s=>s.Sources).Count(Supported)} sites");
        }
        Console.WriteLine($"PASS {checks} Solo Completion checks · {supported.Length} distinct spell handlers, {index.Length-supported.Length} other spells");
    }
}
