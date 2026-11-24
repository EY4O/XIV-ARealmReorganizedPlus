using System;
using System.Collections.Generic;
using ARealmReorganized.Automation.Batches;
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

    public bool AlreadyCarriesUnique(uint itemId)
    {
        if (!IsUnique(itemId)) return false;

        var manager = InventoryManager.Instance();
        if (manager == null) return false;
        foreach (var type in CarriedContainers)
        {
            var container = manager->GetInventoryContainer(type);
            if (container == null || !container->IsLoaded) continue;
            for (var i = 0; i < container->Size; i++)
            {
                var slot = container->GetInventorySlot(i);
                if (slot != null && slot->ItemId == itemId) return true;
            }
        }
        return false;
    }

    public bool Restore(ushort slot)
    {
        var manager = MirageManager.Instance();
        if (manager == null) throw new InvalidOperationException("The Glamour Dresser data is not available.");
        return manager->RestorePrismBoxItem(slot);
    }

    public string ItemName(uint itemId) => ItemNames.Resolve(itemId);
}
