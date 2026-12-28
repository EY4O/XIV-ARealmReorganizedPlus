using System;
using System.Collections.Generic;
using ARealmReorganized.Automation.Batches;
using ARealmReorganized.Automation.Engine;
using ARealmReorganized.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace ARealmReorganized.Automation.Game;

// The live game behind the dresser batch. Everything here must run on the game thread.
internal sealed unsafe class DresserActions : IDresserActions
{
    private const string DresserAddon = "MiragePrismPrismBox";

    private static readonly InventoryType[] MainBags =
    [
        InventoryType.Inventory1,
        InventoryType.Inventory2,
        InventoryType.Inventory3,
        InventoryType.Inventory4,
    ];

    // Where a second copy of a unique item could already be sitting.
    private static readonly InventoryType[] CarriedContainers =
    [
        InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4,
        InventoryType.EquippedItems,
        InventoryType.ArmoryMainHand, InventoryType.ArmoryOffHand, InventoryType.ArmoryHead, InventoryType.ArmoryBody,
        InventoryType.ArmoryHands, InventoryType.ArmoryLegs, InventoryType.ArmoryFeets, InventoryType.ArmoryEar,
        InventoryType.ArmoryNeck, InventoryType.ArmoryWrist, InventoryType.ArmoryRings,
        InventoryType.SaddleBag1, InventoryType.SaddleBag2,
        InventoryType.PremiumSaddleBag1, InventoryType.PremiumSaddleBag2,
    ];

    private static readonly (InventoryType Section, string Label)[] ArmourySections =
    [
        (InventoryType.ArmoryMainHand, "Main Hand"), (InventoryType.ArmoryOffHand, "Off Hand"),
        (InventoryType.ArmoryHead, "Head"), (InventoryType.ArmoryBody, "Body"), (InventoryType.ArmoryHands, "Hands"),
        (InventoryType.ArmoryLegs, "Legs"), (InventoryType.ArmoryFeets, "Feet"), (InventoryType.ArmoryEar, "Ears"),
        (InventoryType.ArmoryNeck, "Neck"), (InventoryType.ArmoryWrist, "Wrists"), (InventoryType.ArmoryRings, "Rings"),
    ];

    private readonly Configuration config;

    // A copy that was just asked out of the dresser, and where that item already sat, so
    // the slot it arrives in can be told apart.
    private (uint ItemId, HashSet<(InventoryType, int)> Before)? pendingArrival;

    public DresserActions(Configuration config)
    {
        this.config = config;
    }

    // Gear from the dresser lands in the bags or in the Armoury Chest section for its
    // type, by a game setting. Whichever it was last seen to be decides which room counts.
    public RestoreRoom RoomFor(uint itemId)
    {
        LearnArrival();
        if (config.RestoresArriveIn == RestoreArrival.ArmouryChest && SectionFor(itemId) is { } section)
            return new RestoreRoom(
                FreeIn(section.Section), Limits.FreeArmourySlots(config.FreeArmourySlots), $"the Armoury Chest ({section.Label})");
        return new RestoreRoom(FreeInventorySlots(), Limits.FreeBagSlots(config.FreeBagSlots), "your inventory");
    }

    // How many of these items a batch could take out now, and where they would go.
    public (int Fit, string Where) FitFor(IReadOnlyList<uint> itemIds)
    {
        var left = new Dictionary<string, int>();
        var fit = 0;
        foreach (var itemId in itemIds)
        {
            var room = RoomFor(itemId);
            if (!left.TryGetValue(room.Where, out var remaining)) remaining = room.Free - room.Reserve;
            if (remaining > 0)
            {
                remaining--;
                fit++;
            }
            left[room.Where] = remaining;
        }
        var where = config.RestoresArriveIn == RestoreArrival.ArmouryChest ? "the Armoury Chest" : "your inventory bags";
        return (fit, where);
    }

    // Looks for the copy that was last asked out of the dresser, and remembers which kind
    // of place it turned up in.
    private void LearnArrival()
    {
        if (pendingArrival is not { } pending) return;
        var manager = InventoryManager.Instance();
        if (manager == null) return;

        foreach (var type in CarriedContainers)
        {
            if (type == InventoryType.EquippedItems) continue;
            var container = manager->GetInventoryContainer(type);
            if (container == null || !container->IsLoaded) continue;
            for (var i = 0; i < container->Size; i++)
            {
                var slot = container->GetInventorySlot(i);
                if (slot == null || slot->ItemId != pending.ItemId || pending.Before.Contains((type, i))) continue;

                pendingArrival = null;
                var arrival = Array.IndexOf(MainBags, type) >= 0 ? RestoreArrival.Inventory
                    : IsArmourySection(type) ? RestoreArrival.ArmouryChest
                    : RestoreArrival.Unknown;
                if (arrival == RestoreArrival.Unknown || arrival == config.RestoresArriveIn) return;
                config.RestoresArriveIn = arrival;
                config.Save();
                Service.Log.Information("Gear from the dresser now arrives in: {Arrival}.", arrival);
                return;
            }
        }
    }

