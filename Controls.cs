using System.Numerics;
using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using SentinelCore.Navigation;
using static SentinelCore.UI.Obsidian;

namespace SentinelAzure;

internal sealed partial class Feature
{
    private static readonly string[] Profiles=Enum.GetNames<LoadoutMode>();
    private int historyOffset;

    private float QueueFraction(WorkOrder order)
    {
        if (order.Mode==RunMode.Leveling && progress.MaxLevel>0)
            return Math.Clamp((float)progress.Level/progress.MaxLevel,0,1);
        if (order.Mode==RunMode.Stages)
            return (float)order.Targets.Count(progress.Cleared.Contains)/Math.Max(1,order.Targets.Length);
        if (order.Mode==RunMode.Quests)
            return (float)progress.Quests.Count(x=>x.Done==true)/Math.Max(1,progress.Quests.Count);
        if (order.Mode==RunMode.Complete && challenge?.Mode==LoadoutMode.Carnivale)
            return (float)progress.Cleared.Count/Math.Max(1,progress.Stages.Count);
        return Math.Clamp((float)order.Completed/Math.Max(1,order.Initial),0,1);
    }
    private void QueuePage(ObsidianCanvas c)
    {
        float y=Header(c,"Automation queue","Starting a new queue replaces the paused one. Reloaded queues wait for Resume.");
        float w=(c.Width-8)/2;
        if (character.Queue is {} q)
        {
            y=Line(c,y,"Queue",$"{q.Mode} · {TimeLabel(q.Seconds)}");
            y=Line(c,y,"Verified steps",$"{q.Completed} · {q.Attempts.Values.Sum()} unsuccessful attempts");
            if (q.Mode==RunMode.Selected) y=Note(c,y,SpellNames(q.Targets.Except(progress.Learned)));
            if (q.Mode is RunMode.Weekly or RunMode.Stages or RunMode.Achievements)
                y=Note(c,y,"Selected objectives · "+string.Join(", ",q.Targets));
            if (q.LevelKills>0) y=Line(c,y,"Solo leveling",$"{q.LevelKills} verified kills · {q.LevelsGained} levels");
            if (q.StageNotes.Count>0)
            {
                y=Section(c,y,"Deferred stages");
                foreach (var (n,reason) in q.StageNotes.OrderBy(x=>x.Key))
                    y=Note(c,y,$"Stage {n} · {reason}",Gold);
            }
            if (q.Problems.Count>0 || q.SkippedQuests.Count>0 || q.Attempts.Count>0)
            {
                if (!running && c.Button("clear-retry","Reset limits and retry",0,y,w,32,ObsidianIcon.Play))
                { q.Retry(); Changed(); Resume(); }
                if (!running) y+=38;
                foreach (var item in q.Problems.TakeLast(8))
                    y=Note(c,y,item.Key+" · "+item.Value,Gold);
            }
        }
        if (!running)
        {
            if (c.Button("run-all","Complete Blue Mage",0,y,w,36,ObsidianIcon.Play,Mint)) Start(RunMode.Complete,[]);
            if (c.Button("all-stages","Queue uncleared stages",w+8,y,w,36,ObsidianIcon.Crest))
                Start(RunMode.Stages,progress.Stages.Where(o=>o.Done==false).Select(o=>(int)o.Id).ToArray());
            y+=44;
        }
        y=Section(c,y,"Spell sets");
        c.Cursor(6,y+3);
        ImGui.SetNextItemWidth((w-10)*c.Scale);
        ImGui.Combo("##loadout",ref profile,Profiles,Profiles.Length);
        if (c.Button("restore","Restore original set",w+8,y,w,32,ObsidianIcon.History) && !running)
        {
            manualSet=null;
            if (character.Backup.Pending) restoreUntil=Environment.TickCount64+45000;
            else status="No spell set to restore.";
        }
        y+=39;
        var mode=(LoadoutMode)profile;
        if (mode is LoadoutMode.Carnivale or LoadoutMode.Weekly or LoadoutMode.Achievement)
        {
            if (c.Button("stage-sets","Choose a stage or challenge",0,y,c.Width,32,ObsidianIcon.Crest))
                Go(mode==LoadoutMode.Carnivale?3:mode==LoadoutMode.Weekly?4:5);
            y+=40;
        }
        else
        {
            var preview=Set(mode,0);
            y=Note(c,y,preview.Reason,preview.Ready?Mint:Gold);
            y=Note(c,y,SpellNames(preview.Numbers));
            if (preview.Ready && !running)
            {
                if (c.Button("equip","Equip this set",0,y,w,34,ObsidianIcon.Book)) Equip(mode,0);
                y+=42;
            }
        }
        y=Note(c,y,"Automatic hunts restore the original slots when the run ends. Manual spell sets stay equipped until restored. A manual edit prevents an automatic overwrite.");
        y=Section(c,y,"Complete Blue Mage · priority");
        y=Note(c,y,"Move a task up or down to change the order. Azure skips objectives that need your help and rechecks after each success.");
        var sequence=character.Priority;
        for (int i=0;i<sequence.Count;i++)
        {
            c.Text($"{i+1}.  {Objectives.Label(sequence[i])}",9,y+16,15,c.Width-159);
            int j=i;
            if (i>0 && c.Button("up"+i,"Up",c.Width-146,y,68,29)) j=i-1;
            if (i+1<sequence.Count && c.Button("down"+i,"Down",c.Width-72,y,68,29)) j=i+1;
            if (j!=i) { (sequence[i],sequence[j])=(sequence[j],sequence[i]); Changed(); }
            y+=34;
        }
        End(c,y);
    }

