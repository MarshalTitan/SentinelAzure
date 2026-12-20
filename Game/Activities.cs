using Dalamud.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Excel.Sheets;
using NativeUI = FFXIVClientStructs.FFXIV.Client.Game.UI.UIState;

namespace SentinelAzure;

internal sealed unsafe partial class GameReader
{
    private sealed record Stage(int Number, string Name, InstanceContent Duty, int Level, string Hint,
        string[] Weak, string[] Resists);
    private Stage[]? stages;
    private List<Objective> weekly = [];
    private Dictionary<int,int[]> weeklyScores = [];
    private DateTime week;
    private bool requireReopen;
    private long briefingAt;
    private Dictionary<uint,string>? bonus;
    private (Achievement Row,string Name,string Description)[]? achievements;
    private (uint Id,string Name,InstanceContent? Duty,int Size)[]? logs;

    private Stage[] LoadStages()
    {
        var instances=services.Data.GetExcelSheet<InstanceContent>();
        var stageNames=services.Data.GetExcelSheet<ContentFinderCondition>()
            .Where(c=>c.ContentLinkType==1 && c.Content.RowId>35000 && c.Content.RowId<36000)
            .GroupBy(c=>c.Content.RowId).ToDictionary(g=>g.Key,g=>g.First());
        var arrangement=services.Data.GetSubrowExcelSheet<AOZArrangement>();
        var bosses=services.Data.GetExcelSheet<AOZBoss>();
        var result=new List<Stage>();
        foreach (var row in services.Data.GetExcelSheet<AOZContent>())
        {
            if (row.RowId==0 || instances.GetRowOrDefault(35000+row.RowId) is not {} duty) continue;
            var acts=new List<string>();
            var weaknesses=new HashSet<string>();
            HashSet<string>? shared=null;
            bool complete=true;
            void Act(byte kind,uint id)
            {
                if (kind==0 || id==0) return;
                var enemies=new Dictionary<uint,string>();
                void Add(AOZContentBriefingBNpc enemy)
                {
                    if (enemy.RowId==0 || enemies.ContainsKey(enemy.RowId)) return;
                    string name=enemy.BNpcName.ValueNullable?.Singular.ExtractText() ?? "";
                    if (name.Length==0) { complete=false; return; }
                    var info=new List<string> {name};
                    if (!enemy.HideStats)
                    {
                        (byte Code,string Name)[] affinity=[(enemy.Fire,"fire"),(enemy.Ice,"ice"),
                            (enemy.Wind,"wind"),(enemy.Earth,"earth"),(enemy.Thunder,"lightning"),
                            (enemy.Water,"water"),(enemy.Slashing,"slashing"),(enemy.Piercing,"piercing"),
                            (enemy.Blunt,"blunt"),(enemy.Magic,"magic")];
                        var weak=affinity.Where(a=>a.Code==20).Select(a=>a.Name).ToArray();
                        var resists=affinity.Where(a=>a.Code==21).Select(a=>a.Name).ToArray();
                        weaknesses.UnionWith(weak);
                        if (shared==null) shared=[..resists];
                        else shared.IntersectWith(resists);
                        if (weak.Length!=0) info.Add("weak to "+string.Join("/",weak));
                        if (resists.Length!=0) info.Add("resists "+string.Join("/",resists));
                        if (row.RowId!=11)
                        {
                            if (enemy.InterruptionVuln) info.Add("interruptible");
                            if (enemy.StunVuln) info.Add("can be stunned");
                        }
                    }
                    else complete=false;
                    enemies[enemy.RowId]=string.Join(" · ",info);
                }
                if (kind==1 && arrangement.GetRowOrDefault(id) is {} group)
                {
                    foreach (var slot in group)
                        if (slot.AOZContentBriefingBNpc.ValueNullable is {} enemy) Add(enemy);
                }
                else if (kind is 2 or 3 && bosses.GetRowOrDefault(id) is {} boss && boss.Boss.ValueNullable is {} chief)
                    Add(chief);
                if (enemies.Count==0) complete=false;
                acts.Add($"Act {acts.Count+1} · "+(enemies.Count==0?"Check the briefing":string.Join(" / ",enemies.Values)));
            }
            Act(row.Act1FightType,row.Act1.RowId);
            Act(row.Act2FightType,row.Act2.RowId);
            Act(row.Act3FightType,row.Act3.RowId);
            if (!stageNames.TryGetValue(duty.RowId,out var condition)) continue;
            string name=condition.Name.ExtractText();
            // An element resisted by one enemy can still be essential for
            // a different target. Exclude only common, verified resistances.
            static string[] Labels(IEnumerable<string> labels) =>
                labels.Order().Select(x=>char.ToUpperInvariant(x[0])+x[1..]).ToArray();
            result.Add(new((int)row.RowId,name,duty,condition.ClassJobLevelRequired,string.Join("\n",acts),Labels(weaknesses),
                complete && shared!=null ? Labels(shared) : []));
        }
        return result.OrderBy(s=>s.Number).ToArray();
    }

