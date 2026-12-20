using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using Lumina.Text.ReadOnly;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using InstanceContent = Lumina.Excel.Sheets.InstanceContent;
using QueueState = FFXIVClientStructs.FFXIV.Client.Enums.ContentsFinderQueueState;

namespace SentinelAzure;

// All interaction goes through the attendant's own menus. Carnivale entries
// are not regular Duty Finder registrations. Never cancel a queue on reset.
internal sealed unsafe class CarnivaleEntry(Services services)
{
    private enum Step { Idle, Attendant, Menu, Scroll, Select, Activate, Register, Commence }
    private sealed record Route(int Stage,int Index,uint Duty,string Title,string Enter,string Challenge);
    private Route? route;
    private Step step;
    private string waiting="";
    private long changed;
    private ulong owner;
    internal bool Pending => route!=null;
    internal void Reset() { route=null; step=Step.Idle; owner=0; changed=0; waiting=""; }

    internal static bool IsAttendant(uint id) => id is 1026926 or 1028432;
    internal static bool MatchPop(bool registered,uint expected,ContentsType kind,uint actual,uint job) =>
        registered && expected!=0 && kind==ContentsType.Regular && actual==expected && job is 0 or 36;

    // The list may prefix the localized title with a stage number. Never
    // accept a partial title, a different number, or an empty label.
    internal static bool MatchTitle(string label,int stage,string title)
    {
        string Clean(string text) => string.Concat(text.Where(char.IsLetterOrDigit));
        string actual=Clean(label), expected=Clean(title);
        if (stage<1 || expected.Length==0 || !actual.EndsWith(expected,StringComparison.OrdinalIgnoreCase)) return false;
        var prefix=actual[..^expected.Length];
        if (prefix.Length==0) return true;
        return int.TryParse(string.Concat(prefix.Where(char.IsAsciiDigit)),out int number) && number==stage;
    }

    private Route? Resolve(int stage)
    {
        if (stage is <1 or >32) return null;
        var data=services.Data;
        var row=data.GetExcelSheet<AOZContent>().GetRow((uint)stage);
        var nest=data.GetSubrowExcelSheet<CustomTalkNestHandlers>().GetRow(720896);
        var attendant=data.GetExcelSheet<CustomTalk>().GetRow(721454);
        int index=row.Order-1;
        if (attendant.SpecialLinks.RowId!=720896 || index<0 || index>=nest.Count ||
            row.ContentEntry.RowId==0 || nest[index].NestHandler.RowId!=row.ContentEntry.RowId) return null;
        uint instance=35000+row.RowId;
        var duty=data.GetExcelSheet<ContentFinderCondition>().Single(c=>c.ContentLinkType==1 &&
            c.ContentType.RowId==27 && c.TerritoryType.RowId==796 && c.Content.RowId==instance);
        if (!services.Unlock.IsInstanceContentUnlocked(data.GetExcelSheet<InstanceContent>().GetRow(instance)) ||
            services.Player.GetClassJobLevel(data.GetExcelSheet<ClassJob>().GetRow(36))<duty.ClassJobLevelRequired)
            return null;
        string option=data.GetExcelSheet<RawRow>(null,"custom/005/CtsEtcAozEntrance_00558")
            .GetRow(2).ReadStringColumn(1).ExtractText();
        string challenge=data.GetExcelSheet<Addon>().GetRow(12446).Text.ExtractText();
        string title=duty.Name.ExtractText();
        return new[]{option,challenge,title}.Any(string.IsNullOrWhiteSpace) ? null :
            new(stage,index,duty.RowId,title,option,challenge);
    }

    private static HuntResult Wait(string message) => new(Activity.Running,message);
    private HuntResult Pause(string message) { Reset(); return new(Activity.Paused,message); }
    private void Advance(Step next,long now) { step=next; changed=now; }
    private static string Text(AtkTextNode* node) =>
        node==null ? "" : new ReadOnlySeStringSpan(node->NodeText.AsSpan()).ExtractText().Trim();

    private static bool Clickable(AtkComponentButton* button) =>
        button!=null && button->IsEnabled && button->OwnerNode!=null && button->OwnerNode->IsVisible() &&
        button->OwnerNode->IsEventRegistered(AtkEventType.ButtonClick);
    private static void Press(AtkComponentButton* button)
    {
        AtkEventDispatcher.Event click=default;
        click.State.EventType=AtkEventType.ButtonClick;
        button->OwnerNode->DispatchEvent(&click);
    }

