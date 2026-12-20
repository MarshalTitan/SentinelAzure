using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelAzure;

internal sealed partial class Feature
{
    private int stageFocus, tuningStage, tuningOffset, achievementOffset, logOffset;
    private string tuningSearch="", achievementSearch="", logSearch="";
    private bool incompleteOnly=true;
    private uint achievementFocus;
    private bool MayPrepare => fresh && progress.Valid && !running;
    private Progress? stageScan;
    private readonly Dictionary<(LoadoutMode,int),(SpellSet Set,string Warning)> stageSets=[];

    private (SpellSet Set,string Warning) StageSet(LoadoutMode mode,int n)
    {
        // The reader replaces Progress on each scan. Avoid rebuilding all
        // three 24-slot weekly sets for every frame between scans.
        if (stageScan!=progress)
        {
            stageScan=progress;
            stageSets.Clear();
        }
        if (!stageSets.TryGetValue((mode,n),out var entry))
            stageSets[(mode,n)]=entry=(Set(mode,n),Restrictions.For(progress,mode,n).Warning);
        return entry;
    }

    private void StageSettingsChanged()
    {
        stageSets.Clear();
        Changed();
    }

    // Keep actions inert while data belongs to a previous scan or a queue is
    // running. Reading guides and changing the visible page stays available.
    private static bool ChallengeButton(ObsidianCanvas c,string id,string label,float x,float y,
        float width,bool enabled=true,uint color=Ink,string? hint=null)
    {
        if (enabled) return c.Button("azc-"+id,label,x,y,width,33,color:color,hint:hint);
        c.Fill(x,y,width,33,Panel,8);
        c.Text(label,x+4,y+16,16,width-8,Muted,align:.5f);
        return false;
    }

    private static float ChallengeFilter(ObsidianCanvas c,float y,string id,string hint,
        ref string search,ref int offset,int total,int pageSize)
    {
        float width=c.Width-196;
        c.Cursor(8,y+2);
        ImGui.SetNextItemWidth(width*c.Scale);
        if (ImGui.InputTextWithHint("##azc-"+id,hint,ref search,128)) offset=0;
        offset=Math.Clamp(offset,0,Math.Max(0,(total-1)/pageSize*pageSize));
        if (ChallengeButton(c,id+"-back","Prev",width+16,y,52,offset>0)) offset-=pageSize;
        c.Text($"{(total==0?0:offset/pageSize+1)}/{(total+pageSize-1)/pageSize}",width+68,y+16,15,68,Silver,align:.5f);
        if (ChallengeButton(c,id+"-next","Next",width+136,y,52,offset+pageSize<total)) offset+=pageSize;
        return y+42;
    }

    private static bool ChallengeMatch(string search,string name,long id) =>
        string.IsNullOrWhiteSpace(search) || name.Contains(search.Trim(),StringComparison.OrdinalIgnoreCase) ||
        id.ToString().StartsWith(search.Trim().TrimStart('#'),StringComparison.Ordinal);

