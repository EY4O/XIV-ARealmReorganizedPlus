using System.Collections.Generic;
using System.Text;
using ARealmReorganized.Automation.Batches;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace ARealmReorganized.Automation.Game;

// The one place the batches read a carried copy from, so that "is this still the same
// copy" has one answer for all of them. Everything here must run on the game thread.
internal static unsafe class BagSlots
{
    // How many materia one piece of gear can hold.
    private const int MateriaSlots = 5;

    // The game's own record of this slot, or null when its bag is not loaded.
    public static InventoryItem* At(int container, int slot)
    {
        var box = Container(container);
        return box == null || slot < 0 || slot >= box->Size ? null : box->GetInventorySlot(slot);
    }

    // True while the game has this bag loaded. A bag that is not loaded shows no items.
    public static bool CanRead(int container) => Container(container) != null;

    public static bool Holds(int container, int slot, uint itemId)
    {
        var item = At(container, slot);
        return item != null && item->ItemId == itemId;
    }

    public static bool IsDyed(InventoryItem* item) => item->GetStain(0) != 0 || item->GetStain(1) != 0;

    // Everything about a copy that tells it from another copy of the same item.
    public static CopyDetails DetailsOf(InventoryItem* item)
    {
        var materia = new StringBuilder();
        for (byte i = 0; i < MateriaSlots; i++)
        {
            var id = item->GetMateriaId(i);
            if (id != 0) materia.Append(i).Append(':').Append(id).Append('.').Append(item->GetMateriaGrade(i)).Append(' ');
        }
        return new CopyDetails(
            item->GetStain(0), item->GetStain(1), item->GetGlamourId(), materia.ToString(), item->IsHighQuality());
    }

    // True while the slot holds the copy the scan saw, down to its dyes, its materia, its
    // glamour and its quality.
    public static bool SameCopy(CarriedItem item)
    {
        var held = At(item.Container, item.Slot);
        return held != null
               && held->ItemId == item.ItemId
               && IsDyed(held) == item.IsDyed
               && held->GetMateriaCount() == item.MateriaCount
               && (held->GetGlamourId() != 0) == item.HasGlamour
               && DetailsOf(held) == item.Details;
    }

    // A carried set piece as it is right now, or null when the slot is empty or unread.
    public static BagPiece? PieceAt(int container, int slot, IReadOnlySet<uint>? gearSetItems)
    {
        var held = At(container, slot);
        if (held == null || held->ItemId == 0) return null;
        return new BagPiece(
            held->ItemId, container, slot,
            IsDyed: IsDyed(held),
            MateriaCount: held->GetMateriaCount(),
            InGearSet: KeepRules.UsedByGearSet(gearSetItems, held->ItemId),
            Details: DetailsOf(held));
    }

    private static InventoryContainer* Container(int container)
    {
        var manager = InventoryManager.Instance();
        if (manager == null) return null;
        var box = manager->GetInventoryContainer((InventoryType)container);
        return box == null || !box->IsLoaded ? null : box;
    }
}
