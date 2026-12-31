using System.Numerics;
using Dalamud.Game.ClientState.Objects.Types;
using Newtonsoft.Json;
using SentinelCore.Ipc;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;
using ActionRow=Lumina.Excel.Sheets.Action;

namespace SentinelAzure;

public sealed class StageAttempt
{
    public int Stage,Act;
    public string Outcome="Stopped";
    public bool Joined;
    public long Start,End,Moving,Idle,Holding,Casting;
    public int Rejected,Cancelled,Defenses;
    public int? Interruptions,Damage,Healing;
    public int[] Equipped=[];
    public int[]? Executed;
    public List<uint> EnemyActions=[];
    public List<string> Mechanics=[];
    internal long Elapsed=>Math.Max(0,End-Start);
    internal bool BestEligible=>Outcome=="Clear" && !Joined && Elapsed>0 && Act>0;
    internal void Sample(long ms,bool moved,bool waiting,bool casting)
    {
        if (ms is <=0 or >650) return; // No credit for gaps while loading or suspended.
        if (moved) Moving+=ms;
        else if (casting) Casting+=ms;
        else if (waiting) Holding+=ms;
        else Idle+=ms;
    }
    internal static StageAttempt? Best(IEnumerable<StageAttempt> history,int n)=>
        history.Where(a=>a.Stage==n && a.BestEligible).MinBy(a=>a.Elapsed);
}

public sealed record LessonResult(int Spell,string Source,string Outcome,long Unix);

