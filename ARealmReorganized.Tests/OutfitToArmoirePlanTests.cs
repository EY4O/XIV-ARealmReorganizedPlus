using ARealmReorganized.Automation.Batches;
using ARealmReorganized.Models;

namespace ARealmReorganized.Tests;

public class OutfitToArmoirePlanTests
{
    // A five-piece set: outfit item 9000, pieces 101 to 105, in the set's own order.
    private static readonly SetDefinition FiveSet = new(9000, [0, 0, 101, 102, 103, 104, 105, 0, 0, 0, 0]);
    private static readonly SetDefinition OtherSet = new(9100, [0, 0, 201, 202, 0, 0, 0, 0, 0, 0, 0]);

    private static DresserItem InOutfit(uint itemId, ushort outfitSlot, uint setItemId = 9000) =>
        new(itemId, outfitSlot, 0, 0, OutfitItemId: setItemId);

    private static DresserItem Loose(uint itemId, ushort slot) => new(itemId, slot, 0, 0);

    private static IReadOnlyList<OutfitCandidate> Plan(
        IEnumerable<DresserItem> dresser,
        Func<uint, bool>? canHold = null,
        Func<uint, bool>? holds = null,
        IReadOnlySet<uint>? plates = null) =>
        OutfitToArmoirePlan.Candidates(
            [FiveSet, OtherSet], dresser, canHold ?? (_ => true), holds ?? (_ => false),
            plates ?? new HashSet<uint>(), id => $"Set {id}");

    [Fact]
    public void AnOutfitWhosePiecesTheArmoireCanAllHoldIsOfferedAndTicked()
    {
        var plan = Plan([InOutfit(101, 40), InOutfit(102, 40), InOutfit(103, 40), InOutfit(104, 40), InOutfit(105, 40)]);

        var outfit = Assert.Single(plan);
        Assert.Equal(9000u, outfit.SetItemId);
        Assert.Equal((ushort)40, outfit.DresserSlot);
        Assert.Equal([101u, 102u, 103u, 104u, 105u], outfit.Pieces.Select(p => p.ItemId));
        Assert.Equal(5, outfit.ToStore);
        Assert.Equal(0, outfit.Spare);
        Assert.True(outfit.SelectedByDefault);
    }

    [Fact]
    public void AnOutfitThatIsNotCompleteIsOfferedToo()
    {
        var outfit = Assert.Single(Plan([InOutfit(102, 40), InOutfit(104, 40)]));

        Assert.Equal([102u, 104u], outfit.Pieces.Select(p => p.ItemId));
    }

    [Fact]
    public void OnePieceTheArmoireCannotHoldKeepsTheOutfitInTheDresser()
    {
        var plan = Plan([InOutfit(101, 40), InOutfit(102, 40), InOutfit(103, 40)], canHold: id => id != 102);

        Assert.Empty(plan);
    }

    [Fact]
    public void APieceTheArmoireAlreadyHoldsComesOutAsASpareCopy()
    {
        var outfit = Assert.Single(Plan([InOutfit(101, 40), InOutfit(102, 40), InOutfit(103, 40)], holds: id => id == 102));

        Assert.Equal(2, outfit.ToStore);
        Assert.Equal(1, outfit.Spare);
        Assert.True(outfit.Pieces.Single(p => p.ItemId == 102).ArmoireHolds);
        Assert.Contains("2 pieces to the armoire", outfit.Note);
        Assert.Contains("1 spare piece", outfit.Note);
        Assert.Contains("discard list", outfit.Note);
    }

    [Fact]
    public void EachPieceKnowsItsPlaceInTheSetsOwnOrder()
    {
        var outfit = Assert.Single(Plan([InOutfit(105, 40), InOutfit(101, 40)]));

        Assert.Equal([(101u, 2), (105u, 6)], outfit.Pieces.Select(p => (p.ItemId, p.Position)));
    }

    [Fact]
    public void LoosePiecesAndOutfitsOfUnknownSetsAreNotOffered()
    {
        var plan = Plan([Loose(101, 1), Loose(102, 2), InOutfit(901, 50, setItemId: 7777)]);

        Assert.Empty(plan);
    }

    [Fact]
    public void EachOutfitIsItsOwnCandidate()
    {
        var plan = Plan([InOutfit(101, 40), InOutfit(102, 40), InOutfit(201, 41, 9100), InOutfit(202, 41, 9100)]);

        Assert.Equal([(9000u, (ushort)40), (9100u, (ushort)41)], plan.Select(c => (c.SetItemId, c.DresserSlot)));
    }

    [Fact]
    public void AnOutfitAGlamourPlateUsesSaysSo()
    {
        var outfit = Assert.Single(Plan([InOutfit(101, 40), InOutfit(102, 40)], plates: new HashSet<uint> { 102 }));

        Assert.Contains("Used in a glamour plate.", outfit.Note);
    }
}