    private void StagesPage(ObsidianCanvas c)
    {
        float y=Header(c,"Masked Carnivale","Stage automation, spell sets and act guides");
        var ids=progress.Stages.Count==0 ? AzureStages.All.Select(s=>s.Number).ToArray()
            : progress.Stages.Select(s=>(int)s.Id).Distinct().Order().ToArray();
        int[] missing=progress.Stages.Where(s=>s.Done==false).Select(s=>(int)s.Id).ToArray();
        int[] selected=missing.Where(character.Stages.Contains).ToArray();
        if (!ids.Contains(stageFocus))
            stageFocus=selected.FirstOrDefault(missing.FirstOrDefault(ids.FirstOrDefault()));
        bool live=progress.StagesAvailable && progress.Valid;
        y=Line(c,y,"Stages cleared",live?$"{progress.Cleared.Count} / {ids.Length}":"Waiting for data",live?Mint:Gold);
        c.Meter(8,y+6,c.Width-16,live?(float)progress.Cleared.Count/Math.Max(1,ids.Length):0,Mint);
        bool auto=character.PrepareStages && character.AutomateStages;
        y=Note(c,y+20,auto
            ? "All 32 stages · Azure prepares a set, travels, registers and fights. Missing spells defer a stage. Ready stages run first, then Azure looks for available spell sources."
            : "Guided preparation. Enable stage preparation and automation in Settings for automatic entry and combat.");
        float w=(c.Width-32)/3;
        if (ChallengeButton(c,"all","Queue uncleared",8,y,w,MayPrepare && missing.Length>0,Mint))
            Start(RunMode.Stages,missing);
        if (ChallengeButton(c,"selected",$"Queue selected ({selected.Length})",16+w,y,w,MayPrepare && selected.Length>0))
            Start(RunMode.Stages,selected);
        if (ChallengeButton(c,"clear","Clear selection",24+2*w,y,w,MayPrepare && character.Stages.Count>0))
        {
            character.Stages.Clear();
            Changed();
        }
        y=Note(c,y+43,"Select a stage to see its strategy. Green indicates a clear. A plus marks a saved selection.");
        const int columns=8;
        float cell=(c.Width-16+6)/columns;
        for (int i=0;i<ids.Length;i++)
        {
            int n=ids[i];
            float left=8+i%columns*cell, top=y+i/columns*39;
            bool marked=character.Stages.Contains(n);
            var row=progress.Stages.Find(o=>o.Id==n);
            string name=row?.Name??AzureStages.Find(n)?.Name??$"Stage {n}";
            uint color=progress.Cleared.Contains(n)?Mint:marked?Blue:live && !progress.UnlockedStages.Contains(n)?Muted:Ink;
            if (ChallengeButton(c,"stage-"+n,marked?$"+ {n}":n.ToString(),left,top,cell-6,true,color,name))
                stageFocus=n;
            if (n==stageFocus) c.Line(left+10,top+30,left+cell-16,top+30,Blue,3);
        }
        y+=((ids.Length+columns-1)/columns)*39+5;
        bool saved=character.Stages.Contains(stageFocus);
        bool pending=missing.Contains(stageFocus);
        if (ChallengeButton(c,"mark",saved?"Remove selection":"Add to selection",8,y,(c.Width-24)/2,
            MayPrepare && (saved||pending),saved?Blue:Ink))
        {
            if (!character.Stages.Add(stageFocus)) character.Stages.Remove(stageFocus);
            Changed();
        }
        string action=auto ? $"Run from stage {stageFocus}" : $"Prep stage {stageFocus}";
        if (ChallengeButton(c,"prep",action,(c.Width+8)/2,y,(c.Width-24)/2,MayPrepare && pending,Mint))
            Start(RunMode.Stages,auto?missing:[stageFocus],stageFocus);
        y=StageDetail(c,y+42,stageFocus,LoadoutMode.Carnivale);
        if (auto && live && missing.Length!=0)
        {
            var plan=StageRoute.Evaluate(progress,missing,n=>StageSet(LoadoutMode.Carnivale,n).Set);
            y=Section(c,y,plan.Next>0?$"Next ready stage · {plan.Next}":"Deferred stages");
            if (plan.Notes.Count==0) y=Note(c,y,"All remaining stages have usable sets.");
            foreach (var (n,reason) in plan.Notes)
                y=Note(c,y,$"Stage {n} · {reason}",Gold);
        }
        End(c,y);
    }

