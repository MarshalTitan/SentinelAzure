using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace SentinelAzure;

internal sealed unsafe partial class GameReader
{
    private const uint Seller=1026925, SellerTalk=721461, TotemShop=1769933;
    private Dictionary<uint,Achievement>? awards;
    private Dictionary<int,int> offers=[];
    private int pendingClaim;
    private long claimUntil,offersUntil;

    // Follow the seller's actual CustomTalk link, then validate each free,
    // single-item reward. A zero-cost gil placeholder is normal in this shop.
    private Dictionary<uint,Achievement> LoadAwards()
    {
        var seller=services.Data.GetExcelSheet<ENpcBase>().GetRow(Seller);
        bool correct=false;
        foreach (var dialog in seller.ENpcData)
            if (dialog.RowId==SellerTalk && dialog.TryGetValue<CustomTalk>(out var talk) &&
                talk.SpecialLinks.RowId==TotemShop && talk.SpecialLinks.RowType==typeof(SpecialShop)) correct=true;
        if (!correct) return [];
        var result=new Dictionary<uint,Achievement>();
        foreach (var row in services.Data.GetExcelSheet<SpecialShop>().GetRow(TotemShop).Item)
        {
            var item=row.ReceiveItems[0];
            if (item.Item.RowId==0) continue;
            if (item.ReceiveCount!=1 || item.ReceiveHq || row.ReceiveItems[1].Item.RowId!=0 ||
                row.Quest.RowId!=0 || row.AchievementUnlock.RowId==0 ||
                row.AchievementUnlock.ValueNullable is not {} achievement ||
                !result.TryAdd(item.Item.RowId,achievement)) return [];
            foreach (var cost in row.ItemCosts)
                if (cost.CurrencyCost!=0 || cost.CollectabilityCost!=0 || cost.CostType!=0 ||
                    cost.ItemCost.RowId>1) return [];
        }
        return result;
    }

    // UI draw can inspect this short-lived snapshot without touching game
    // pointers. Claim re-reads the entire visible mapping before dispatch.
    internal bool OfferAvailable(uint id) => totemIds.Any(x=>x.Value==id && CanClaim(x.Key));
    public bool CanClaim(int number) => pendingClaim==0 && Environment.TickCount64<offersUntil &&
        offers.ContainsKey(number);

    private void ScanClaims(Progress p)
    {
        offers=[];
        long now=Environment.TickCount64;
        if (pendingClaim!=0 && now>claimUntil+5000) pendingClaim=0;
        if (!p.OnBlue || p.TotemQuest!=true || pendingClaim!=0 || pendingTotem!=0) return;
        offers=VisibleOffers(out _);
        offersUntil=now+4000;
    }

    internal static bool VerifiedOffer(uint expected,uint visible,uint actual,uint quantity,
        bool owned,bool unavailable,bool verified,bool eligible,bool enabled) =>
        expected!=0 && expected==visible && visible==actual && quantity==1 && !owned &&
        !unavailable && verified && eligible && enabled;

