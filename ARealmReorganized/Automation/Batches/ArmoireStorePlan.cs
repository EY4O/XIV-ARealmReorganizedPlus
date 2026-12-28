using System.Collections.Generic;
using System.Linq;

namespace ARealmReorganized.Automation.Batches;

// The entries of the armoire window's own location list, in the order the game shows them.
// The numbers are what the window sends when one is chosen.
public enum StoreLocation
{
    Inventory = 0,
    ArmouryWeapons = 1,
    ArmouryHeadBodyHands = 2,
    ArmouryLegsFeet = 3,
    ArmouryNeckEars = 4,
    ArmouryWristsRing = 5,
}

// What tells one copy of an item from another copy of the same item: the exact dyes, the
// glamour cast on it, the materia in it, and its quality. Two copies with equal details
// are the same thing to the player, whichever of them moves.
public readonly record struct CopyDetails(
    byte Stain0, byte Stain1, uint GlamourId, string? Materia, bool IsHighQuality);

// One carried copy of an item the armoire can take, as the game shows it at scan time.
// StoreKey is the number the armoire window sends for the item when its row is clicked.
public sealed record CarriedItem(
    uint ItemId,
    int Container,
    int Slot,
    StoreLocation Location,
    bool IsDyed,
    int MateriaCount,
    bool HasGlamour,
    bool InGearSet,
    uint CabinetId,
    uint StoreKey,
    CopyDetails Details = default)
{
    // Stable for one scan: which bag slot this is.
    public int Key => Container * 1000 + Slot;

    // Storing a safe copy costs the player nothing they would miss.
    public bool IsSafe => !IsDyed && MateriaCount == 0 && !HasGlamour && !InGearSet;

    // True when the two copies would lose the same things, so it does not matter which
    // of them the game takes.
    public bool LooksLike(CarriedItem other) =>
        ItemId == other.ItemId && IsDyed == other.IsDyed && MateriaCount == other.MateriaCount
        && HasGlamour == other.HasGlamour && Details == other.Details;

    // True for another copy, in the same place of the armoire window, that would lose
    // something this one does not have. The window is told the item and the place, not the
    // bag slot, so the game could take that copy instead of this one.
    public bool HasRiskyTwin(IEnumerable<CarriedItem> carried) => carried.Any(c =>
        c.CabinetId == CabinetId && c.Location == Location && c.Key != Key && !c.IsSafe && !c.LooksLike(this));
}

// IsAmbiguous: another carried copy in the same place would lose more than this one, and
// the game decides which of the two it stores.
public sealed record StoreCandidate(CarriedItem Item, bool SelectedByDefault, string Note, bool IsAmbiguous = false);

// Decides which carried copies are offered for the armoire, and which start ticked.
//
// The armoire holds one of each item, so only one copy per item is offered: a safe one
// when there is one, and one that no other copy in the same place can be mistaken for.
// A copy starts ticked only when storing it loses nothing and the game can take no other
// copy for it. Materia is the one loss the game spells out, so that note comes first.
public static class ArmoireStorePlan
{
    public const string AmbiguousNote =
        "Another copy in the same place has materia, a dye or a glamour, and the game chooses which one it stores.";

    public static IReadOnlyList<StoreCandidate> Candidates(IEnumerable<CarriedItem> carried)
    {
        var result = new List<StoreCandidate>();
        foreach (var copies in carried.GroupBy(c => c.CabinetId))
        {
            var all = copies.ToList();
            var offered = all
                .OrderByDescending(c => c.IsSafe)
                .ThenBy(c => c.HasRiskyTwin(all))
                .ThenBy(c => c.MateriaCount)
                .ThenBy(c => c.IsDyed)
                .ThenBy(c => c.HasGlamour)
                .ThenBy(c => c.Location)
                .ThenBy(c => c.Container)
                .ThenBy(c => c.Slot)
                .First();
            var ambiguous = offered.HasRiskyTwin(all);
            result.Add(new StoreCandidate(offered, offered.IsSafe && !ambiguous, Describe(offered, ambiguous), ambiguous));
        }

        // In the armoire window's own order, so a batch changes location as few times as it can.
        return result
            .OrderBy(c => c.Item.Location)
            .ThenBy(c => c.Item.Container)
            .ThenBy(c => c.Item.Slot)
            .ToList();
    }

    // Why the second half of a dresser to armoire move leaves this item in the bags, or null
    // when it stores it. The player approved the dresser's copy, which has no materia and no
    // glamour; what is not certain to be that copy, or what a gear set needs, does not go.
    public static string? StaysInBags(StoreCandidate candidate) =>
        candidate.Item.InGearSet ? "A gear set uses this item."
        : candidate.Item.MateriaCount > 0 ? "The copy in your bags has materia, which the armoire would remove."
        : candidate.Item.HasGlamour ? "The copy in your bags has a glamour, which the armoire would remove."
        : candidate.IsAmbiguous ? AmbiguousNote
        : null;

    private static string Describe(CarriedItem item, bool ambiguous)
    {
        var notes = new List<string>();
        if (item.MateriaCount > 0) notes.Add("Has melded materia, which the armoire removes.");
        if (item.InGearSet) notes.Add("Part of a gear set.");
        if (item.IsDyed) notes.Add("Dyed; the armoire may not keep the dye.");
        if (item.HasGlamour) notes.Add("Has a glamour cast on it, which may be lost.");
        if (ambiguous) notes.Add(AmbiguousNote);
        return string.Join(" ", notes);
    }
}
