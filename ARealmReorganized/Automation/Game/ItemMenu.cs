using System;
using ARealmReorganized.Automation.Batches;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using AtkValueType = FFXIVClientStructs.FFXIV.Component.GUI.AtkValueType;

namespace ARealmReorganized.Automation.Game;

// Where an entry sits in the open item menu. Index is -1 when the menu does not have it.
internal readonly record struct MenuEntry(bool MenuOpen, int Index, bool Disabled)
{
    public bool Offered => MenuOpen && Index >= 0;
}

// The menu a right click on a carried item opens. Everything here must run on the game
// thread.
//
// The path was read off actions done by hand (the /arr probe recordings): the menu lists
// its entries as text, choosing one sends (0, its position, 0), and cancelling sends
// (0, -1, 0). Entries are found by their text: the English one the recordings showed, or
// what the game's own text table has for it in the client's language (see GameText).
//
// The menu belongs to the Inventory window. With that window closed the game opens no
// menu at all: a saved log of 2026-11-28 showed the batch wait for one that never came.
// So the batches open the Inventory window first, with the game's own Inventory command
// from the main menu. A log of that day showed that command (row 10 of the main menu
// table) open the window, and Show on the inventory agent do nothing in three seconds;
// Show is kept as the second way only. The window is found by its name, as the probe
// sees it: the inventory agent says it is active, with a window id, also while the
// window is closed.
internal static unsafe class ItemMenu
{
    private const string Addon = "ContextMenu";

    // Where the menu keeps things in its values: the number of entries first, then from
    // here the entry texts, then one flag per entry that is set when it is greyed out.
    private const int CountIndex = 0;
    private const int FirstEntryIndex = 8;

    private static AgentInterface* InventoryAgent()
    {
        var module = AgentModule.Instance();
        return module == null ? null : module->GetAgentByInternalId(AgentId.Inventory);
    }

    // The Inventory window under each of the three layouts the game has for it. A probe
    // recording showed "InventoryExpansion" for the widest one.
    private static readonly string[] InventoryWindows = ["InventoryExpansion", "InventoryLarge", "Inventory"];

    // The game's main menu entry that opens and closes the Inventory window, as the
    // English client names it.
    private const string InventoryCommandName = "Inventory";

    private static uint? inventoryCommand;
    private static bool openedByCommand;

    // The name of the Inventory window that is open and ready, or null.
    private static string? OpenInventoryWindow()
    {
        foreach (var name in InventoryWindows)
        {
            if (GameWindows.Open(name) != null) return name;
        }
        return null;
    }

    // True while the game's Inventory window, in whichever of its layouts, is open and ready.
    public static bool InventoryOpen => OpenInventoryWindow() != null;

    // For the log: what the game shows about the Inventory window right now.
    public static string InventoryState
    {
        get
        {
            var inventory = InventoryAgent();
            var agent = inventory == null
                ? "no inventory agent"
                : $"agent {(inventory->IsAgentActive() ? "active" : "not active")}, agent window id {inventory->GetAddonId()}";
            return $"Window on screen: {OpenInventoryWindow() ?? "none"}; {agent}; main menu command {InventoryCommand()}.";
        }
    }

    // The second way: the inventory agent's own Show.
    public static bool OpenInventoryByAgent()
    {
        var inventory = InventoryAgent();
        if (inventory == null) return false;
        openedByCommand = false;
        inventory->Show();
        return true;
    }

    // The first way: the game's own Inventory command, the one in its main menu. The
    // command opens a closed window and closes an open one, so it is sent only while no
    // Inventory window is on the screen. False when it could not be sent.
    public static bool OpenInventoryByCommand()
    {
        if (InventoryOpen) return true;
        var command = InventoryCommand();
        var ui = UIModule.Instance();
        if (command == 0 || ui == null) return false;
        ui->ExecuteMainCommand(command);
        openedByCommand = true;
        return true;
    }

    // Closes the window the way it was opened.
    public static void CloseInventory()
    {
        if (!InventoryOpen) return;
        if (openedByCommand)
        {
            var command = InventoryCommand();
            var ui = UIModule.Instance();
            if (command != 0 && ui != null) ui->ExecuteMainCommand(command);
            openedByCommand = false;
            return;
        }
        var inventory = InventoryAgent();
        if (inventory != null) inventory->Hide();
    }

    // The row of the game's main menu table that is the Inventory command, 0 when the
    // table has none with that name.
    private static uint InventoryCommand()
    {
        if (inventoryCommand is { } known) return known;
        uint found = 0;
        try
        {
            var sheet = Service.DataManager.GetExcelSheet<Lumina.Excel.Sheets.MainCommand>(Dalamud.Game.ClientLanguage.English);
            if (sheet != null)
            {
                foreach (var row in sheet)
                {
                    if (!string.Equals(row.Name.ExtractText().Trim(), InventoryCommandName, StringComparison.OrdinalIgnoreCase)) continue;
                    found = row.RowId;
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            Service.Log.Warning(ex, "Item menu: could not look up the Inventory command.");
        }
        inventoryCommand = found;
        return found;
    }

    // The call is the one that worked with the Inventory window open, unchanged: the
    // menu's owner is whatever window id the inventory agent gives.
    public static void Open(CarriedItem item)
    {
        var agent = AgentInventoryContext.Instance();
        var inventory = InventoryAgent();
        if (agent == null || inventory == null) throw new InvalidOperationException("The item menu is not available.");
        agent->OpenForItemSlot((InventoryType)item.Container, item.Slot, 0, inventory->GetAddonId());
    }

    // True when the game says its item menu is about this very bag slot. The menu window
    // itself does not name the item it is for.
    public static bool IsFor(CarriedItem item)
    {
        var agent = AgentInventoryContext.Instance();
        return agent != null
               && agent->TargetInventoryId == (InventoryType)item.Container
               && agent->TargetInventorySlotId == item.Slot;
    }

    public static MenuEntry Find(string entryText)
    {
        var values = GameWindows.Values(Addon);
        if (values == null) return new MenuEntry(false, -1, false);
        if (values.Count <= FirstEntryIndex) return new MenuEntry(true, -1, false);

        var count = values[CountIndex] switch
        {
            uint u => (int)u,
            int i => i,
            _ => 0,
        };

        for (var entry = 0; entry < count && FirstEntryIndex + entry < values.Count; entry++)
        {
            if (!GameText.Matches(GameWindows.Text(values[FirstEntryIndex + entry]), entryText)) continue;
            var flagIndex = FirstEntryIndex + count + entry;
            var disabled = flagIndex < values.Count && values[flagIndex] is int flag && flag != 0;
            return new MenuEntry(true, entry, disabled);
        }
        return new MenuEntry(true, -1, false);
    }

    // Chooses the entry with this text. Throws when the menu does not offer it.
    public static void Choose(string entryText)
    {
        var entry = Find(entryText);
        if (!entry.MenuOpen) throw new InvalidOperationException("The item menu is not open.");
        if (!entry.Offered || entry.Disabled)
            throw new InvalidOperationException($"The item menu does not offer {entryText}.");
        Send(entry.Index);
    }

    public static void Close()
    {
        if (GameWindows.Open(Addon) != null) Send(-1);
    }

    private static void Send(int index)
    {
        var addon = GameWindows.Open(Addon);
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
}
