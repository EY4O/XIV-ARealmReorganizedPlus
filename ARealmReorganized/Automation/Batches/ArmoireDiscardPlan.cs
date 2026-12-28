using System;
using System.Collections.Generic;
using System.Linq;

namespace ARealmReorganized.Automation.Batches;

// Which gear the Grand Company might take in an Expert Delivery, drawn wide on purpose.
//
// The community wikis give the game's rule as: a weapon or armour, with a pink, green or
// blue icon, that a vendor would buy. That rule was never checked against the game, and a
// discard cannot be undone, so the plugin does not lean on the icon colour: any gear a
// vendor would buy counts. That can only keep more than the game would take, never less.
// Gear the Calamity Salvager sells back, such as most job gear, has no sell value, so it
// is not kept by this.
public static class ExpertDelivery
{
    public static bool MayAccept(bool isEquipment, uint sellPrice) => isEquipment && sellPrice > 0;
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
// Grand Company might take it for seals, or a gear set needs it. A plain copy starts
// ticked. A copy with materia, a dye or a glamour is offered too, with what it would lose
// in its note, but only the player ticks it: the armoire's copy has none of those.
public static class ArmoireDiscardPlan
{
    public const string GrandCompanyReason = "it has a sell value, so the Grand Company may take it in an Expert Delivery";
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

            foreach (var copy in copies) candidates.Add(new DiscardCandidate(copy, copy.IsSafe, Describe(copy)));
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