    private float StageDetail(ObsidianCanvas c,float y,int n,LoadoutMode mode)
    {
        var row=progress.Stages.Find(o=>o.Id==n);
        var guide=AzureStages.Find(n);
        string state=row==null?"Guide":row.Done==true?"Cleared":progress.UnlockedStages.Contains(n)?"Unlocked":"Locked";
        y=Line(c,y,$"#{n}  {row?.Name??guide?.Name}",state,state=="Locked"?Gold:Mint);
        if (row!=null && !progress.UnlockedStages.Contains(n) && row.Done!=true)
            y=Note(c,y,"Review Blue Mage job quests and stage access at the Celestium before entering.",Gold);
        if (guide==null)
            return Note(c,y,row?.Hint??"No reviewed strategy for this stage.",Gold);

        string prefix=$"{mode}-{n}";
        var (set,warning)=StageSet(mode,n);
        if (!string.IsNullOrWhiteSpace(warning)) y=Note(c,y,warning,Gold);
        if (AutomaticStage(n,mode))
        {
            guide=Tactics.Plan(guide,progress);
            y=Note(c,y,$"Automatic · {guide.Acts.Length} act(s). An in-progress stage uses your equipped spells.");
        }
        if (guide.Required.Length>0)
        {
            string Group(int[] g) => string.Join(" or ",g.Select(i=>progress.Names.GetValueOrDefault(i,$"#{i}")));
            y=Note(c,y,"Route needs "+string.Join(" · ",guide.Required.Select(Group))+".");
        }
        var recommended=guide.Recommended.Intersect(set.Numbers).ToArray();
        if (recommended.Length>0) y=Note(c,y,"Recommended · "+SpellNames(recommended),Muted);
        if (set.Missing.Length>0) y=Note(c,y,"Missing · "+SpellNames(set.Missing),Gold);
        else if (!set.Ready) y=Note(c,y,set.Reason,Gold);
        if (set.Numbers.Length>0) y=Note(c,y,$"Proposed set ({set.Numbers.Length}/24) · "+SpellNames(set.Numbers));
        bool expanded=tuningStage==n;
        float width=(c.Width-24)/2;
        if (ChallengeButton(c,prefix+"-equip","Equip set",8,y,width,MayPrepare && progress.OnBlue && set.Ready,Mint))
            Equip(mode,n);
        if (ChallengeButton(c,prefix+"-edit",expanded?"Close settings":"Stage settings",16+width,y,width))
        {
            tuningStage=expanded?0:n;
            tuningSearch="";
            tuningOffset=0;
        }
        y+=42;
        if (tuningStage==n) y=StageSettings(c,y,n);
        y=Note(c,y,guide.Warning,Gold);
        var hints=row?.Hint.Split('\n')??[];
        for (int act=0;act<guide.Acts.Length;act++)
        {
            y=Note(c,y,$"Act {act+1} · {guide.Acts[act]}",Ink);
            if (act<hints.Length) y=Note(c,y,hints[act],Muted);
        }
        return y+12;
    }

    private void StageSpellChoice(int n,int number,bool include)
    {
        void Change(Dictionary<int,int[]> table,bool add)
        {
            var list=table.GetValueOrDefault(n,[]).Where(i=>i!=number).ToList();
            if (add) list.Add(number);
            if (list.Count==0) table.Remove(n);
            else table[n]=list.ToArray();
        }
        Change(character.Include,include && !character.Include.GetValueOrDefault(n,[]).Contains(number));
        Change(character.Exclude,!include && !character.Exclude.GetValueOrDefault(n,[]).Contains(number));
        StageSettingsChanged();
    }

    private float StageSettings(ObsidianCanvas c,float y,int n)
    {
        string key=$"config-{n}-";
        int rank=character.Rank.GetValueOrDefault(n,5);
        y=Note(c,y,"These choices apply to this character's stage, weekly and achievement sets. Select an active option again to clear it.");
        y=Line(c,y,"Maximum spell rank",rank.ToString());
        float width=(c.Width-16+6)/6;
        for (int r=1;r<=5;r++)
            if (ChallengeButton(c,key+"rank"+r,r.ToString(),8+width*(r-1),y,width-6,MayPrepare,r==rank?Mint:Ink))
            {
                character.Rank[n]=r;
                StageSettingsChanged();
            }
        if (ChallengeButton(c,key+"reset","Reset",8+width*5,y,width-6,MayPrepare,Gold))
        {
            character.Rank.Remove(n);
            character.Include.Remove(n);
            character.Exclude.Remove(n);
            StageSettingsChanged();
        }
        y+=42;
        var keep=character.Include.GetValueOrDefault(n,[]);
        var omit=character.Exclude.GetValueOrDefault(n,[]);
        if (keep.Length>0) y=Note(c,y,"Include · "+SpellNames(keep),Mint);
        if (omit.Length>0) y=Note(c,y,"Exclude · "+SpellNames(omit),Gold);
        var spells=progress.LiveSpells.Where(s=>ChallengeMatch(tuningSearch,s.Name,s.Number)).OrderBy(s=>s.Number).ToArray();
        y=ChallengeFilter(c,y,key+"filter","Spell name or number",ref tuningSearch,ref tuningOffset,spells.Length,6);
        foreach (var spell in spells.Skip(tuningOffset).Take(6))
        {
            int i=spell.Number;
            c.Text($"#{i}  {spell.Name}",8,y+16,16,c.Width-220,progress.Learned.Contains(i)?Ink:Muted);
            if (ChallengeButton(c,key+"add"+i,"Include",c.Width-202,y,94,MayPrepare,keep.Contains(i)?Mint:Ink))
                StageSpellChoice(n,i,true);
            if (ChallengeButton(c,key+"omit"+i,"Exclude",c.Width-102,y,94,MayPrepare,omit.Contains(i)?Gold:Ink))
                StageSpellChoice(n,i,false);
            y+=39;
        }
        if (spells.Length==0) y=Note(c,y,"No matching spells.");
        return y+6;
    }