    // A returning character can still have the briefing open. Close only
    // the verified, idle briefing when the next loadout needs slot changes.
    internal static bool CloseBriefing(Services s)
    {
        if (!s.Framework.IsInFrameworkUpdateThread || s.Client.TerritoryType!=131 ||
            s.Player.ClassJob.RowId!=36 || s.Client.IsPvP || s.Gui.GameUiHidden ||
            s.Condition.Any(InCombat,BoundByDuty,BoundByDuty56,BoundByDuty95,BetweenAreas,BetweenAreas51,LoggingOut) ||
            s.Gui.GetAddonByName("ContentsFinderConfirm").IsVisible ||
            s.Gui.GetAddonByName("SelectYesno").IsVisible || s.Gui.GetAddonByName("SelectOk").IsVisible) return false;
        var finder=ContentsFinder.Instance();
        var queue=finder==null?null:finder->GetQueueInfo();
        var agent=AgentAozContentBriefing.Instance();
        var window=s.Gui.GetAddonByName<AtkUnitBase>("AOZContentBriefing");
        if (queue==null || queue->QueueState!=QueueState.None || agent==null || !agent->IsAgentActive() ||
            agent->AozContentData==null || window==null || !window->IsVisible || !window->IsReady ||
            window->ShouldIgnoreInputs() || agent->GetAddonId()!=window->Id) return false;
        window->Close(false);
        return true;
    }

    internal HuntResult Tick(int stage,long now)
    {
        var s=services;
        if (!s.Framework.IsInFrameworkUpdateThread || !s.Client.IsLoggedIn || !s.Player.IsLoaded ||
            s.Player.ContentId==0 || s.Player.ClassJob.RowId!=36 || s.Client.IsPvP ||
            s.Objects.LocalPlayer is not {IsDead:false} player || s.Party.Length>1)
            return Pause("Return to Blue Mage, alive and solo, to enter the Celestium.");
        if (route!=null && (route.Stage!=stage || owner!=s.Player.ContentId))
            return Pause("The character or stage changed. Check the registration.");
        if (s.Condition.Any(BetweenAreas,BetweenAreas51) || s.Client.TerritoryType==796)
            return Wait("Waiting for the arena to load.");
        if (s.Condition.Any(InCombat,BoundByDuty,BoundByDuty56,BoundByDuty95,InFlight,Mounted,
            WatchingCutscene,OccupiedInCutSceneEvent,LoggingOut,TradeOpen,Casting) || s.Gui.GameUiHidden)
            return Pause("Finish other activity and dismount before entering the Celestium.");
        if (s.Gui.GetAddonByName("SelectYesno").IsVisible || s.Gui.GetAddonByName("SelectOk").IsVisible)
            return Pause("Review the open confirmation before resuming.");
        var finder=ContentsFinder.Instance();
        var queue=finder==null ? null : finder->GetQueueInfo();
        if (queue==null) return Pause("Duty registration is unavailable.");
        if (route!=null && step is Step.Register or Step.Commence) return Confirm(route,queue,now);
        if (queue->QueueState!=QueueState.None || s.Gui.GetAddonByName("ContentsFinderConfirm").IsVisible)
            return Pause("An existing duty queue or invitation is open. Azure left it unchanged.");
        if (route==null)
        {
            var npc=s.Client.TerritoryType==131 ? s.Objects.FirstOrDefault(o=>
                o.ObjectKind==ObjectKind.EventNpc && o.IsTargetable && IsAttendant(o.BaseId) &&
                Vector3.Distance(o.Position,player.Position)<=3f) : null;
            if (npc==null) return new(Activity.Unavailable,"Move next to the Celestium attendant.");
            try { route=Resolve(stage); }
            catch (Exception e) { s.Log.Debug(e,"Azure could not verify the Celestium route."); }
            if (route==null) return Pause($"Check the unlock, level and registration data for stage {stage}.");
            owner=s.Player.ContentId;
            Advance(Step.Attendant,now);
            if (!s.Gui.GetAddonByName("AOZContentBriefing").IsVisible)
            {
                var targets=TargetSystem.Instance();
                if (targets==null || npc.Address==0 || s.Condition.Any(Occupied,OccupiedInEvent,OccupiedInQuestEvent) ||
                    s.Gui.GetAddonByName("SelectString").IsVisible || s.Gui.GetAddonByName("Talk").IsVisible)
                    return Pause("Close other interactions before speaking to the Celestium attendant.");
                targets->InteractWithObject((GameObject*)npc.Address);
                return Wait($"Speaking to the Celestium attendant for stage {stage}.");
            }
        }
        if (s.Client.TerritoryType!=131) return Pause("Left the Celestium during registration.");
        if (now-changed>12000) return Pause($"Stage {stage} entry timed out at {step}. {waiting} Check the briefing and resume.");
        if (now-changed<350) return Wait("Waiting for the Celestium menu.");
        var result=step==Step.Attendant && s.Gui.GetAddonByName("SelectString").IsVisible
            ? ChooseMenu(route,now) : Challenge(route,now);
        waiting=result.Message;
        return result;
    }