    private Dictionary<int,int> VisibleOffers(out AddonFreeShop* shop)
    {
        shop=null;
        if (!CanAct || services.Client.TerritoryType!=131 || services.Targets.Target?.BaseId!=Seller ||
            services.Gui.GameUiHidden || !services.Unlock.IsAchievementListLoaded ||
            services.Condition.Any(InCombat,InFlight,Mounted,Casting,TradeOpen,BoundByDuty,
                BoundByDuty56,BoundByDuty95,WatchingCutscene,OccupiedInCutSceneEvent) ||
            services.Gui.GetAddonByName("ContentsFinderConfirm").IsVisible ||
            services.Gui.GetAddonByName("SelectYesno").IsVisible ||
            services.Gui.GetAddonByName("SelectOk").IsVisible ||
            services.Gui.GetAddonByName("ShopExchangeItemDialog").IsVisible) return [];
        var inv=InventoryManager.Instance();
        if (inv==null || inv->GetEmptySlotsInBag()==0 ||
            !services.Unlock.IsQuestCompleted(services.Data.GetExcelSheet<Quest>().GetRow(TotemUnlockQuest))) return [];
        shop=services.Gui.GetAddonByName<AddonFreeShop>("FreeShop");
        var agent=AgentFreeShop.Instance();
        if (shop==null || agent==null || !shop->IsReady || !shop->IsVisible || !shop->IsFullyLoaded() ||
            !agent->IsAgentActive() || agent->GetAddonId()!=shop->Id || agent->IsInteractionBlocked ||
            agent->IsLoadingItems || agent->ItemCount==0 || agent->ItemCount>agent->Items.Length ||
            shop->ItemCount==0 || shop->ItemCount>shop->Items.Length) return [];
        var list=shop->ItemList;
        if (list==null || list->ItemRendererList==null || !list->IsItemInteractionEnabled ||
            !list->IsItemClickEnabled) return [];
        int count=list->GetItemCount();
        if (count<1 || count>shop->ItemCount || count>shop->VisibleItems.Length ||
            count>list->AllocatedItemRendererListLength) return [];
        awards??=LoadAwards();
        // Verify every agent item belongs to this seller, even when the UI
        // filters or sorts the displayed rows. Never use the sheet ordinal.
        var seen=new HashSet<uint>();
        for (int i=0;i<agent->ItemCount;i++)
        {
            uint id=agent->Items[i].ItemId;
            if (!awards.ContainsKey(id) || !seen.Add(id)) return [];
        }
        var result=new Dictionary<int,int>();
        fixed (AddonFreeShop.Item* first=shop->Items)
        {
            for (int i=0;i<count;i++)
            {
                var row=shop->VisibleItems[i].Value;
                if (row<first || row>=first+shop->Items.Length ||
                    ((byte*)row-(byte*)first)%sizeof(AddonFreeShop.Item)!=0 ||
                    row->Index<0 || row->Index>=agent->ItemCount)
                    return [];
                var item=agent->Items[row->Index];
                if (item.ItemId!=row->ItemId) return [];
                bool enabled=list->IsItemVisible(i,false) && !list->GetItemDisabledState(i);
                foreach (var (number,id) in totemIds)
                {
                    if (id!=item.ItemId || services.Unlock.IsAozActionUnlocked(rows[number]) ||
                        inv->GetInventoryItemCount(id,false,false,false)!=0) continue;
                    if (VerifiedOffer(id,row->ItemId,item.ItemId,item.Quantity,row->IsOwned || item.IsOwned,
                        row->IsUnavailable || item.IsUnavailable,item.IsCached,
                        services.Unlock.IsAchievementComplete(awards[id]),enabled) &&
                        !result.TryAdd(number,i)) return [];
                }
            }
        }
        return result;
    }

    internal HuntResult Claim(int number)
    {
        if (!CanAct || !totemIds.TryGetValue(number,out uint id) || pendingTotem!=0 ||
            pendingClaim!=0 && pendingClaim!=number)
            return new(Activity.Paused,"Check the character and current totem request.");
        var inv=InventoryManager.Instance();
        if (inv==null) return new(Activity.Paused,"Waiting for the inventory.");
        if (inv->GetInventoryItemCount(id,false,false,false)>0)
        {
            pendingClaim=0;
            offers=[];
            return new(Activity.Learned,$"Totem for #{number} verified in your bag. Close the shop before using it.");
        }
        long now=Environment.TickCount64;
        if (pendingClaim!=0)
        {
            if (now<claimUntil)
                return new(Activity.Running,"Check any confirmation yourself. Waiting for the totem in your bag.");
            pendingClaim=0;
            return new(Activity.Paused,"Totem unconfirmed. Check the shop and your bags before trying again.");
        }
        if (!CanClaim(number) || !VisibleOffers(out var shop).TryGetValue(number,out int row) || shop==null ||
            row!=offers[number])
            return new(Activity.Unavailable,"No verified free offer. Check the shop, visible row, achievements and bag space.");
        pendingClaim=number;
        claimUntil=now+15000;
        offers=[];
        shop->ItemList->DispatchItemEvent(row,AtkEventType.ListItemClick);
        return new(Activity.Running,"Selected the free totem. Check any confirmation yourself.");
    }
}
