using System.Collections.Generic;
using ARealmReorganized.Automation.Batches;
using ARealmReorganized.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using LuminaMateria = Lumina.Excel.Sheets.Materia;

namespace ARealmReorganized.Automation.Game;

// The live game behind the materia batch. Everything here must run on the game thread.
//
// The path was read off a retrieval done by hand (the /arr probe recording): Retrieve
// Materia in the item's menu (see ItemMenu) opens the Materia Retrieval window, which
// says which bag and slot it is about, names the materia and its success rate, and has
// Begin and Return buttons.
internal sealed unsafe class MateriaActions : IMateriaActions
{
    private const string DialogAddon = "MateriaRetrieveDialog";
    private const string DresserAddon = "MiragePrismPrismBox";
    private const string ArmoireAddon = "Cabinet";

    // The menu entry is found by its text, which is the English client's.
    private const string RetrieveEntryText = "Retrieve Materia";

    private const int DialogContainerIndex = 1;
    private const int DialogSlotIndex = 2;
    private const int DialogItemNameIndex = 3;
    private const int DialogMateriaNameIndex = 13;
    private const int DialogSuccessRateIndex = 28;

    private const int BeginClick = 0;
    private const int ReturnClick = 1;

    private static readonly InventoryType[] MainBags =
    [
        InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4,
    ];

    private readonly DresserActions dresser;

    public MateriaActions(DresserActions dresser)
    {
        this.dresser = dresser;
    }

    public bool IsBusyWindowOpen => IsOpen(DresserAddon) || IsOpen(ArmoireAddon);

    public int MateriaCount(CarriedItem item)
    {
        var slot = Slot(item);
        return slot == null ? -1 : slot->GetMateriaCount();
    }

    public int FreeInventorySlots() => dresser.FreeInventorySlots();

    // The game takes materia out from the bottom slot, which is the last one melded.
    public uint NextMateriaItemId(CarriedItem item)
    {
        var slot = Slot(item);
        if (slot == null) return 0;
        var count = slot->GetMateriaCount();
        if (count == 0) return 0;

        var index = (byte)(count - 1);
        var row = Service.DataManager.GetExcelSheet<LuminaMateria>()?.GetRowOrDefault(slot->GetMateriaId(index));
        if (row is null) return 0;
        var grade = slot->GetMateriaGrade(index);
        return grade < row.Value.Item.Count ? row.Value.Item[grade].RowId : 0;
    }

    public int CountCarried(uint itemId)
    {
        var manager = InventoryManager.Instance();
        if (manager == null || itemId == 0) return 0;
        var total = 0;
        foreach (var type in MainBags)
        {
            var container = manager->GetInventoryContainer(type);
            if (container == null || !container->IsLoaded) continue;
            for (var i = 0; i < container->Size; i++)
            {
                var slot = container->GetInventorySlot(i);
                if (slot != null && slot->ItemId == itemId) total += (int)slot->Quantity;
            }
        }
        return total;
    }

    public bool IsInventoryOpen => ItemMenu.InventoryOpen;

    public string InventoryState => ItemMenu.InventoryState;

    public void OpenInventory() => ItemMenu.OpenInventoryByCommand();

    public bool OpenInventoryAnotherWay() => ItemMenu.OpenInventoryByAgent();

    public void CloseInventory() => ItemMenu.CloseInventory();

    public void OpenItemMenu(CarriedItem item) => ItemMenu.Open(item);

    public RetrieveEntry RetrieveEntry
    {
        get
        {
            var entry = ItemMenu.Find(RetrieveEntryText);
            if (!entry.MenuOpen) return RetrieveEntry.MenuNotOpen;
            if (!entry.Offered) return RetrieveEntry.NotOffered;
            return entry.Disabled ? RetrieveEntry.Disabled : RetrieveEntry.Available;
        }
    }

    public void ChooseRetrieve() => ItemMenu.Choose(RetrieveEntryText);

    public void CloseItemMenu() => ItemMenu.Close();

    public RetrieveDialog? Dialog
    {
        get
        {
            var values = Values(DialogAddon);
            if (values == null || values.Count <= DialogSuccessRateIndex) return null;
            if (values[DialogContainerIndex] is not int container || values[DialogSlotIndex] is not int slot) return null;
            return new RetrieveDialog(
                container, slot,
                Text(values[DialogItemNameIndex]),
                Text(values[DialogMateriaNameIndex]),
                Text(values[DialogSuccessRateIndex]));
        }
    }

    public bool PressBegin() => PressDialogButton(BeginClick);
    public bool PressReturn() => PressDialogButton(ReturnClick);

    public string ItemName(uint itemId) => ItemNames.Resolve(itemId);

    // ---------------------------------------------------------------- helpers

    private static InventoryItem* Slot(CarriedItem item)
    {
        var manager = InventoryManager.Instance();
        if (manager == null) return null;
        var container = manager->GetInventoryContainer((InventoryType)item.Container);
        if (container == null || !container->IsLoaded || item.Slot >= container->Size) return null;
        var slot = container->GetInventorySlot(item.Slot);
        return slot != null && slot->ItemId == item.ItemId ? slot : null;
    }

    private static bool PressDialogButton(int param)
    {
        var addon = GameWindows.Open(DialogAddon);
        return addon != null && Clicks.ButtonWithParam(addon, param);
    }

    private static bool IsOpen(string name) => GameWindows.Open(name) != null;

    private static List<object?>? Values(string addonName) => GameWindows.Values(addonName);

    private static string Text(object? value) => GameWindows.Text(value);
}