    private void StatsPage(ObsidianCanvas c)
    {
        float y=Header(c,"Statistics","Verified progress and activity for this character");
        y=Line(c,y,"Active time",TimeLabel(character.Seconds));
        y=Line(c,y,"Spells acquired during runs",character.Acquired.ToString(),Mint);
        y=Line(c,y,"Field attempts with an outcome",character.Kills.ToString());
        y=Line(c,y,"Job quests verified",character.CompletedQuests.ToString());
        y=Line(c,y,"Deferred sources and quests",character.Deferrals.ToString());
        y=Section(c,y,"Learned by rank");
        for (int i=1;i<=5;i++)
        {
            var spells=progress.LiveSpells.Where(s=>s.Rank==i).ToArray();
            int n=spells.Count(s=>progress.Learned.Contains(s.Number));
            y=Line(c,y,$"Rank {i}",progress.Valid?$"{n} / {spells.Length}":"Unknown");
            c.Meter(10,y+7,c.Width-20,(float)n/Math.Max(1,spells.Length),Mint);
            y+=20;
        }
        End(c,y);
    }

    private void HistoryPage(ObsidianCanvas c)
    {
        float y=Header(c,"History","Last 150 queue decisions, results and recovery messages");
        if (providers.Any(p=>p.Name=="Sentinel Rewind" && p.Enabled))
        {
            if (c.Button("freeze","Capture in Sentinel Rewind",0,y,265,32,ObsidianIcon.History,Mint,
                "Replace the current in-memory Rewind capture. Nothing is exported."))
            {
                try
                {
                    status=services.Pi.GetIpcSubscriber<bool>("Sentinel.SentinelRewind.Capture.v1").InvokeFunc()
                        ? "Review the capture in Rewind." : "Rewind did not accept the request.";
                }
                catch (Exception) { status="Rewind capture unavailable. Check Plugins."; }
            }
            y+=40;
        }
        var entries=character.History;
        if (c.Button("newer","Newer",0,y,110,30)) historyOffset-=15;
        if (c.Button("older","Older",118,y,110,30)) historyOffset+=15;
        historyOffset=Math.Clamp(historyOffset,0,Math.Max(0,(entries.Count-1)/15*15));
        y+=40;
        if (entries.Count==0) y=Note(c,y,"No activity recorded for this character.");
        foreach (string line in entries.Skip(historyOffset).Take(15))
        {
            y=Note(c,y,line);
            c.Line(8,y,c.Width-8,y,Rule,1,.3f);
            y+=7;
        }
        End(c,y);
    }

    internal MtrDependency NavigationInstall { get; set; }

    private float NavigationCard(ObsidianCanvas c,float y)
    {
        // Connection probes can pause with the queue. Installation actions must still update.
        if(services!=null) NavigationInstall=MtrDependency.Inspect(services.Pi);
        var state=NavigationInstall;
        var mtr=services?.Nav;
        bool live=state.Current && mtr is { Enabled:true } && mtr.Version==state.Version?.ToString();
        string status=live ? mtr!.Status : state.Status;
        if(state.Version!=null) status+=" · "+state.Version;
        string? action=state.ActionLabel;
        const string name="MappingTheRealm";
        float w=action==null?0:Math.Min(c.Width-24,c.Measure(action,15)+26);
        bool stacked=action!=null && c.Measure(name,16,true)+w+40>c.Width;
        float h=stacked?122:89;
        c.Fill(0,y,c.Width,h,Panel,9);
        c.Text(name,12,y+19,16,c.Width-24-(stacked?0:w),Ink,true);
        if(action!=null && c.Button(state.ShowRepository?"mtr-copy":"mtr-settings",action,stacked?12:c.Width-w-12,y+(stacked?85:6),
            w,27,ObsidianIcon.None,Mint,action))
        {
            if(state.ShowRepository) MtrDependency.CopyRepository(services?.Pi);
            else MtrDependency.OpenSettings(services?.Pi);
        }
        c.Text(status,12,y+45,14,c.Width-24,state.Current?Mint:Silver);
        c.Text("Movement in the field and arena.",12,y+69,14,c.Width-24,Silver);
        y=Note(c,y+h+8,state.Guidance,Gold);
        if(live && mtr!=null)
        {
            y=Note(c,y,$"IPC {mtr.ApiVersion} · mesh {mtr.Progress:P0}");
            y=Note(c,y,mtr.Error,Gold);
        }
        return y;
    }

