using System;
using System.Collections.Generic;
using System.Linq;
using ARealmReorganized.Models;

namespace ARealmReorganized.Automation.Batches;

// Decides which dresser copies are offered for the move to the armoire.
//
// The armoire holds one of each item, so one loose copy per item is offered: an undyed
// one when there is one, since the dye is what a dyed copy is kept for. Pieces folded
// into an outfit are left alone; the outfit already takes a single slot, and pulling a
// piece out of it would free nothing. An undyed copy starts ticked. A copy that a glamour
// plate uses is ticked too, as the player chose, but says so. A copy of a unique item is
// not ticked while the player carries one: the game would refuse it.
public static class DresserToArmoirePlan
{
    // carriedUnique: where the player carries a copy of a unique item, or null.
    public static IReadOnlyList<RestoreCandidate> Candidates(
        IEnumerable<DresserItem> dresserItems, Func<uint, bool> isStorable, IReadOnlySet<uint> plateItemIds,
        Func<uint, string?>? carriedUnique = null)
    {
        var result = new List<RestoreCandidate>();
        var loose = dresserItems.Where(i => !i.IsInOutfit && isStorable(i.ItemId));
        foreach (var copies in loose.GroupBy(i => i.ItemId))
        {
            var offered = copies.OrderBy(IsDyed).ThenBy(c => c.SlotIndex).First();
            var dyed = IsDyed(offered);

            var notes = new List<string>();
            if (dyed) notes.Add("Dyed; the armoire may not keep the dye.");
            if (plateItemIds.Contains(offered.ItemId)) notes.Add("Used in a glamour plate.");
            var carriedIn = carriedUnique?.Invoke(offered.ItemId);
            if (carriedIn != null) notes.Add(UniqueCopy.Note(carriedIn));

            result.Add(new RestoreCandidate(
                offered.ItemId, offered.SlotIndex, offered.Stain0, offered.Stain1,
                SelectedByDefault: !dyed && carriedIn == null, Note: string.Join(" ", notes)));
        }
        return result.OrderBy(c => c.SlotIndex).ToList();
    }

    private static bool IsDyed(DresserItem item) => item.Stain0 != 0 || item.Stain1 != 0;
}
