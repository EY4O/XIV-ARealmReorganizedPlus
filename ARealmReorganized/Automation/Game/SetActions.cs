using System;
using System.Collections.Generic;
using ARealmReorganized.Automation.Batches;
using ARealmReorganized.Logic;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace ARealmReorganized.Automation.Game;

// The live game behind the set regroup batch. Everything here must run on the game thread.
//
// How the game stores an outfit was read off outfits made by hand (the /arr probe
// recording): it calls StoreNewOutfit with the set's item id and two lists saying where
// each piece is carried. The pieces are listed from the first entry on, in the set's own
// order, whichever slots of the set they are for, and the unused entries are marked
// Invalid. One glamour prism goes for each piece.
internal sealed unsafe class SetActions : ISetActions
{
    private const uint GlamourPrismItemId = 21800;

    // The lists the game is handed. Its own outfit window fills nine entries; two more
    // are kept marked unused here in case the function looks further than the window does.
    private const int HandInEntries = 11;

    private static readonly InventoryType[] MainBags =
    [
        InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4,
    ];

    private static readonly InventoryType[] GearContainers =
    [
        InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4,
        InventoryType.ArmoryMainHand, InventoryType.ArmoryOffHand, InventoryType.ArmoryHead, InventoryType.ArmoryBody,
        InventoryType.ArmoryHands, InventoryType.ArmoryLegs, InventoryType.ArmoryFeets, InventoryType.ArmoryEar,
        InventoryType.ArmoryNeck, InventoryType.ArmoryWrist, InventoryType.ArmoryRings,
    ];

    private readonly DresserActions dresser;
    private IReadOnlyList<SetDefinition>? sets;
    private HashSet<uint>? setPieceIds;

    public SetActions(DresserActions dresser)
    {
        this.dresser = dresser;
    }

    public bool IsDresserOpen => dresser.IsDresserOpen;
    public bool SlotHolds(ushort slot, uint itemId, byte stain0, byte stain1) => dresser.SlotHolds(slot, itemId, stain0, stain1);
    public RestoreRoom RoomFor(uint itemId) => dresser.RoomFor(itemId);
    public bool IsUnique(uint itemId) => dresser.IsUnique(itemId);
    public bool AlreadyCarriesUnique(uint itemId) => dresser.AlreadyCarriesUnique(itemId);
    public bool Restore(ushort slot) => dresser.Restore(slot);
    public string ItemName(uint itemId) => dresser.ItemName(itemId);
    public string OtherCopies(uint itemId, ushort dresserSlot) => dresser.OtherCopies(itemId, dresserSlot);

    // Every set the game defines, read once.
    public IReadOnlyList<SetDefinition> Sets
    {
        get
        {
            if (sets != null) return sets;
            var list = new List<SetDefinition>();
            var pieces = new HashSet<uint>();
            var sheet = Service.DataManager.GetExcelSheet<MirageStoreSetItem>();
            if (sheet != null)
            {
                foreach (var row in sheet)
                {
                    var ids = OutfitSets.PieceIds(row);
                    list.Add(new SetDefinition(row.RowId, ids));
                    foreach (var id in ids)
                    {
                        if (id != 0) pieces.Add(id);
                    }
                }
            }
            setPieceIds = pieces;
            return sets = list;
        }
    }

    // True for an item that is a piece of some outfit set.
    public bool IsSetPiece(uint itemId)
    {
        _ = Sets;
        return setPieceIds != null && setPieceIds.Contains(itemId);
    }

    // Every carried item that is a piece of some set.
    public IReadOnlyList<BagPiece> ReadBagPieces()
    {
        var result = new List<BagPiece>();
        var manager = InventoryManager.Instance();
        _ = Sets;
        if (manager == null || setPieceIds == null) return result;

        var gearSetItems = ArmoireActions.GearSetItemIds();
        foreach (var type in GearContainers)
        {
            var container = manager->GetInventoryContainer(type);
            if (container == null || !container->IsLoaded) continue;
            for (var i = 0; i < container->Size; i++)
            {
                var slot = container->GetInventorySlot(i);
                if (slot == null || slot->ItemId == 0 || !setPieceIds.Contains(slot->ItemId)) continue;
                result.Add(new BagPiece(
                    slot->ItemId, (int)type, i,
                    IsDyed: slot->GetStain(0) != 0 || slot->GetStain(1) != 0,
                    MateriaCount: slot->GetMateriaCount(),
                    InGearSet: gearSetItems.Contains(slot->ItemId)));
            }
        }
        return result;
    }

    public uint DresserItemAt(ushort slot)
    {
        var manager = MirageManager.Instance();
        if (manager == null) return 0;
        var ids = manager->PrismBoxItemIds;
        return slot < ids.Length ? ids[slot] : 0;
    }