    private static bool IsArmourySection(InventoryType type)
    {
        foreach (var (section, _) in ArmourySections)
            if (section == type) return true;
        return false;
    }

    // The Armoury Chest section an item belongs in, by the gear slot it is worn in.
    private static (InventoryType Section, string Label)? SectionFor(uint itemId)
    {
        var item = Service.DataManager.GetExcelSheet<Item>()?.GetRowOrDefault(itemId);
        if (item is null || item.Value.EquipSlotCategory.RowId == 0) return null;
        var worn = item.Value.EquipSlotCategory.Value;
        var index = worn.MainHand > 0 ? 0 : worn.OffHand > 0 ? 1 : worn.Head > 0 ? 2 : worn.Body > 0 ? 3
            : worn.Gloves > 0 ? 4 : worn.Legs > 0 ? 5 : worn.Feet > 0 ? 6 : worn.Ears > 0 ? 7 : worn.Neck > 0 ? 8
            : worn.Wrists > 0 ? 9 : worn.FingerL > 0 || worn.FingerR > 0 ? 10 : -1;
        return index < 0 ? null : ArmourySections[index];
    }

    private static int FreeIn(InventoryType type)
    {
        var manager = InventoryManager.Instance();
        if (manager == null) throw new InvalidOperationException("The inventory is not available.");
        var container = manager->GetInventoryContainer(type);
        if (container == null || !container->IsLoaded) throw new InvalidOperationException("The Armoury Chest is not loaded.");
        var free = 0;
        for (var i = 0; i < container->Size; i++)
        {
            var slot = container->GetInventorySlot(i);
            if (slot == null || slot->IsEmpty()) free++;
        }
        return free;
    }

    public bool IsDresserOpen
    {
        get
        {
            var addon = Service.GameGui.GetAddonByName(DresserAddon, 1);
            return !addon.IsNull && addon.IsReady && addon.IsVisible;
        }
    }

    // Every item a glamour plate uses. Empty when the game has not loaded the plates,
    // which looks the same as having none.
    public HashSet<uint> PlateItemIds()
    {
        var ids = new HashSet<uint>();
        var manager = MirageManager.Instance();
        if (manager == null) return ids;
        foreach (ref var plate in manager->GlamourPlates)
        {
            foreach (var itemId in plate.ItemIds)
            {
                if (itemId != 0) ids.Add(itemId);
            }
        }
        return ids;
    }

    // The game says whether it has the dresser's contents. An outfit or an item in any slot
    // is as good a sign, for a game version that keeps that mark elsewhere.
    public bool CanReadDresser
    {
        get
        {
            var manager = MirageManager.Instance();
            if (manager == null) return false;
            if (manager->PrismBoxLoaded) return true;
            foreach (var id in manager->PrismBoxItemIds)
            {
                if (id != 0) return true;
            }
            return false;
        }
    }

    public bool SlotHolds(ushort slot, uint itemId, byte stain0, byte stain1)
    {
        var manager = MirageManager.Instance();
        if (manager == null) return false;
        var ids = manager->PrismBoxItemIds;
        if (slot >= ids.Length) return false;
        return ids[slot] == itemId
               && manager->PrismBoxStain0Ids[slot] == stain0
               && manager->PrismBoxStain1Ids[slot] == stain1;
    }

    public int FreeInventorySlots()
    {
        var manager = InventoryManager.Instance();
        if (manager == null) throw new InvalidOperationException("The inventory is not available.");

        var free = 0;
        foreach (var bag in MainBags)
        {
            var container = manager->GetInventoryContainer(bag);
            if (container == null || !container->IsLoaded)
                throw new InvalidOperationException("The inventory is not loaded.");
            for (var i = 0; i < container->Size; i++)
            {
                var slot = container->GetInventorySlot(i);
                if (slot == null || slot->IsEmpty()) free++;
            }
        }
        return free;
    }

    public bool IsUnique(uint itemId)
    {
        var row = Service.DataManager.GetExcelSheet<Item>()?.GetRowOrDefault(itemId);
        return row is not null && row.Value.IsUnique;
    }

    public bool AlreadyCarriesUnique(uint itemId) => CarriedUniquePlace(itemId) != null;