    private void PluginsPage(ObsidianCanvas c)
    {
        float y=Header(c,"Plugins","Connection tests read the installed version, loaded state and available IPC channels.");
        if (c.Button("probe","Test connections",0,y,205,32,ObsidianIcon.Pulse)) { probesAt=0; services?.Nav.Refresh(); }
        y+=41;
        y=Note(c,y,"Azure controls combat. Turn off other rotations, AI and automatic targeting. Use Lifestream for teleports. Questionable is optional for quests.");
        if (navigation!=null) y=Note(c,y,navigation.Status);
        if (running && manualPlan==null) y=Note(c,y,"Provider tests refresh when the queue is paused.",Gold);
        y=NavigationCard(c,y);
        foreach (var item in providers)
        {
            if (item.Name=="MappingTheRealm") continue;
            float h=91;
            c.Fill(0,y,c.Width,h,Panel,9);
            c.Text(item.Name,12,y+19,16,c.Width-168,Ink,true);
            if (c.Button("repo"+item.Name,"Copy link",c.Width-132,y+6,122,27,ObsidianIcon.Right,Mint,item.Url))
                ImGui.SetClipboardText(item.Url);
            string state=item.Enabled?"Enabled":item.Installed?"Disabled":"Missing";
            c.Text($"{state} · {item.Version} · {item.Ipc}",12,y+45,14,c.Width-24,item.Enabled?Mint:Silver);
            string desc=(item.Required?"Pathfinding · ":"Optional · ")+item.Purpose;
            c.Text(desc,12,y+69,14,c.Width-24,Silver);
            if (c.Measure(desc,14)>c.Width-24) c.Hit("desc"+item.Name,2,y+55,c.Width-4,30,desc);
            y+=h+8;
        }
        End(c,y);
    }

    private void PreferencesPage(ObsidianCanvas c)
    {
        float y=Header(c,"Settings","Preferences apply to the current character. Select a preferred source in the spellbook.");
        var p=character.Preferences;
        y=Section(c,y,"Acquisition preferences");
        bool solo=p.SoloOnly;
        y=Switch(c,y,"Solo Only Mode",ref solo);
        if (p.SoloOnly!=solo)
        {
            p.SoloOnly=solo;
            if (solo) p.AllowGroups=false;
        }
        y=Switch(c,y,"Use Solo Completion for Hub Start",ref p.HubStartsSolo);
        y=Note(c,y,"When off, Hub Start runs Complete Blue Mage. Resume always uses the saved queue.");
        y=Switch(c,y,"Prefer Open World",ref p.PreferOpenWorld);
        y=Switch(c,y,"Repeat Until Spell Learned",ref p.RepeatUntilLearned);
        y=Switch(c,y,"Restore Original Spell Set",ref p.RestoreOriginal);
        y=Switch(c,y,"Automatic Equipment Repair via Hub",ref p.AutomaticRepair);
        y=Note(c,y,"Enable auto-repair in Hub too. Azure releases movement and waits at the repair threshold.");
        y=Section(c,y,"Solo duties");
        int sync=(int)p.SyncMode;
        if (BookCombo(c,4,y,c.Width-8,"##solo-sync",
            ["Always prefer unsynced","Prefer synced when soloable","Automatically estimate fastest"],ref sync))
        { p.SyncMode=(DutySyncMode)sync; Changed(); }
        y+=42;
        y=Switch(c,y,"Automatic Dungeon Entry",ref p.AutomaticEntry);
        y=Switch(c,y,"Automatic Dungeon Exit",ref p.AutomaticExit);
        y=Switch(c,y,"Automatic Duty Retry",ref p.AutomaticRetry);
        y=Switch(c,y,"Automatic Death Recovery",ref p.DeathRecovery);
        y=Note(c,y,"A defeat during your own field lesson can return you to your home point. Azure waits when a raise is pending.");
        y=Switch(c,y,"Prefer Solo Content",ref p.PreferSolo);
        y=Switch(c,y,"Prefer Fastest Acquisition",ref p.PreferFastest);
        y=Switch(c,y,"Allow Dungeon Farming",ref p.AllowDungeons);
        y=Switch(c,y,"Use AutoDuty for supported solo dungeon routes",ref p.UseAutoDuty);
        y=Switch(c,y,"Repeat solo dungeons until learned or stopped",ref p.RepeatDungeonsUntilLearned);
        y=Switch(c,y,"Allow Trial Farming",ref p.AllowTrials);
        y=Switch(c,y,"Allow Raid Farming",ref p.AllowRaids);
        if (!p.SoloOnly) y=Switch(c,y,"Allow Group Content",ref p.AllowGroups);
        y=Switch(c,y,"Automatically Try Alternative Sources",ref p.TryAlternatives);
        y=Number(c,y,p.RepeatUntilLearned ? "Maximum route failures per source" : "Maximum Attempts Per Source",ref p.MaxAttempts,1,1000,1);
        y=Note(c,y,"Only verified solo routes can register. Level sync requires a supported duty, solo toolkit and appropriate gear. Group content provides guidance only.");
        y=Section(c,y,"Travel and readiness");
        y=TravelSettings(c,y);
        y=Switch(c,y,"Return to Ul'dah for guided stages",ref character.ReturnToCity);
        y=Number(c,y,"Gil limit per teleport",ref character.MaxGil,0,5000,100);
        y=Number(c,y,"Pause at equipment condition (%)",ref character.RepairAt,1,50,1);
        y=Switch(c,y,"Automatic Spell Preparation",ref character.AutoEquip);
        bool before=character.PrepareStages && character.AutomateStages;
        y=Switch(c,y,"Prepare Masked Carnivale stages",ref character.PrepareStages);
        y=Switch(c,y,"Automate all 32 stages, including entry and combat",ref character.AutomateStages);
        if (before!=(character.PrepareStages && character.AutomateStages))
        {
            StageSettingsChanged();
            if (running && challenge?.Mode==LoadoutMode.Carnivale) EndRun("Stage settings changed. Resume to apply them.",false);
        }
        y=Note(c,y,"Carnivale runs use the teleport and gil settings above. Both switches must be on. Start from Masked Carnivale or Complete Blue Mage. Weekly and achievement runs remain guided.");
        y=Switch(c,y,"Wait for Sentinel Scheduler reservations",ref character.RespectScheduler);
        y=Switch(c,y,"Run job quests with Questionable and switch to Blue Mage",ref character.UseQuests);
        y=Note(c,y,"Quest runs may equip a saved Blue Mage gearset. The starter quest can open the job coffer, equip its gear and create a Blue Mage set.");
        y=Switch(c,y,"Show the floating tracker during runs",ref character.Tracker);
        End(c,y);
    }

