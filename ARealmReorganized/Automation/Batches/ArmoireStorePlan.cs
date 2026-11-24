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
    uint StoreKey)
{
    // Stable for one scan: which bag slot this is.
    public int Key => Container * 1000 + Slot;

    // Storing a safe copy costs the player nothing they would miss.
    public bool IsSafe => !IsDyed && MateriaCount == 0 && !HasGlamour && !InGearSet;
}

public sealed record StoreCandidate(CarriedItem Item, bool SelectedByDefault, string Note);

// Decides which carried copies are offered for the armoire, and which start ticked.
//
// The armoire holds one of each item, so only one copy per item is offered: a safe one
// when there is one. A copy starts ticked only when storing it loses nothing. Materia is
// the one loss the game spells out, so that note comes first.
public static class ArmoireStorePlan
{
    public static IReadOnlyList<StoreCandidate> Candidates(IEnumerable<CarriedItem> carried)
    {
        var result = new List<StoreCandidate>();
        foreach (var copies in carried.GroupBy(c => c.CabinetId))
        {
            var offered = copies
                .OrderByDescending(c => c.IsSafe)
                .ThenBy(c => c.MateriaCount)
                .ThenBy(c => c.Location)
                .ThenBy(c => c.Container)
                .ThenBy(c => c.Slot)
                .First();
            result.Add(new StoreCandidate(offered, offered.IsSafe, Describe(offered)));
        }

        // In the armoire window's own order, so a batch changes location as few times as it can.
        return result
            .OrderBy(c => c.Item.Location)
            .ThenBy(c => c.Item.Container)
            .ThenBy(c => c.Item.Slot)
            .ToList();
    }

    private static string Describe(CarriedItem item)
    {
        var notes = new List<string>();
        if (item.MateriaCount > 0) notes.Add("Has melded materia, which the armoire removes.");
        if (item.InGearSet) notes.Add("Part of a gear set.");
        if (item.IsDyed) notes.Add("Dyed; the armoire may not keep the dye.");
        if (item.HasGlamour) notes.Add("Has a glamour cast on it, which may be lost.");
        return string.Join(" ", notes);
    }
}
