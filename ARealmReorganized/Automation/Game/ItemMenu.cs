using System;
using ARealmReorganized.Automation.Batches;
using FFXIVClientStructs.FFXIV.Client.Game;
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
internal static unsafe class ItemMenu
{
    private const string Addon = "ContextMenu";

    // Where the menu keeps things in its values: the number of entries first, then from
    // here the entry texts, then one flag per entry that is set when it is greyed out.
    private const int CountIndex = 0;
    private const int FirstEntryIndex = 8;

    public static void Open(CarriedItem item)
    {
        var agent = AgentInventoryContext.Instance();
        var inventory = AgentModule.Instance()->GetAgentByInternalId(AgentId.Inventory);
        if (agent == null || inventory == null) throw new InvalidOperationException("The item menu is not available.");
        agent->OpenForItemSlot((InventoryType)item.Container, item.Slot, 0, inventory->GetAddonId());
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
