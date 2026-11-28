using System;
using System.Collections.Generic;
using System.Linq;
using ARealmReorganized.Automation.Batches;
using Dalamud.Game;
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
        return ExpertDelivery.MayAccept(item.EquipSlotCategory.RowId != 0, item.PriceLow);
    }

    public bool IsInventoryOpen => ItemMenu.InventoryOpen;

    public string InventoryState => ItemMenu.InventoryState;

    public void OpenInventory() => ItemMenu.OpenInventoryByCommand();

    public bool OpenInventoryAnotherWay() => ItemMenu.OpenInventoryByAgent();

    public void CloseInventory() => ItemMenu.CloseInventory();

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

    // The game's discard question as the English client writes it, with the item's name
    // left out: "Discard <item>?".
    private const string DiscardQuestion = "Discard ?";

    private static bool IsEnglish => Service.ClientState.ClientLanguage == ClientLanguage.English;

    // On the English client the question carries the word "discard", as every recording
    // showed. On another client the same question is found through the game's text
    // table: the fixed words of the rows that read "Discard <item>?" in English. That
    // path was not tried on such a client.
    public bool AsksToDiscard(string dialogText) =>
        IsEnglish
            ? dialogText.Contains("discard", StringComparison.OrdinalIgnoreCase)
            : ConfirmText.SaysAny(dialogText, GameText.FixedWords(DiscardQuestion));

    // Why the discard question cannot be read on this client, or null when it can.
    public string? ConfirmationBlocker =>
        IsEnglish || GameText.FixedWords(DiscardQuestion).Count > 0
            ? null
            : "The plugin did not find the game's discard question in this client's language, so it cannot read " +
              "the confirmation. Nothing is discarded.";

    // For the log: what the game's text table has for the discard question.
    public string DescribeDiscardQuestion()
    {
        var rows = GameText.FixedWords(DiscardQuestion);
        return rows.Count == 0
            ? $"Client language {Service.ClientState.ClientLanguage}. The game's text table has no row for the discard question."
            : $"Client language {Service.ClientState.ClientLanguage}. The game's text table has {rows.Count} " +
              $"{(rows.Count == 1 ? "row" : "rows")} for the discard question, shown as: " +
              string.Join(" / ", rows.Select(words => string.Join(" ... ", words))) + ".";
    }

    public ConfirmTick ConfirmTick => armoire.ConfirmTick;

    public void SetConfirmTick(bool secondWay) => armoire.SetConfirmTick(secondWay);

    // True for an item the game asks that extra tick for.
    public bool AsksForTick(uint itemId)
    {
        var row = Service.DataManager.GetExcelSheet<LuminaItem>()?.GetRowOrDefault(itemId);
        return row is not null && (row.Value.IsUnique || row.Value.IsUntradable);
    }

    public bool PressYes() => armoire.PressYes();

    public bool PressNo() => armoire.PressNo();

    public string ItemName(uint itemId) => armoire.ItemName(itemId);

    public string ItemSingular(uint itemId) => armoire.ItemSingular(itemId);
}
