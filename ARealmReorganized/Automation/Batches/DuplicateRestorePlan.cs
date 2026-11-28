using System;
using System.Collections.Generic;
using System.Linq;
using ARealmReorganized.Logic;

namespace ARealmReorganized.Automation.Batches;

// One dresser copy that the player could take out, and whether it starts ticked. Mostly a
// loose copy in a slot of its own. It can also be a piece folded into an outfit: then
// SlotIndex is the outfit's slot, OutfitItemId is the outfit, and OutfitPosition is where
// the piece sits in the set's own list of pieces, which is how the game tells them apart.
public sealed record RestoreCandidate(
    uint ItemId,
    ushort SlotIndex,
    byte Stain0,
    byte Stain1,
    bool SelectedByDefault,
    string Note,
    uint OutfitItemId = 0,
    int OutfitPosition = -1)
{
    public bool IsDyed => Stain0 != 0 || Stain1 != 0;

    public bool IsInOutfit => OutfitItemId != 0;

    // What tells one copy from another: the pieces of an outfit share its slot.
    public (ushort Slot, int Position) Key => (SlotIndex, OutfitPosition);
}

// What a row says about a unique item that the player also carries. The game does not
// give up the dresser copy of such an item, so the scan says so before a batch asks.
public static class UniqueCopy
{
    public static string Note(string place) =>
        $"Unique item, and you carry a copy in {place}. The game keeps this copy in the dresser while you do.";
}

// Decides which dresser copies of a duplicated item are worth taking out.
//
// Only loose copies are offered; a piece folded into an outfit stays where it is. A dyed
// copy is never ticked by default, since the dye is the reason to keep it. An undyed copy
// is ticked when something else already covers the item: the armoire, a dyed copy, an
// outfit, or an earlier undyed copy. No copy of a unique item is ticked while the player
// carries one: the game would refuse it.
public static class DuplicateRestorePlan
{
    // carriedUnique: where the player carries a copy of a unique item, or null.
    public static IReadOnlyList<RestoreCandidate> Candidates(
        DuplicateDetection.Result duplicates, Func<uint, string?>? carriedUnique = null)
    {
        var result = new List<RestoreCandidate>();
        foreach (var item in duplicates.ArmoireRedundant.Concat(duplicates.MultipleCopies))
            AddCandidates(result, item, carriedUnique?.Invoke(item.ItemId));
        return result;
    }

    private static void AddCandidates(
        List<RestoreCandidate> result, DuplicateDetection.DuplicatedItem item, string? carriedIn)
    {
        var loose = item.DresserCopies.Where(c => !c.IsInOutfit).OrderBy(c => c.SlotIndex).ToList();
        if (loose.Count == 0) return;

        if (carriedIn != null)
        {
            foreach (var copy in loose)
                result.Add(Candidate(item.ItemId, copy.SlotIndex, copy.Stain0, copy.Stain1, false, UniqueCopy.Note(carriedIn)));
            return;
        }

        var inOutfit = item.DresserCopies.Any(c => c.IsInOutfit);
        var hasDyedCopy = loose.Any(c => c.Stain0 != 0 || c.Stain1 != 0);
        var undyedSeen = 0;

        foreach (var copy in loose)
        {
            if (copy.Stain0 != 0 || copy.Stain1 != 0)
            {
                result.Add(Candidate(item.ItemId, copy.SlotIndex, copy.Stain0, copy.Stain1, false, "Dyed copy, kept by default."));
                continue;
            }

            var note = item.InArmoire ? "The armoire already holds this item."
                : hasDyedCopy ? "A dyed copy stays in the dresser."
                : inOutfit ? "An outfit in the dresser already holds this piece."
                : undyedSeen > 0 ? "Another copy stays in the dresser."
                : null;
            undyedSeen++;
            result.Add(Candidate(
                item.ItemId, copy.SlotIndex, 0, 0, note != null,
                note ?? "The only dresser copy, kept by default."));
        }
    }

    private static RestoreCandidate Candidate(
        uint itemId, ushort slot, byte stain0, byte stain1, bool selected, string note) =>
        new(itemId, slot, stain0, stain1, selected, note);
}