    private void WeeklyPage(ObsidianCanvas c)
    {
        float y=Header(c,"Weekly Challenges","Novice, Moderate and Advanced");
        y=Note(c,y,"Open the Masked Carnivale briefing for three seconds to refresh this week's challenges. Reopen it after a run to confirm reward credit.");
        int[] pending=progress.Weekly.Where(o=>o.Done==false).Select(o=>(int)o.Id).ToArray();
        if (progress.Weekly.Count==0)
        {
            End(c,Note(c,y,"Waiting for this character's briefing.",Gold));
            return;
        }
        y=Line(c,y,"Verified challenges",$"{progress.Weekly.Count(o=>o.Done==true)} / 3",Mint);
        if (ChallengeButton(c,"weekly","Prepare all remaining challenges",8,y,c.Width-16,MayPrepare && pending.Length>0,Mint))
            Start(RunMode.Weekly,pending);
        y=Note(c,y+44,"Azure prepares the spell requirements. Check each bonus before you enter and perform the fight manually.");
        if (scheduleAt>0)
        {
            if (c.Button("cancel-week","Cancel preparation in "+TimeLabel(Math.Max(0,(scheduleAt-Environment.TickCount64)/1000)),8,y,c.Width-16,32))
                scheduleAt=0;
            y+=40;
        }
        else if (pending.Length>0 && MayPrepare && character.Queue==null)
        {
            y=Number(c,y,"Start after this many minutes",ref delay,5,240,5);
            if (c.Button("schedule-week","Schedule weekly preparation this session",8,y,c.Width-16,32,ObsidianIcon.Clock))
            {
                scheduledWeek=GameReader.Reset(DateTime.UtcNow);
                scheduleAt=Environment.TickCount64+delay*60000;
                Record($"Weekly preparation scheduled in {delay} minutes.");
            }
            y=Note(c,y+42,"Runs once on this character. Skips busy periods and Sentinel Scheduler reservations.");
        }
        foreach (var item in progress.Weekly)
        {
            bool done=item.Done==true;
            int n=(int)item.Id;
            y=Line(c,y,item.Name,done?"Complete":"Pending",done?Mint:Ink);
            foreach (string condition in item.Hint.Split('\n',StringSplitOptions.RemoveEmptyEntries))
                y=Note(c,y,condition,done?Muted:Gold);
            if (done) continue;
            if (ChallengeButton(c,"week-"+n,$"Prepare challenge {n}",8,y,c.Width-16,MayPrepare && item.Done==false,Mint))
                Start(RunMode.Weekly,[n]);
            y=StageDetail(c,y+44,n,LoadoutMode.Weekly);
        }
        End(c,y);
    }

