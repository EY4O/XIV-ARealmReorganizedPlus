using System.Collections.Generic;
using System.Linq;

namespace ARealmReorganized.Automation.Batches;

public enum TidyStage
{
    DresserToArmoire,
    RetrieveMateria,
    BagsToArmoire,
    DuplicatesOut,
    Discard,
    SetsIntoOutfits,
}

// One approval for the whole tidy-up: the batches one after another, each working from a
// fresh scan, since what one stage moves is what the next one finds.
//
// The order follows from that. The armoire comes first, because a piece it holds takes no
// dresser slot at all: dresser gear, then carried gear, with materia taken out before the
// armoire would strip it. Only then are spare dresser copies taken out, because by now
// the armoire covers more of them, and carried copies of what the armoire holds offered
// for discarding. What is still loose in the dresser goes into outfits last.
//
// Which items a stage takes is the player's choice, made once: every item its list
// offers, with three exceptions. Taking duplicates out keeps to the scan's own ticks, so
// one copy of each item stays in the dresser. Nothing a gear set uses is stored. An item
// with materia is stored only after the retrieval stage has emptied it.
public sealed class TidyPlan
{
    public static readonly IReadOnlyList<TidyStage> Order =
    [
        TidyStage.DresserToArmoire,
        TidyStage.RetrieveMateria,
        TidyStage.BagsToArmoire,
        TidyStage.DuplicatesOut,
        TidyStage.Discard,
        TidyStage.SetsIntoOutfits,
    ];

    private int index;

    // The stage that is due or under way, or null when every stage is behind.
    public TidyStage? Current => index < Order.Count ? Order[index] : null;

    public int Number => index + 1;
    public int Count => Order.Count;

    public void Advance()
    {
        if (index < Order.Count) index++;
    }

    public static string Name(TidyStage stage) => stage switch
    {
        TidyStage.DresserToArmoire => "Dresser to armoire",
        TidyStage.RetrieveMateria => "Retrieve materia",
        TidyStage.BagsToArmoire => "Bags to armoire",
        TidyStage.DuplicatesOut => "Duplicates out",
        TidyStage.Discard => "Discard copies",
        _ => "Sets into outfits",
    };

    // ---------------------------------------------------------------- what each stage takes

    // Every loose copy the armoire can take, then every outfit it can replace, piece by piece.
    public static IReadOnlyList<RestoreCandidate> TransferPicks(
        IEnumerable<RestoreCandidate> candidates, IEnumerable<OutfitCandidate>? outfits = null) =>
        [.. candidates, .. (outfits ?? []).SelectMany(OutfitToArmoirePlan.Pieces)];

    public static IReadOnlyList<StoreCandidate> MateriaPicks(IEnumerable<StoreCandidate> candidates) =>
        candidates.Where(c => !c.Item.InGearSet && c.Item.MateriaCount > 0).ToList();

    // An item that still has materia here kept it through the retrieval stage, or never
    // had that stage's turn; storing it would destroy the materia, so it stays.
    public static IReadOnlyList<StoreCandidate> StorePicks(IEnumerable<StoreCandidate> candidates) =>
        candidates.Where(c => !c.Item.InGearSet && c.Item.MateriaCount == 0).ToList();

    public static IReadOnlyList<RestoreCandidate> DuplicatePicks(IEnumerable<RestoreCandidate> candidates) =>
        candidates.Where(c => c.SelectedByDefault).ToList();

    public static IReadOnlyList<DiscardCandidate> DiscardPicks(IEnumerable<DiscardCandidate> candidates) =>
        candidates.ToList();

    public static IReadOnlyList<SetCandidate> SetPicks(IEnumerable<SetCandidate> candidates) =>
        candidates.ToList();
}
