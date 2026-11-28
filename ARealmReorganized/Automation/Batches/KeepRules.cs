using System.Collections.Generic;
using System.Linq;
using ARealmReorganized.Logic;

namespace ARealmReorganized.Automation.Batches;

// What the keep list locks in each batch's list.
//
// A single item is locked when it is on the list. An outfit comes apart as a whole, and
// a set goes into an outfit as a whole, so one kept piece locks all of it: the batch
// could not leave that one piece where it is.
public static class KeepRules
{
    public static bool Locks(KeepList keep, RestoreCandidate candidate) =>
        keep.Holds(candidate.ItemId) || (candidate.IsInOutfit && keep.Holds(candidate.OutfitItemId));

    public static bool Locks(KeepList keep, StoreCandidate candidate) => keep.Holds(candidate.Item.ItemId);

    public static bool Locks(KeepList keep, DiscardCandidate candidate) => keep.Holds(candidate.Item.ItemId);

    public static bool Locks(KeepList keep, OutfitCandidate outfit) =>
        keep.Holds(outfit.SetItemId) || KeptPiece(keep, outfit) != 0;

    public static bool Locks(KeepList keep, SetCandidate set) =>
        keep.Holds(set.SetItemId) || KeptPiece(keep, set) != 0;

    // The kept piece that locks this outfit, or 0 when no piece of it is kept.
    public static uint KeptPiece(KeepList keep, OutfitCandidate outfit) =>
        keep.FirstHeld(outfit.Pieces.Select(p => p.ItemId));

    // The kept piece that locks this set, or 0 when none of the pieces it would move is kept.
    public static uint KeptPiece(KeepList keep, SetCandidate set) =>
        keep.FirstHeld(PiecesOf(set));

    private static IEnumerable<uint> PiecesOf(SetCandidate set) =>
        set.DresserPieces.Select(p => p.ItemId).Concat(set.BagPieces.Select(p => p.ItemId));
}