    // Where the player carries a copy of this unique item, in words that follow "in":
    // "your bags". Null when the item is not unique, or no copy is carried where the
    // plugin can see.
    public string? CarriedUniquePlace(uint itemId)
    {
        if (!IsUnique(itemId)) return null;

        var manager = InventoryManager.Instance();
        if (manager == null) return null;
        foreach (var type in CarriedContainers)
        {
            var container = manager->GetInventoryContainer(type);
            if (container == null || !container->IsLoaded) continue;
            for (var i = 0; i < container->Size; i++)
            {
                var slot = container->GetInventorySlot(i);
                if (slot != null && slot->ItemId == itemId) return PlaceOf(type);
            }
        }
        return null;
    }

    private static string PlaceOf(InventoryType type) => type switch
    {
        InventoryType.Inventory1 or InventoryType.Inventory2 or InventoryType.Inventory3 or InventoryType.Inventory4
            => "your bags",
        InventoryType.EquippedItems => "your equipped gear",
        InventoryType.SaddleBag1 or InventoryType.SaddleBag2
            or InventoryType.PremiumSaddleBag1 or InventoryType.PremiumSaddleBag2 => "the saddlebag",
        _ => "the Armoury Chest",
    };

    public bool Restore(ushort slot)
    {
        var manager = MirageManager.Instance();
        if (manager == null) throw new InvalidOperationException("The Glamour Dresser data is not available.");

        var ids = manager->PrismBoxItemIds;
        var itemId = slot < ids.Length ? ids[slot] : 0;
        var sent = manager->RestorePrismBoxItem(slot);
        pendingArrival = sent && itemId != 0 ? (itemId, SlotsHolding(itemId)) : null;
        return sent;
    }

    // An outfit keeps, in the two bytes a loose item uses for its dyes, one bit for each
    // of its eleven piece positions, set when that position is empty.
    private const int OutfitPositions = 11;

    public bool OutfitHolds(ushort slot, uint outfitItemId, int position)
    {
        var manager = MirageManager.Instance();
        if (manager == null || position < 0 || position >= OutfitPositions) return false;
        var ids = manager->PrismBoxItemIds;
        if (slot >= ids.Length || ids[slot] != outfitItemId) return false;
        return Logic.OutfitSets.IsPieceStored(manager->PrismBoxStain0Ids[slot], manager->PrismBoxStain1Ids[slot], position);
    }

    // Read off pieces taken out of an outfit by hand (the /arr probe recording): the game
    // calls this with the outfit's slot and one bit for each position to take out. One
    // piece is asked for at a time, so that each one is counted against the room it needs.
    public bool RestoreFromOutfit(ushort slot, int position, uint pieceItemId)
    {
        var manager = MirageManager.Instance();
        if (manager == null) throw new InvalidOperationException("The Glamour Dresser data is not available.");
        if (position < 0 || position >= OutfitPositions) return false;

        var bits = stackalloc byte[4];
        var mask = 1 << position;
        bits[0] = (byte)(mask & 0xFF);
        bits[1] = (byte)((mask >> 8) & 0xFF);
        bits[2] = 0;
        bits[3] = 0;

        var sent = manager->RestorePrismBoxSetItem(slot, bits);
        pendingArrival = sent && pieceItemId != 0 ? (pieceItemId, SlotsHolding(pieceItemId)) : null;
        return sent;
    }

    public string ItemName(uint itemId) => ItemNames.Resolve(itemId);

    // Set by the plugin once its scan services exist; they know where copies are.
    public Func<uint, ushort, string> CopyReport { get; set; } = (_, _) => "";

    public string OtherCopies(uint itemId, ushort dresserSlot) => CopyReport(itemId, dresserSlot);

    public bool IsEquipped(uint itemId)
    {
        var manager = InventoryManager.Instance();
        if (manager == null) return false;
        var container = manager->GetInventoryContainer(InventoryType.EquippedItems);
        if (container == null || !container->IsLoaded) return false;
        for (var i = 0; i < container->Size; i++)
        {
            var slot = container->GetInventorySlot(i);
            if (slot != null && slot->ItemId == itemId) return true;
        }
        return false;
    }

    private static HashSet<(InventoryType, int)> SlotsHolding(uint itemId)
    {
        var result = new HashSet<(InventoryType, int)>();
        var manager = InventoryManager.Instance();
        if (manager == null) return result;
        foreach (var type in CarriedContainers)
        {
            var container = manager->GetInventoryContainer(type);
            if (container == null || !container->IsLoaded) continue;
            for (var i = 0; i < container->Size; i++)
            {
                var slot = container->GetInventorySlot(i);
                if (slot != null && slot->ItemId == itemId) result.Add((type, i));
            }
        }
        return result;
    }
}