internal sealed partial class Feature
{
    internal string ExportDisplay()=>fresh && owner!=0 && services.Player.ContentId==owner
        ?JsonConvert.SerializeObject(new { character.Tracker }):"";
    internal bool RestoreDisplay(string json,bool apply)
    {
        if (!fresh || owner==0 || services.Player.ContentId!=owner || running || json.Length>256) return false;
        try
        {
            var doc=Newtonsoft.Json.Linq.JObject.Parse(json);
            if (doc.Count!=1 || doc["Tracker"]?.Type!=Newtonsoft.Json.Linq.JTokenType.Boolean) return false;
            if (apply) { character.Tracker=(bool)doc["Tracker"]!; Changed(); }
            return true;
        }
        catch { return false; }
    }
    private StageAttempt? review;
    private bool adopted;
    private int reviewIndex,treeSpell=1;
    private long prevSample,nextEnemy;
    private Vector3 priorPosition;
    private string reviewMessage="";
    private Progress? planScan;
    private PlannedSpell[] routePreview=[];
    private long previewAt;
    private void SaveLesson(PlannedSpell plan,string outcome)
    {
        character.Lessons.Insert(0,new(plan.Spell.Number,plan.Pick.Source.Id,outcome,DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        if (character.Lessons.Count>300) character.Lessons.RemoveRange(300,character.Lessons.Count-300);
        Changed();
    }
    private void RecordFrame(int stage,long now)
    {
        // Read-only and isolated. Missing review data must never break an active run.
        try
        {
            if (arena.Step!=ArenaStep.Fight)
            {
                if (review!=null && arena.Step is ArenaStep.Results or ArenaStep.Recover)
                    FinishReview(arena.Step==ArenaStep.Results?"Clear":"Defeat");
                return;
            }
            if (services.Objects.LocalPlayer is not {} actor || services.Player.ContentId!=owner ||
                services.Client.TerritoryType!=StageIdentity.Territory) return;
            if (review==null)
            {
                review=new() {Stage=stage,Start=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),Joined=adopted,
                    Equipped=[..progress.Equipped.Order()]};
                prevSample=nextEnemy=now;
                priorPosition=actor.Position;
            }
            var a=review;
            a.Act=Math.Max(a.Act,arena.Act);
            a.Rejected=arena.Rejections;
            a.Cancelled=arena.Cancellations;
            a.Defenses=arena.Defenses;
            if (arena.Response is {Length:>0} reason && a.Mechanics.Count<12 && !a.Mechanics.Contains(reason))
                a.Mechanics.Add(reason);
            a.Sample(now-prevSample,Vector3.DistanceSquared(actor.Position,priorPosition)>.01f,
                arena.Holding,actor.IsCasting);
            prevSample=now;
            priorPosition=actor.Position;
            a.End=a.Start+Math.Clamp(now-reviewTick,0,2100000);
            if (now<nextEnemy || a.EnemyActions.Count>=32) return;
            nextEnemy=now+250;
            foreach (var obj in services.Objects)
                if (obj is IBattleNpc {IsCasting:true,CastActionId:>0} npc &&
                    npc.BattleNpcKind is Dalamud.Game.ClientState.Objects.Enums.BattleNpcSubKind.Combatant or
                        Dalamud.Game.ClientState.Objects.Enums.BattleNpcSubKind.BNpcPart &&
                    !a.EnemyActions.Contains(npc.CastActionId))
                {
                    a.EnemyActions.Add(npc.CastActionId);
                    if (a.EnemyActions.Count>=32) break;
                }
        }
        catch { /* Observation gaps are left uncredited. */ }
    }
    private long reviewTick;
    private sealed record RunEvidence(int[]? Actions,int? Interrupted,int? DamageTaken,int? HealingDone);
    private void FinishReview(string result)
    {
        if (review is not {} a) return;
        review=null;
        a.End=Math.Max(a.Start,a.End);
        a.Outcome=result;
        try
        {
            var ch=services.Pi.GetIpcSubscriber<long,long,string>("SentinelRewind.Run.v1");
            if (services.Player.ContentId==owner && ch.HasFunction && ch.InvokeFunc(a.Start,a.End) is { Length: >0 and <=64000 } json &&
                JsonConvert.DeserializeObject<RunEvidence>(json) is {} e)
            {
                a.Executed=e.Actions?.Select(id=>progress.ActionIds.FirstOrDefault(kv=>kv.Value==id).Key)
                    .Where(n=>n>0).Take(240).ToArray();
                a.Interruptions=e.Interrupted;
                a.Damage=e.DamageTaken;
                a.Healing=e.HealingDone;
            }
        }
        catch { /* Rewind is optional. Never treat issued requests as successful actions. */ }
        character.Runs.Insert(0,a);
        if (character.Runs.Count>100) character.Runs.RemoveRange(100,character.Runs.Count-100);
        if (a.BestEligible && (!character.BestStage.TryGetValue(a.Stage,out var best) || a.Elapsed<best))
            character.BestStage[a.Stage]=a.Elapsed;
        reviewIndex=0;
        Changed();
    }
    private static string ElapsedLabel(long ms)=>TimeSpan.FromMilliseconds(Math.Clamp(ms,0,3600000)).ToString(@"mm\:ss\.f");
    private void ReadPlan()
    {
        if (planScan==progress && Environment.TickCount64<previewAt) return;
        planScan=progress;
        previewAt=Environment.TickCount64+5000;
        routePreview=Planner.Route(progress.LiveSpells,Context,character.Preferences);
    }
    internal IEnumerable<ActivityOffer> Offers()
    {
        if (!fresh || !progress.OnBlue || !progress.Valid || running || owner==0 || services.Player.ContentId!=owner || services.Client.IsPvP)
            yield break;
        ReadPlan();
        foreach (var p in routePreview.Where(x=>x.Pick.Automated).Take(4))
        {
            var site=p.Pick.Source;
            int group=routePreview.Count(m=>m.Pick.Stop==p.Pick.Stop && m.Pick.Automated);
            yield return new("Azure",$"Learn #{p.Spell.Number} {p.Spell.Name}",$"{site.Location} · {group} available lesson(s) here",
                "Chance to learn Blue Magic",Math.Clamp((int)Math.Ceiling(p.Pick.Minutes),1,1440),
                Value:character.Selected.Contains(p.Spell.Number)?90:50,Objectives:group,RowId:(uint)p.Spell.Number,
                Territory:site.TerritoryId,Job:36,GilCost:progress.TeleportGil.GetValueOrDefault(site.TerritoryId,-1));
        }
        var stage=progress.Stages.FirstOrDefault(x=>x.Done==false && StageRoute.Eligible(progress,(int)x.Id) &&
            StageSet(LoadoutMode.Carnivale,(int)x.Id).Set.Ready);
        if (stage!=null) yield return new("Azure",$"Masked Carnivale · Stage {stage.Id}","Unlocked stage with a ready loadout",
            "First clear",10,Value:65,Job:36);
    }
    private float Branch(ObsidianCanvas c,float y,int number,int depth,HashSet<int> path,ref int budget)
    {
        if (budget<=0 || depth>4 || !path.Add(number)) return y;
        budget--;
        var spell=progress.LiveSpells.FirstOrDefault(s=>s.Number==number);
        float x=12+depth*22;
        if (depth>0)
        {
            c.Line(x-12,y-6,x-12,y+14,Rule,1);
            c.Line(x-12,y+14,x-3,y+14,Rule,1);
        }
        bool known=progress.Learned.Contains(number);
        c.Text($"#{number} {spell?.Name} · "+(known?"learned":"missing"),x,y+14,15,c.Width-x-12,known?Mint:Gold,true);
        y+=29;
        if (spell!=null && (!known || depth==0))
        {
            var choice=Planner.Rank(spell,Context,character.Preferences).FirstOrDefault();
            if (choice!=null)
            {
                var s=choice.Source;
                y=Note(c,y,$"{s.Enemy} · {s.Location} · {s.Ability} · "+(choice.Available?$"~{choice.Minutes:0.#} min":choice.Reason));
                if (s.RequiredSpells>0) y=Note(c,y,$"Spellbook threshold · {progress.Learned.Count}/{s.RequiredSpells}");
                foreach (int prerequisite in s.Prerequisites) y=Branch(c,y,prerequisite,depth+1,path,ref budget);
                if (s.Stage>0 && AzureStages.Find(s.Stage) is {} strategy)
                    foreach (var group in Tactics.Plan(strategy,progress).Required.Where(g=>g.Length>0))
                    {
                        if (group.Length>1) y=Note(c,y,"Choose one · "+SpellNames(group));
                        y=Branch(c,y,group.FirstOrDefault(progress.Learned.Contains,group[0]),depth+1,path,ref budget);
                    }
            }
        }
        path.Remove(number);
        return y;
    }
    private void ReviewPage(ObsidianCanvas c)
    {
        float y=Header(c,"Blue Mage review","Stage attempts and spell learning · local character history");
        float w=(c.Width-24)/2;
        if (ChallengeButton(c,"report","Report Issue",8,y,w,services!=null) && services!=null)
            reviewMessage=PlanningPort.Report(services.Pi,"SentinelAzure")?"Review the local Rewind report.":"Rewind is unavailable.";
        if (ChallengeButton(c,"compare","Stage guides",16+w,y,w)) { settings.Page=3; Changed(); }
        y+=42;
        if (reviewMessage!="") y=Note(c,y,reviewMessage);
        if (character.Runs.Count>0)
        {
            reviewIndex=Math.Clamp(reviewIndex,0,character.Runs.Count-1);
            var a=character.Runs[reviewIndex];
            y=Section(c,y,$"Stage {a.Stage} · Act {a.Act} · {a.Outcome} · {DateTimeOffset.FromUnixTimeMilliseconds(a.Start).LocalDateTime:g}");
            if (ChallengeButton(c,"back","Newer",8,y,w,reviewIndex>0)) reviewIndex--;
            if (ChallengeButton(c,"forward","Older",16+w,y,w,reviewIndex+1<character.Runs.Count)) reviewIndex++;
            y+=39;
            y=Line(c,y,a.Joined?"Joined in progress":"Observed stage time",ElapsedLabel(a.Elapsed));
            if (character.BestStage.TryGetValue(a.Stage,out var best)) y=Line(c,y,"Best observed clear",ElapsedLabel(best),Mint);
            y=Line(c,y,"Moving · stationary casting",ElapsedLabel(a.Moving)+" · "+ElapsedLabel(a.Casting));
            y=Line(c,y,"Idle sample · tactical wait",ElapsedLabel(a.Idle)+" · "+ElapsedLabel(a.Holding));
            y=Line(c,y,"Rejected requests · own cast cancels",$"{a.Rejected} · {a.Cancelled}");
            y=Line(c,y,"Possible interruptions · urgent responses",$"{a.Interruptions?.ToString()??"Unknown"} · {a.Defenses}");
            y=Line(c,y,"Damage taken · healing done",$"{a.Damage?.ToString()??"Unknown"} · {a.Healing?.ToString()??"Unknown"}");
            y=Note(c,y,"Equipped · "+SpellNames(a.Equipped));
            y=Note(c,y,"Confirmed Blue Magic · "+(a.Executed==null?"Rewind evidence unavailable":a.Executed.Length==0?"None observed":
                string.Join(" · ",a.Executed.GroupBy(x=>x).Select(g=>$"#{g.Key} ×{g.Count()}"))));
            if (services!=null && a.EnemyActions.Count!=0)
                y=Note(c,y,"Observed enemy casts · "+string.Join(", ",a.EnemyActions.Select(id=>
                    services.Data.GetExcelSheet<ActionRow>().GetRowOrDefault(id)?.Name.ExtractText()??$"Action {id}")));
            foreach (var hint in a.Mechanics) y=Note(c,y,hint,Gold);
            if (a.Outcome!="Clear" && AzureStages.Find(a.Stage) is {} guide)
            {
                y=Note(c,y,"Review · "+guide.Warning,Gold);
                if (a.Act>0 && a.Act<=guide.Acts.Length) y=Note(c,y,guide.Acts[a.Act-1]);
                if (a.Rejected>0) y=Note(c,y,"Check range and line of sight before retrying failed actions.");
                if (a.Interruptions>0) y=Note(c,y,"Compare movement and cast bars in Rewind. A defensive cancellation can be intentional.");
            }
            var compare=StageAttempt.Best(character.Runs.Skip(reviewIndex+1),a.Stage);
            if (compare!=null)
            {
                y=Section(c,y,"Compared with fastest earlier clear in history");
                y=Line(c,y,"Elapsed · movement difference",$"{(a.Elapsed-compare.Elapsed)/1000d:+0.0;-0.0;0}s · {(a.Moving-compare.Moving)/1000d:+0.0;-0.0;0}s");
                y=Line(c,y,"Rejects · cancels difference",$"{a.Rejected-compare.Rejected} · {a.Cancelled-compare.Cancelled}");
                if (a.Executed!=null && compare.Executed!=null)
                    y=Note(c,y,"Spells used only in the earlier clear · "+SpellNames(compare.Executed.Except(a.Executed)));
            }
            if (ChallengeButton(c,"focus","View attempt in Rewind",8,y,c.Width-16,services!=null) && services!=null)
            {
                try { reviewMessage=services.Pi.GetIpcSubscriber<long,bool>("SentinelRewind.Focus.v1").InvokeFunc(a.End)?
                    "Rewind opened.":"The recording is no longer available."; }
                catch { reviewMessage="Rewind is unavailable."; }
            }
            y+=40;
        }
        else y=Note(c,y,"No observed automated stage attempts. A review appears after combat.");
        if (progress.OnBlue && progress.UpgradeSlots.Count>0)
        {
            y=Section(c,y,"Gear to review · below current average item level");
            foreach (var s in progress.UpgradeSlots.OrderBy(s=>s.Level).Take(3))
                y=Note(c,y,$"{s.Label} · look for compatible casting gear above i{s.Level}. Check level sync and stats before replacing.");
        }
        y=Section(c,y,"Learning route and prerequisites");
        ReadPlan();
        y=Line(c,y,"Estimated for currently available lessons",$"~{routePreview.Sum(p=>p.Pick.Minutes):0.#} min · {routePreview.Length} lessons");
        y=Note(c,y,"Sum of source estimates. Locked and unavailable methods excluded. Travel overlap and random retries can change this.");
        y=Number(c,y,"Spell number",ref treeSpell,1,Math.Max(1,directory.Max(s=>s.Number)),1);
        int budget=14;
        y=Branch(c,y,treeSpell,0,[],ref budget);
        if (budget==0) y=Note(c,y,"Tree shortened. Choose a prerequisite to inspect its branch.");
        y=Section(c,y,"Combination readiness");
        foreach (int[] pair in new int[][] { [33,92], [12,9], [12,109], [77,30,91] })
            y=Line(c,y,SpellNames(pair),pair.All(progress.Learned.Contains)?"Learned":"Missing "+string.Join(", ",pair.Except(progress.Learned)),pair.All(progress.Learned.Contains)?Mint:Gold);
        y=Section(c,y,"Learning attempts · most recent 20");
        foreach (var entry in character.Lessons.Take(20))
        {
            var source=directory.FirstOrDefault(s=>s.Number==entry.Spell)?.Sources.FirstOrDefault(s=>s.Id==entry.Source);
            y=Line(c,y,$"{DateTimeOffset.FromUnixTimeSeconds(entry.Unix).LocalDateTime:g} · #{entry.Spell} {source?.Location}",entry.Outcome);
        }
        End(c,y);
    }
}
