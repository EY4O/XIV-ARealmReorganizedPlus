using System.Collections.Generic;
using ARealmReorganized.Automation.Batches;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using LuminaItem = Lumina.Excel.Sheets.Item;

namespace ARealmReorganized.Automation.Game;

// The live game behind the discard batch. Everything here must run on the game thread.
//
// It goes the way a player does: the item's own menu, its Discard entry, and the game's
// Yes/No dialog. The menu and the dialog are the ones the materia and armoire batches
// already use.
internal sealed unsafe class DiscardActions : IDiscardActions
{
    private const string DresserAddon = "MiragePrismPrismBox";
    private const string ArmoireAddon = "Cabinet";

    // The menu entry is found by its text, which is the English client's.
    private const string DiscardEntryText = "Discard";

    private readonly ArmoireActions armoire;

    public DiscardActions(ArmoireActions armoire)
    {
        this.armoire = armoire;
    }

    public bool IsBusyWindowOpen => GameWindows.Open(DresserAddon) != null || GameWindows.Open(ArmoireAddon) != null;

    // The game has told us what the armoire holds. That happens the first time the
    // armoire is opened in a session.
    public bool IsArmoireLoaded
    {
        get
        {
            var ui = UIState.Instance();
            return ui != null && ui->Cabinet.IsCabinetLoaded();
        }
    }

    // Every carried copy of an item the armoire already holds.
    public IReadOnlyList<CarriedItem> ReadHeldCopies() => armoire.ReadCarriedHeld();

    public bool SameCopy(CarriedItem item)
    {
        var manager = InventoryManager.Instance();
        if (manager == null) return false;
        var container = manager->GetInventoryContainer((InventoryType)item.Container);
        if (container == null || !container->IsLoaded || item.Slot >= container->Size) return false;
        var slot = container->GetInventorySlot(item.Slot);
        return slot != null
               && slot->ItemId == item.ItemId
               && (slot->GetStain(0) != 0 || slot->GetStain(1) != 0) == item.IsDyed
               && slot->GetMateriaCount() == item.MateriaCount
               && (slot->GetGlamourId() != 0) == item.HasGlamour;
    }

    public bool SlotHolds(CarriedItem item) => armoire.SlotHolds(item);

    public bool ArmoireHolds(uint cabinetId) => armoire.IsStored(cabinetId);

    public bool InGearSet(uint itemId) => ArmoireActions.GearSetItemIds().Contains(itemId);

    public bool GrandCompanyAccepts(uint itemId)
    {
        var row = Service.DataManager.GetExcelSheet<LuminaItem>()?.GetRowOrDefault(itemId);
        if (row is null) return false;
        var item = row.Value;
        return ExpertDelivery.Accepts(item.EquipSlotCategory.RowId != 0, item.Rarity, item.PriceLow);
    }

    public void OpenItemMenu(CarriedItem item) => ItemMenu.Open(item);

    public DiscardEntry DiscardEntry
    {
        get
        {
            var entry = ItemMenu.Find(DiscardEntryText);
            if (!entry.MenuOpen) return DiscardEntry.MenuNotOpen;
            if (!entry.Offered) return DiscardEntry.NotOffered;
            return entry.Disabled ? DiscardEntry.Disabled : DiscardEntry.Available;
        }
    }

    public void ChooseDiscard() => ItemMenu.Choose(DiscardEntryText);

    public void CloseItemMenu() => ItemMenu.Close();

    public string? ConfirmDialogText => armoire.ConfirmDialogText;

    public bool PressYes() => armoire.PressYes();

    public bool PressNo() => armoire.PressNo();

    public string ItemName(uint itemId) => armoire.ItemName(itemId);

    public string ItemSingular(uint itemId) => armoire.ItemSingular(itemId);
}