    private void ReadStages(Progress p)
    {
        stages??=LoadStages();
        if (stages.Length==0) throw new InvalidDataException();
        foreach (var stage in stages)
        {
            bool unlocked=services.Unlock.IsInstanceContentUnlocked(stage.Duty);
            p.StageLevels[stage.Number]=stage.Level;
            bool cleared=NativeUI.IsInstanceContentCompleted(stage.Duty.RowId);
            if (unlocked) p.UnlockedStages.Add(stage.Number);
            if (cleared) p.Cleared.Add(stage.Number);
            p.Weaknesses[stage.Number]=stage.Weak;
            p.Resistances[stage.Number]=stage.Resists;
            p.Stages.Add(new(stage.Name,cleared,(unlocked?"":"Locked · ")+stage.Hint,(uint)stage.Number));
        }
        p.StagesAvailable=true;
    }

    private void ClearWeekly() { weekly=[]; weeklyScores=[]; briefingAt=0; week=default; requireReopen=false; }
    internal static DateTime Reset(DateTime utc)
    {
        var candidate=utc.Date.AddHours(8);
        candidate=candidate.AddDays(-(((int)candidate.DayOfWeek+5)%7));
        return utc<candidate ? candidate.AddDays(-7) : candidate;
    }

    private void ReadWeekly(Progress p)
    {
        DateTime start=Reset(DateTime.UtcNow);
        if (start!=week)
        {
            bool openAcrossReset=week!=default && briefingAt!=0;
            ClearWeekly();
            week=start;
            requireReopen=openAcrossReset;
        }
        var agent=AgentAozContentBriefing.Instance();
        // The briefing refreshes these fields asynchronously. Outside the
        // window, retain only a set already verified on this character/week.
        if (agent==null || !agent->IsAgentActive() || agent->AozContentData==null)
        { briefingAt=0; requireReopen=false; }
        else if (requireReopen || DateTime.UtcNow<start.AddSeconds(30))
        {
            p.MissingData.Add("Weekly reset in progress. Close and reopen the briefing after the reset.");
            return;
        }
        else if (briefingAt==0) briefingAt=Environment.TickCount64;
        else if (Environment.TickCount64-briefingAt>=3000 && p.StagesAvailable && stages!=null)
        {
            var ids=agent->WeeklyAozContentIds.ToArray();
            if (ids.Length==3 && ids.Distinct().Count()==3 && ids.All(id=>stages.Any(s=>s.Number==id)))
            {
                bonus??=services.Data.GetExcelSheet<AOZScore>()
                    .Where(b=>b.RowId>0).ToDictionary(b=>b.RowId,b=>b.Name.ExtractText()+" · "+b.Description.ExtractText());
                var next=new List<Objective>();
                var scores=new Dictionary<int,int[]>();
                AozWeeklyFlags[] flags=[AozWeeklyFlags.Novice,AozWeeklyFlags.Moderate,AozWeeklyFlags.Advanced];
                for (int i=0;i<3;i++)
                {
                    var stage=stages.First(s=>s.Number==ids[i]);
                    var requirements=i switch { 0=>agent->NoviceRequirements,1=>agent->ModerateRequirements,
                        _=>agent->AdvancedRequirements };
                    var descriptions=new List<string>();
                    scores[stage.Number]=requirements.ToArray().Where(id=>id!=0).Select(id=>(int)id).Distinct().ToArray();
                    foreach (byte id in requirements)
                        if (id!=0) descriptions.Add(bonus.GetValueOrDefault(id,$"Check objective #{id} in the briefing."));
                    bool done=(agent->WeeklyCompletion & flags[i])!=0;
                    next.Add(new($"{flags[i]} · #{stage.Number} {stage.Name}",done,
                        descriptions.Count==0?"Complete the selected stage.":string.Join("\n",descriptions),ids[i]));
                }
                weekly=next;
                weeklyScores=scores;
            }
        }
        if (weekly.Count==0) p.MissingData.Add("Open the Masked Carnivale briefing for three seconds to refresh weekly goals.");
        p.Weekly=[..weekly];
        p.WeeklyScores=weeklyScores;
    }

