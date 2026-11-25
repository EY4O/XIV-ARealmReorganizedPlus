using System;
using System.Collections.Generic;
using System.Linq;

namespace ARealmReorganized.Automation.Batches;

// Which gear the Grand Company takes in an Expert Delivery. The rule comes from the
// community wikis, not from a recording: the item is a weapon or armour, its icon is
// pink (aetherial), green or blue, and a vendor would buy it. Gear the Calamity Salvager
// sells back, such as most job gear, has no sell value and is not accepted.
public static class ExpertDelivery
{
    private const int Green = 2;
    private const int Blue = 3;
    private const int Aetherial = 7;

    public static bool Accepts(bool isEquipment, int rarity, uint sellPrice) =>
        isEquipment && sellPrice > 0 && rarity is Green or Blue or Aetherial;
}

// One carried copy of an item the armoire already holds, which the player could discard.
public sealed record DiscardCandidate(CarriedItem Item, bool SelectedByDefault, string Note);

// What a scan offers for discarding: the copies that can go, and for each item that must
// stay, why.
public sealed record DiscardOffer(
    IReadOnlyList<DiscardCandidate> Candidates,
    IReadOnlyDictionary<uint, string> Kept);

// Decides which carried copies of an item the armoire already holds are offered for
// discarding.
//
// A discard is permanent, so an item is kept out altogether when it still has a use: the
// Grand Company would take it for seals, or a gear set needs it. Every copy that is
// offered starts ticked, which is the player's choice; what a copy would lose is in its
// note.
public static class ArmoireDiscardPlan
{
    public const string GrandCompanyReason = "the Grand Company accepts it in an Expert Delivery";
    public const string GearSetReason = "a gear set uses it";

    public static DiscardOffer Build(IEnumerable<CarriedItem> heldCopies, Func<uint, bool> grandCompanyAccepts)
    {
        var candidates = new List<DiscardCandidate>();
        var kept = new Dictionary<uint, string>();
        foreach (var copies in heldCopies.GroupBy(c => c.ItemId))
        {
            var reason = grandCompanyAccepts(copies.Key) ? GrandCompanyReason
                : copies.Any(c => c.InGearSet) ? GearSetReason
                : null;
            if (reason != null)
            {
                kept[copies.Key] = reason;
                continue;
            }

            foreach (var copy in copies) candidates.Add(new DiscardCandidate(copy, true, Describe(copy)));
        }

        return new DiscardOffer(
            candidates.OrderBy(c => c.Item.Container).ThenBy(c => c.Item.Slot).ToList(),
            kept);
    }

    private static string Describe(CarriedItem item)
    {
        var notes = new List<string>();
        if (item.MateriaCount > 0) notes.Add("Has melded materia, which is lost.");
        if (item.IsDyed) notes.Add("Dyed; the armoire's copy has no dye.");
        if (item.HasGlamour) notes.Add("Has a glamour cast on it.");
        return string.Join(" ", notes);
    }
}