    private void AchievementsPage(ObsidianCanvas c)
    {
        float y=Header(c,"Achievements","Track requirements and prepare stage feats");
        var items=progress.Achievements;
        var targets=items.Where(o=>o.Done==false).Select(o=>(int)o.Id).ToArray();
        y=Line(c,y,"Confirmed achievements",$"{items.Count(o=>o.Done==true)} / {items.Count}",Mint);
        if (items.Count==0 || items.Any(o=>o.Done==null))
            y=Note(c,y,"Open your Achievements window to verify progress. Unknown objectives stay unconfirmed.",Gold);
        y=Note(c,y,"The queue tracks incomplete goals. Azure can prepare sets for stage feats. Perform the listed conditions in game to earn credit.");
        float width=(c.Width-24)/2;
        if (ChallengeButton(c,"ach-all","Track all incomplete",8,y,width,MayPrepare && targets.Length>0,Mint))
            Start(RunMode.Achievements,targets);
        if (ChallengeButton(c,"ach-show",incompleteOnly?"Show completed":"Hide completed",16+width,y,width))
        {
            incompleteOnly=!incompleteOnly;
            achievementOffset=0;
        }
        var rows=items.Where(o=>(!incompleteOnly || o.Done!=true) &&
            ChallengeMatch(achievementSearch,o.Name+" "+o.Hint,o.Id)).ToArray();
        y=ChallengeFilter(c,y+44,"ach-find","Achievement or requirement",ref achievementSearch,ref achievementOffset,rows.Length,6);
        if (rows.Length==0) y=Note(c,y,"No matching achievements.");
        foreach (var goal in rows.Skip(achievementOffset).Take(6))
        {
            y=Line(c,y,goal.Name,goal.Done switch {true=>"Complete",false=>"Incomplete",_=>"Unknown"},goal.Done==true?Mint:Ink);
            y=Note(c,y,goal.Hint);
            int n=AzureStages.Achievement(goal.Id);
            if (n!=0) y=Note(c,y,$"Stage {n} · {AzureStages.AchievementGoal(n)}",Gold);
            if (ChallengeButton(c,"track-"+goal.Id,"Track goal",8,y,n==0?c.Width-16:width,MayPrepare && goal.Done==false,Mint))
                Start(RunMode.Achievements,[(int)goal.Id]);
            if (n!=0 && ChallengeButton(c,"ach-detail-"+goal.Id,achievementFocus==goal.Id?"Close stage":$"Stage {n} set",16+width,y,width))
                achievementFocus=achievementFocus==goal.Id?0:goal.Id;
            y+=43;
            if (n!=0 && achievementFocus==goal.Id) y=StageDetail(c,y,n,LoadoutMode.Achievement);
        }
        End(c,y);
    }

    private void LogPage(ObsidianCanvas c)
    {
        float y=Header(c,"Blue Mage Log","Duty access and party requirements");
        y=Note(c,y,"Unlock the Log with Blue Scream of Death at level 60 after learning Frog Legs. Use the in-game Log to form a full Blue Mage party and enter the duty.");
        y=Note(c,y,"Party formation, duty entry and combat are manual. A normal duty clear alone cannot verify Blue Mage Log credit.",Gold);
        var rows=progress.Log.Where(o=>ChallengeMatch(logSearch,o.Name,o.Id)).ToArray();
        y=Line(c,y,"Matching duties",$"{rows.Length} / {progress.Log.Count}");
        y=ChallengeFilter(c,y,"log-find","Duty name or ID",ref logSearch,ref logOffset,rows.Length,10);
        if (rows.Length==0) y=Note(c,y,progress.Log.Count==0?"Waiting for duty information.":"No matching duties.");
        foreach (var duty in rows.Skip(logOffset).Take(10))
        {
            int level=progress.DutyLevels.GetValueOrDefault(duty.Id);
            int item=progress.DutyItems.GetValueOrDefault(duty.Id);
            string bounds=(level>0?$" · Lv {level}":"")+(item>0?$" · iLv {item}":"");
            y=Line(c,y,duty.Name,duty.Done switch { true=>"Complete",false=>"Incomplete",_=>"Check Log" },duty.Done==true?Mint:Silver);
            y=Note(c,y,duty.Hint+bounds);
        }
        End(c,y);
    }
}