    private HuntResult ChooseMenu(Route target,long now)
    {
        var dialog=services.Gui.GetAddonByName<AddonSelectString>("SelectString");
        if (dialog==null || !dialog->IsReady || !dialog->IsVisible) return Wait("Loading the attendant menu.");
        var menu=dialog->PopupMenu;
        var list=menu.List;
        if (menu.EntryCount is <1 or >8 || menu.EntryNames==null || list==null ||
            list->GetItemCount()!=menu.EntryCount) return Wait("Loading the attendant choices.");
        int choice=-1;
        for (int i=0;i<menu.EntryCount;i++)
        {
            if (!menu.EntryNames[i].HasValue ||
                new ReadOnlySeStringSpan(menu.EntryNames[i].AsSpan()).ExtractText().Trim()!=target.Enter.Trim()) continue;
            if (choice>=0) return Pause("The attendant menu contains duplicate entry options.");
            choice=i;
        }
        if (choice<0 || list->GetItemDisabledState(choice)) return Pause("The Carnivale entry option is unavailable.");
        Advance(Step.Menu,now);
        list->DispatchItemEvent(choice,AtkEventType.ListItemClick);
        return Wait("Opening the Masked Carnivale briefing.");
    }

    private HuntResult Challenge(Route target,long now)
    {
        var agent=AgentAozContentBriefing.Instance();
        var window=services.Gui.GetAddonByName<AtkUnitBase>("AOZContentBriefing");
        if (agent==null || !agent->IsAgentActive() || agent->AozContentData==null || window==null ||
            !window->IsVisible || !window->IsReady || agent->GetAddonId()!=window->Id)
            return Wait("Waiting for the Carnivale briefing.");
        // ui/uld/aozbriefing.uld identifies the stage list (3), row text (6),
        // selected title (30), and Challenge button (27, Addon text 12446).
        var list=window->GetComponentListById(3);
        int index=target.Index;
        if (list==null || list->GetItemCount()<=index || list->ItemRendererList==null)
            return Wait($"Loading stage {target.Stage}.");
        if (!list->IsItemVisible(index,false))
        {
            if (step is not (Step.Scroll or Step.Select or Step.Activate))
            {
                Advance(Step.Scroll,now);
                list->CenterScrollOnItem((short)index);
            }
            return Wait($"Locating stage {target.Stage}.");
        }
        var renderer=list->GetItemRenderer(index);
        if (renderer==null) return Wait("Loading the stage title.");
        var title=Text(renderer->GetTextNodeById(6));
        if (!MatchTitle(title,target.Stage,target.Title)) return Wait($"Checking stage {target.Stage} in the list.");
        if (list->GetItemDisabledState(index)) return Pause($"Stage {target.Stage} is disabled in the briefing.");
        if (list->SelectedItemIndex!=index)
        {
            if (step is not (Step.Select or Step.Activate))
            {
                Advance(Step.Select,now);
                list->SelectItem(index,true);
            }
            return Wait($"Selecting stage {target.Stage}.");
        }
        if (!MatchTitle(Text(window->GetTextNodeById(30)),target.Stage,target.Title))
        {
            // Some lists update the highlight before the row click loads its detail.
            // Dispatch once on the verified row, then re-read the title next frame.
            if (step!=Step.Activate && now-changed>700)
            {
                Advance(Step.Activate,now);
                list->DispatchItemEvent(index,AtkEventType.ListItemClick);
            }
            return Wait($"Checking the selected stage {target.Stage}.");
        }
        var button=window->GetComponentButtonById(27);
        if (!Clickable(button) || Text(button->ButtonTextNode)!=target.Challenge.Trim())
            return Wait("Waiting for the verified Challenge button.");
        Advance(Step.Register,now);
        Press(button);
        return Wait($"Registering for stage {target.Stage}.");
    }

    private HuntResult Confirm(Route target,ContentsFinderQueueInfo* queue,long now)
    {
        if (now-changed>60000) return Pause("Registration timed out. Check the duty queue before resuming.");
        if (step==Step.Commence || queue->QueueState is QueueState.Accepted or QueueState.InContent)
            return Wait($"Entering stage {target.Stage}.");
        if (queue->QueueState==QueueState.Ready)
        {
            var pop=queue->PoppedQueueEntry;
            if (!MatchPop(step==Step.Register,target.Duty,pop.ContentType,pop.Id,queue->QueuedClassJobId))
                return Pause("Duty invitation does not match the requested stage. Left it untouched.");
            var confirm=services.Gui.GetAddonByName<AddonContentsFinderConfirm>("ContentsFinderConfirm");
            if (confirm==null || !confirm->IsVisible || !confirm->IsReady || !Clickable(confirm->CommenceButton))
                return Wait("Waiting for the matching duty invitation.");
            Advance(Step.Commence,now);
            Press(confirm->CommenceButton);
            return Wait($"Accepted the invitation for stage {target.Stage}.");
        }
        if (queue->QueueState is QueueState.Pending or QueueState.Queued)
        {
            foreach (var duty in queue->QueuedEntries)
                if (duty.Id!=0 && (duty.ContentType!=ContentsType.Regular || duty.Id!=target.Duty))
                    return Pause("A different duty is queued. Azure left it unchanged.");
        }
        else if (now-changed>12000) return Pause("Challenge was not confirmed. Check the briefing before retrying.");
        return Wait($"Waiting for the stage {target.Stage} invitation.");
    }
}