    public IReadOnlyList<(int Container, int Slot)> SlotsHolding(uint itemId)
    {
        var result = new List<(int, int)>();
        var manager = InventoryManager.Instance();
        if (manager == null) return result;
        foreach (var type in GearContainers)
        {
            var container = manager->GetInventoryContainer(type);
            if (container == null || !container->IsLoaded) continue;
            for (var i = 0; i < container->Size; i++)
            {
                var slot = container->GetInventorySlot(i);
                if (slot != null && slot->ItemId == itemId) result.Add(((int)type, i));
            }
        }
        return result;
    }

    public bool BagSlotHolds(int container, int slot, uint itemId)
    {
        var manager = InventoryManager.Instance();
        if (manager == null) return false;
        var box = manager->GetInventoryContainer((InventoryType)container);
        if (box == null || !box->IsLoaded || slot >= box->Size) return false;
        var item = box->GetInventorySlot(slot);
        return item != null && item->ItemId == itemId;
    }

    public int GlamourPrisms()
    {
        var manager = InventoryManager.Instance();
        if (manager == null) return 0;
        var total = 0;
        foreach (var type in MainBags)
        {
            var container = manager->GetInventoryContainer(type);
            if (container == null || !container->IsLoaded) continue;
            for (var i = 0; i < container->Size; i++)
            {
                var slot = container->GetInventorySlot(i);
                if (slot != null && slot->ItemId == GlamourPrismItemId) total += (int)slot->Quantity;
            }
        }
        return total;
    }

    public bool StoreOutfit(uint setItemId, ushort? outfitSlot, IReadOnlyList<(int Container, int Slot)> pieces)
    {
        var manager = MirageManager.Instance();
        if (manager == null) throw new InvalidOperationException("The Glamour Dresser data is not available.");
        if (pieces.Count == 0 || pieces.Count > SetRegroupPlan.MaxPiecesPerOutfit)
            throw new InvalidOperationException($"An outfit takes 1 to {SetRegroupPlan.MaxPiecesPerOutfit} pieces at once, not {pieces.Count}.");

        var ordered = InSetOrder(setItemId, pieces);
        var containers = stackalloc InventoryType[HandInEntries];
        var slots = stackalloc ushort[HandInEntries];
        for (var i = 0; i < HandInEntries; i++)
        {
            containers[i] = InventoryType.Invalid;
            slots[i] = 0;
        }
        for (var i = 0; i < ordered.Count; i++)
        {
            containers[i] = (InventoryType)ordered[i].Container;
            slots[i] = (ushort)ordered[i].Slot;
        }

        return outfitSlot is { } existing
            ? manager->StoreExistingOutfit(existing, containers, slots)
            : manager->StoreNewOutfit(setItemId, containers, slots);
    }

    // The game's own window lists the pieces in the order the set defines them, so the
    // same order is kept here rather than the order they happened to be gathered in.
    private List<(int Container, int Slot)> InSetOrder(uint setItemId, IReadOnlyList<(int Container, int Slot)> pieces)
    {
        var ordered = new List<(int Container, int Slot)>(pieces);
        if (!OutfitSets.TryGetPieceIds(setItemId, out var setPieces)) return ordered;

        var manager = InventoryManager.Instance();
        int Column((int Container, int Slot) piece)
        {
            if (manager == null) return int.MaxValue;
            var box = manager->GetInventoryContainer((InventoryType)piece.Container);
            if (box == null || !box->IsLoaded || piece.Slot >= box->Size) return int.MaxValue;
            var item = box->GetInventorySlot(piece.Slot);
            var column = item == null ? -1 : Array.IndexOf(setPieces, item->ItemId);
            return column < 0 ? int.MaxValue : column;
        }

        var columns = new Dictionary<(int, int), int>();
        foreach (var piece in ordered) columns[piece] = Column(piece);
        ordered.Sort((a, b) => columns[a].CompareTo(columns[b]));
        return ordered;
    }

    public bool OutfitHolds(uint setItemId, IReadOnlyCollection<uint> pieceIds)
    {
        var manager = MirageManager.Instance();
        if (manager == null || !OutfitSets.TryGetPieceIds(setItemId, out var setPieces)) return false;

        var ids = manager->PrismBoxItemIds;
        for (var slot = 0; slot < ids.Length; slot++)
        {
            if (ids[slot] != setItemId) continue;
            var stain0 = manager->PrismBoxStain0Ids[slot];
            var stain1 = manager->PrismBoxStain1Ids[slot];
            foreach (var pieceId in pieceIds)
            {
                var column = Array.IndexOf(setPieces, pieceId);
                if (column < 0 || !OutfitSets.IsPieceStored(stain0, stain1, column)) return false;
            }
            return true;
        }
        return false;
    }
}