    private float TravelSettings(ObsidianCanvas c,float y)
    {
        y=Switch(c,y,"Allow Lifestream teleports",ref character.Teleport);
        if (character.Teleport)
            y=Switch(c,y,$"Allow spending up to {character.MaxGil} gil per teleport",ref character.AllowFares);
        bool previous=character.ShareProgress;
        y=Switch(c,y,"Share progress locally for Goals and Reset",ref character.ShareProgress);
        if (previous!=character.ShareProgress)
        {
            snapshot="{}";
            scanAt=0;
        }
        return y;
    }

    internal void Extra()
    {
        if (!running || character.Queue is not {} q || !character.Tracker && !settings.Minimized) return;
        var scale=Math.Clamp(ImGui.GetIO().FontGlobalScale,.8f,3f);
        ImGui.SetNextWindowSize(new Vector2(435,160)*scale);
        ImGui.SetNextWindowBgAlpha(Math.Clamp(settings.Opacity,.4f,1f));
        ImGui.PushStyleColor(ImGuiCol.WindowBg,Color(0x101414));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding,12*scale);
        try
        {
            bool visible=ImGui.Begin("##AzureTracker",ImGuiWindowFlags.NoTitleBar|ImGuiWindowFlags.NoResize|
                ImGuiWindowFlags.NoScrollbar|ImGuiWindowFlags.NoFocusOnAppearing);
            try
            {
                if (!visible) return;
                var c=new ObsidianCanvas(ImGui.GetWindowPos(),scale,435,160);
                c.Text(Current,12,18,16,407,Mint,true);
                c.Text(status,12,44,14,409,Ink);
                c.Hit("activity",6,31,418,25,status);
                c.Text($"{q.Mode} · {q.Completed} verified · {TimeLabel(q.Seconds)}",12,68,14,409,Silver);
                c.Meter(12,92,408,QueueFraction(q),Mint);
                if (c.Button("open","Queue",12,112,130,32,ObsidianIcon.List)) { Go(8); Reveal?.Invoke(); }
                if (c.Button("pause","Pause",152,112,130,32,ObsidianIcon.Pause)) Command("pause");
                if (c.Button("stop","Stop",292,112,130,32,ObsidianIcon.Stop,Danger)) Command("stop");
            }
            finally { ImGui.End(); }
        }
        finally { ImGui.PopStyleVar(); ImGui.PopStyleColor(); }
    }
}
