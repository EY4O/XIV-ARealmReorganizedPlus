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

// One approval for several batches: the batches one after another, each working from a
// fresh scan, since what one stage moves is what the next one finds.
//
// "Tidy all" is every stage, in an order that follows from that. The armoire comes
// first, because a piece it holds takes no dresser slot at all: dresser gear, then
// carried gear, with materia taken out before the armoire would strip it. Only then are
// spare dresser copies taken out, because by now the armoire covers more of them, and
// carried copies of what the armoire holds offered for discarding. What is still loose in
// the dresser goes into outfits last.
//
// A plan can also be narrower: fewer stages, and only certain items. The collection's
// "store owned pieces" is the three armoire stages for the pieces it names.
//
// Which items a stage takes is the player's choice, made once: every item its list
// offers, with these exceptions. Taking duplicates out and discarding keep to the scan's
// own ticks, so one copy of each item stays in the dresser, and no copy with materia, a
// dye or a glamour is discarded. Nothing a gear set uses is taken out of the dresser or
// stored. An item with materia is stored only after the retrieval stage has emptied it,
// and not at all while the game could take a more valuable copy in its place.
public sealed class TidyPlan
{
    public const string TidyAllName = "Tidy all";

    public static readonly IReadOnlyList<TidyStage> Order =
    [
        TidyStage.DresserToArmoire,
        TidyStage.RetrieveMateria,
        TidyStage.BagsToArmoire,
        TidyStage.DuplicatesOut,
        TidyStage.Discard,
        TidyStage.SetsIntoOutfits,
    ];

    // The stages that put things into the armoire, and nothing else.
    public static readonly IReadOnlyList<TidyStage> IntoArmoire =
    [
        TidyStage.DresserToArmoire,
        TidyStage.RetrieveMateria,
        TidyStage.BagsToArmoire,
    ];

    private readonly IReadOnlySet<uint>? onlyItems;
    private int index;

    // onlyItems: when given, the plan touches these items and no others.
    public TidyPlan(string name = TidyAllName, IReadOnlyList<TidyStage>? stages = null, IReadOnlySet<uint>? onlyItems = null)
    {
        Name = name;
        Stages = stages ?? Order;
        this.onlyItems = onlyItems;
    }

    public string Name { get; }
    public IReadOnlyList<TidyStage> Stages { get; }

    // The stage that is due or under way, or null when every stage is behind.
    public TidyStage? Current => index < Stages.Count ? Stages[index] : null;

    public int Number => index + 1;
    public int Count => Stages.Count;

    public void Advance()
    {
        if (index < Stages.Count) index++;
    }

    public bool Wants(uint itemId) => onlyItems == null || onlyItems.Contains(itemId);

    public static string StageName(TidyStage stage) => stage switch
    {
        TidyStage.DresserToArmoire => "Dresser to armoire",
        TidyStage.RetrieveMateria => "Retrieve materia",
        TidyStage.BagsToArmoire => "Bags to armoire",
        TidyStage.DuplicatesOut => "Duplicates out",
        TidyStage.Discard => "Discard copies",
        _ => "Sets into outfits",
    };

    // ---------------------------------------------------------------- what each stage takes

    // Every loose copy the armoire can take, then every outfit it can replace, piece by
    // piece. An outfit comes apart as a whole, so one wanted piece brings the others.
    public IReadOnlyList<RestoreCandidate> TransferPicks(
        IEnumerable<RestoreCandidate> candidates, IEnumerable<OutfitCandidate>? outfits = null) =>
    [
        .. candidates.Where(c => Wants(c.ItemId)),
        .. (outfits ?? []).Where(o => o.Pieces.Any(p => Wants(p.ItemId))).SelectMany(OutfitToArmoirePlan.Pieces),
    ];

    public IReadOnlyList<StoreCandidate> MateriaPicks(IEnumerable<StoreCandidate> candidates) =>
        candidates.Where(c => Wants(c.Item.ItemId) && !c.Item.InGearSet && c.Item.MateriaCount > 0).ToList();

    // An item that still has materia here kept it through the retrieval stage, or never
    // had that stage's turn; storing it would destroy the materia, so it stays.
    public IReadOnlyList<StoreCandidate> StorePicks(IEnumerable<StoreCandidate> candidates) =>
        candidates.Where(c => Wants(c.Item.ItemId) && !c.Item.InGearSet && c.Item.MateriaCount == 0 && !c.IsAmbiguous).ToList();

    public IReadOnlyList<RestoreCandidate> DuplicatePicks(IEnumerable<RestoreCandidate> candidates) =>
        candidates.Where(c => Wants(c.ItemId) && c.SelectedByDefault).ToList();

    public IReadOnlyList<DiscardCandidate> DiscardPicks(IEnumerable<DiscardCandidate> candidates) =>
        candidates.Where(c => Wants(c.Item.ItemId) && c.SelectedByDefault).ToList();

    public IReadOnlyList<SetCandidate> SetPicks(IEnumerable<SetCandidate> candidates) =>
        onlyItems == null ? candidates.ToList() : [];
}
