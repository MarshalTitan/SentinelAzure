using Dalamud.Game.DutyState;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using Lumina.Text.ReadOnly;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace SentinelAzure;

// Armed only after our own single-entry registration reaches the exact solo
// dungeon. A zone change or an absent target alone cannot authorize a retry.
internal sealed class DungeonRecovery(Services s,AzureSource source,ulong owner,bool synced=false)
{
    private bool watching,shown,clicked;
    private long readyAt;
    internal bool Wiped {get;private set;}
    internal bool Completed {get;private set;}
    internal bool Returning=>Wiped || Completed;

    internal static bool Matches(AzureSource source,uint duty,uint territory,ulong owner,ulong character)=>
        owner!=0 && owner==character && DungeonExit.Approved(source) &&
        source.DutyId==duty && source.TerritoryId==territory;

    private bool Expected(IDutyStateEventArgs e)=>watching &&
        Matches(source,e.ContentFinderCondition.RowId,e.TerritoryType.RowId,owner,s.Player.ContentId);

    private void OnWiped(IDutyStateEventArgs e)
    {
        if (Expected(e)) Wiped=true;
    }
    private void OnCompleted(IDutyStateEventArgs e)
    {
        if (Expected(e)) Completed=true;
    }
    internal void Watch()
    {
        if (watching) return;
        s.Duty.DutyWiped+=OnWiped;
        s.Duty.DutyCompleted+=OnCompleted;
        watching=true;
    }
    internal void ObserveDeath()
    {
        if (watching && Matches(source,s.Duty.ContentFinderCondition.RowId,s.Client.TerritoryType,owner,s.Player.ContentId))
            Wiped=true;
    }
    internal void Stop()
    {
        if (!watching) return;
        watching=false;
        s.Duty.DutyWiped-=OnWiped;
        s.Duty.DutyCompleted-=OnCompleted;
    }

    internal static bool StartingPoint(string text,string name,string template)
    {
        static string Fold(string value)=>new(value.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
        var prompt=Fold(text);
        var duty=Fold(name);
        var expected=Fold(template);
        if (duty.Length==0 || expected.Length==0 || prompt.Length!=duty.Length+expected.Length) return false;
        int index=prompt.IndexOf(duty,StringComparison.Ordinal);
        return index>=0 && prompt.Remove(index,duty.Length)==expected;
    }

    private bool IsReturnPrompt(string prompt)
    {
        var duty=s.Data.GetExcelSheet<ContentFinderCondition>().GetRow(source.DutyId);
        if (duty.TerritoryType.RowId!=source.TerritoryId) return false;
        string name=duty.Name.ExtractText();
        string area=duty.TerritoryType.Value.PlaceName.Value.Name.ExtractText();
        var sheet=s.Data.GetExcelSheet<Addon>();
        foreach (uint row in new uint[]{118,119,194,197})
        {
            string pattern=sheet.GetRow(row).Text.ExtractText();
            if (StartingPoint(prompt,name,pattern) || StartingPoint(prompt,area,pattern)) return true;
        }
        return false;
    }

    // Acknowledge the localised dungeon starting-point dialog once. Never
    // answer a home-point prompt, a raise offer, or an arbitrary Yes/No.
    internal unsafe string Revive(long now)
    {
        const string wait="Defeated. Waiting for the dungeon return and revival.";
        if (clicked || !watching || !Wiped || !s.Framework.IsInFrameworkUpdateThread ||
            s.Objects.LocalPlayer is not {IsDead:true,CurrentHp:0} ||
            s.Condition.Any(InCombat,BetweenAreas,BetweenAreas51,WatchingCutscene,WatchingCutscene78,LoggingOut) ||
            !s.Condition.Any(BoundByDuty,BoundByDuty56,BoundByDuty95) ||
            !Matches(source,s.Duty.ContentFinderCondition.RowId,s.Client.TerritoryType,owner,s.Player.ContentId) ||
            !DungeonExit.Solo(s,synced) || !DungeonExit.ExactDirector(source,s.Client.TerritoryType,s.Duty.ContentFinderCondition.RowId) ||
            s.Gui.GetAddonByName("SelectOk").IsVisible || s.Gui.GetAddonByName("ContentsFinderConfirm").IsVisible)
            return wait;
        var agent=AgentRevive.Instance();
        var ui=UIState.Instance();
        if (ui==null || agent==null || ui->Revive.State!=ReviveState.Revivable ||
            agent->State!=ReviveState.Revivable || agent->Revive!=&ui->Revive ||
            agent->ResurrectionTimeLeft>0 || agent->ResurrectingPlayerId is not (0 or 0xE0000000)) return wait;
        if (readyAt==0) readyAt=now;
        if (now-readyAt<800) return wait;
        var dialog=s.Gui.GetAddonByName<AddonSelectYesno>("SelectYesno");
        if (dialog==null || !dialog->IsVisible)
        {
            if (!shown && !agent->IsAddonShown() && now-readyAt>=2500)
            {
                shown=true;
                agent->ShowAddon();
            }
            return wait;
        }
        if (!dialog->IsReady || dialog->ShouldIgnoreInputs() || dialog->PromptText==null ||
            !IsReturnPrompt(new ReadOnlySeStringSpan(dialog->PromptText->NodeText.AsSpan()).ExtractText()))
            return "Check the open dialog. Azure is waiting for the dungeon return prompt.";
        var button=dialog->YesButton;
        if (button==null || !button->IsEnabled || button->OwnerNode==null || !button->OwnerNode->IsVisible() ||
            !button->OwnerNode->IsEventRegistered(AtkEventType.ButtonClick)) return wait;
        clicked=true;
        AtkEventDispatcher.Event click=default;
        click.State.EventType=AtkEventType.ButtonClick;
        button->OwnerNode->DispatchEvent(&click);
        return "Returning to the dungeon entrance before another attempt.";
    }
}