    internal static bool BlueAchievement(uint id,string description) =>
        id is 2474 or 2475 or 2476 or 2739 or 3330 ||
        !description.Contains("phantom",StringComparison.OrdinalIgnoreCase) &&
        (description.Contains("blue mage",StringComparison.OrdinalIgnoreCase) ||
         description.Contains("masked carnivale",StringComparison.OrdinalIgnoreCase) ||
         description.Contains("blue magic",StringComparison.OrdinalIgnoreCase));

    private void ReadAchievements(Progress p)
    {
        if (achievements==null)
        {
            var local=services.Data.GetExcelSheet<Achievement>();
            achievements=services.Data.GetExcelSheet<Achievement>(ClientLanguage.English)
                .Where(a=>a.RowId!=0 && BlueAchievement(a.RowId,a.Description.ExtractText()))
                .Select(a=>local.GetRow(a.RowId)).Select(a=>(a,a.Name.ExtractText(),a.Description.ExtractText())).ToArray();
        }
        bool loaded=services.Unlock.IsAchievementListLoaded;
        foreach (var (row,name,description) in achievements)
            p.Achievements.Add(new(name,loaded?services.Unlock.IsAchievementComplete(row):null,description,row.RowId));
        if (!loaded) p.MissingData.Add("Open Achievements to load current completion flags.");
    }

    private void ReadLog(Progress p)
    {
        if (logs==null)
        {
            var instances=services.Data.GetExcelSheet<InstanceContent>();
            logs=services.Data.GetExcelSheet<AOZReport>()
                .Where(r=>r.RowId!=0 && r.ContentFinderCondition.RowId!=0)
                .Select(r=>r.ContentFinderCondition.Value)
                .Select(c=>
                {
                    var members=c.ContentMemberType.ValueNullable;
                    int size=members is {} m ? m.MembersPerParty*m.PartyCount : 0;
                    return (c.RowId,c.Name.ExtractText(),
                        c.ContentLinkType==1?instances.GetRowOrDefault(c.Content.RowId):null,size);
                })
                .ToArray();
        }
        foreach (var (id,name,duty,size) in logs)
        {
            string unlock=duty is not {} instance?"Check duty access":
                services.Unlock.IsInstanceContentUnlocked(instance)?"Duty unlocked":"Duty locked";
            // A regular duty clear cannot establish that an all-BLU run met
            // the Blue Mage Log conditions. Leave the mark unknown.
            var party=size>0 ? $" · {size} Blue Mages" : "";
            p.Log.Add(new(name,null,unlock+party+" · Check the Blue Mage Log for qualifying clears.",id));
        }
    }
}
