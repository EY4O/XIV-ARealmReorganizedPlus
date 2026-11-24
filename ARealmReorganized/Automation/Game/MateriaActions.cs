using System;
using System.Collections.Generic;
using ARealmReorganized.Automation.Batches;
using ARealmReorganized.Services;
using Dalamud.Game.NativeWrapper;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using AtkValueType = FFXIVClientStructs.FFXIV.Component.GUI.AtkValueType;
using LuminaMateria = Lumina.Excel.Sheets.Materia;

namespace ARealmReorganized.Automation.Game;

// The live game behind the materia batch. Everything here must run on the game thread.
//
// The path was read off a retrieval done by hand (the /arr probe recording): the item's
// menu lists its entries as text, choosing one sends (0, its position, 0), and cancelling
// sends (0, -1, 0). Retrieve Materia opens the Materia Retrieval window, which says which
// bag and slot it is about, names the materia and its success rate, and has Begin and
// Return buttons.
internal sealed unsafe class MateriaActions : IMateriaActions
{
    private const string MenuAddon = "ContextMenu";
    private const string DialogAddon = "MateriaRetrieveDialog";
    private const string DresserAddon = "MiragePrismPrismBox";
    private const string ArmoireAddon = "Cabinet";

    // The menu entry is found by its text, which is the English client's.
    private const string RetrieveEntryText = "Retrieve Materia";

    // Where the menu keeps things in its values: the number of entries first, then from
    // here the entry texts, then one flag per entry that is set when it is greyed out.
    private const int MenuCountIndex = 0;
    private const int MenuFirstEntryIndex = 8;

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

    public void OpenItemMenu(CarriedItem item)
    {
        var agent = AgentInventoryContext.Instance();
        var inventory = AgentModule.Instance()->GetAgentByInternalId(AgentId.Inventory);
        if (agent == null || inventory == null) throw new InvalidOperationException("The item menu is not available.");
        agent->OpenForItemSlot((InventoryType)item.Container, item.Slot, 0, inventory->GetAddonId());
    }

    public RetrieveEntry RetrieveEntry
    {
        get
        {
            var values = MenuValues();
            if (values == null) return RetrieveEntry.MenuNotOpen;
            var index = FindRetrieveEntry(values, out var disabled);
            if (index < 0) return RetrieveEntry.NotOffered;
            return disabled ? RetrieveEntry.Disabled : RetrieveEntry.Available;
        }
    }

    public void ChooseRetrieve()
    {
        var values = MenuValues() ?? throw new InvalidOperationException("The item menu is not open.");
        var index = FindRetrieveEntry(values, out var disabled);
        if (index < 0 || disabled) throw new InvalidOperationException("The item menu does not offer Retrieve Materia.");
        SendMenuChoice(index);
    }

    public void CloseItemMenu()
    {
        if (OpenAddon(MenuAddon) != null) SendMenuChoice(-1);
    }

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

    private static List<object?>? MenuValues() => Values(MenuAddon);

    // The position of Retrieve Materia among the menu's entries, or -1.
    private static int FindRetrieveEntry(List<object?> values, out bool disabled)
    {
        disabled = false;
        if (values.Count <= MenuFirstEntryIndex) return -1;
        var count = values[MenuCountIndex] switch
        {
            uint u => (int)u,
            int i => i,
            _ => 0,
        };

        for (var entry = 0; entry < count && MenuFirstEntryIndex + entry < values.Count; entry++)
        {
            if (!string.Equals(Text(values[MenuFirstEntryIndex + entry]), RetrieveEntryText, StringComparison.OrdinalIgnoreCase))
                continue;
            var flagIndex = MenuFirstEntryIndex + count + entry;
            disabled = flagIndex < values.Count && values[flagIndex] is int flag && flag != 0;
            return entry;
        }
        return -1;
    }

    private static void SendMenuChoice(int index)
    {
        var addon = OpenAddon(MenuAddon);
        if (addon == null) throw new InvalidOperationException("The item menu is not open.");

        var values = stackalloc AtkValue[5];
        values[0].Type = AtkValueType.Int;
        values[0].Int = 0;
        values[1].Type = AtkValueType.Int;
        values[1].Int = index;
        values[2].Type = AtkValueType.UInt;
        values[2].UInt = 0;
        values[3].Type = AtkValueType.Undefined;
        values[4].Type = AtkValueType.Undefined;
        addon->FireCallback(5, values, true);
    }

    private static bool PressDialogButton(int param)
    {
        var addon = OpenAddon(DialogAddon);
        return addon != null && Clicks.ButtonWithParam(addon, param);
    }

    private static bool IsOpen(string name) => OpenAddon(name) != null;

    private static AtkUnitBase* OpenAddon(string name)
    {
        var wrapper = Service.GameGui.GetAddonByName(name, 1);
        if (wrapper.IsNull || !wrapper.IsReady || !wrapper.IsVisible) return null;
        return (AtkUnitBase*)wrapper.Address;
    }

    // The window's values as plain objects, or null when it is not open and ready.
    private static List<object?>? Values(string addonName)
    {
        var wrapper = Service.GameGui.GetAddonByName(addonName, 1);
        if (wrapper.IsNull || !wrapper.IsReady || !wrapper.IsVisible) return null;
        var result = new List<object?>();
        foreach (AtkValuePtr value in wrapper.AtkValues)
            result.Add(value.IsNull ? null : value.GetValue());
        return result;
    }

    private static string Text(object? value) => value?.ToString()?.Trim() ?? "";
}
