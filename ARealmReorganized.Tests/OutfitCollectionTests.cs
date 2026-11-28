using ARealmReorganized.Automation.Batches;
using ARealmReorganized.Logic;

namespace ARealmReorganized.Tests;

public class OutfitCollectionTests
{
    // Three sets: one the armoire can hold in full, one with a piece it cannot hold, and
    // one more it can hold, in another category.
    private static readonly SetDefinition Job = new(9000, [0, 0, 101, 102, 103, 0, 0, 0, 0, 0, 0]);
    private static readonly SetDefinition Dungeon = new(9100, [0, 0, 201, 202, 0, 0, 0, 0, 0, 0, 0]);
    private static readonly SetDefinition Seasonal = new(9200, [0, 0, 301, 302, 0, 0, 0, 0, 0, 0, 0]);

    private static IReadOnlyList<CollectionOutfit> Build(
        Func<uint, bool>? holds = null, Func<uint, string?>? whereOwned = null) =>
        OutfitCollection.Build(
            [Seasonal, Dungeon, Job],
            armoireCanHold: id => id != 202,
            armoireHolds: holds ?? (_ => false),
            whereOwned: whereOwned ?? (_ => null),
            nameOf: id => $"Set {id}",
            categoryOf: id => id < 300 ? "Artifact Armor" : "Seasonal Gear");

    [Fact]
    public void OnlyOutfitsTheArmoireCanHoldInFullAreListed()
    {
        var outfits = Build();

        Assert.Equal([9000u, 9200u], outfits.Select(o => o.SetItemId));
    }

    [Fact]
    public void ThePiecesKeepTheSetsOwnOrder()
    {
        var job = Build().Single(o => o.SetItemId == 9000);

        Assert.Equal([101u, 102u, 103u], job.Pieces.Select(p => p.ItemId));
    }

    [Fact]
    public void AnOutfitIsCollectedOnlyWhenTheArmoireHoldsEveryPiece()
    {
        var all = Build(holds: id => id is 101 or 102 or 103).Single(o => o.SetItemId == 9000);
        var most = Build(holds: id => id is 101 or 102).Single(o => o.SetItemId == 9000);

        Assert.True(all.Collected);
        Assert.Equal(3, all.InArmoire);
        Assert.False(most.Collected);
        Assert.Equal(2, most.InArmoire);
        Assert.Equal(1, most.Missing);
    }

    [Fact]
    public void APieceOwnedSomewhereElseIsNotCollectedButSaysWhereItIs()
    {
        var job = Build(
            holds: id => id == 101,
            whereOwned: id => id == 102 ? "the dresser" : id == 103 ? "your bags" : null)
            .Single(o => o.SetItemId == 9000);

        Assert.False(job.Collected);
        Assert.True(job.ReadyToStore);
        Assert.Equal(2, job.OwnedElsewhere);
        Assert.Equal(0, job.Missing);
        var inDresser = job.Pieces.Single(p => p.ItemId == 102);
        Assert.Equal(PieceState.OwnedElsewhere, inDresser.State);
        Assert.Equal("the dresser", inDresser.Where);
    }

    [Fact]
    public void ThePieceInTheArmoireCountsAsCollectedEvenWhenAnotherCopyIsOwned()
    {
        var job = Build(holds: id => id == 101, whereOwned: id => id == 101 ? "your bags" : null)
            .Single(o => o.SetItemId == 9000);

        Assert.Equal(PieceState.InArmoire, job.Pieces.Single(p => p.ItemId == 101).State);
    }

    [Fact]
    public void AnOutfitWithAMissingPieceIsNotReadyToStore()
    {
        var job = Build(whereOwned: id => id == 101 ? "your bags" : null).Single(o => o.SetItemId == 9000);

        Assert.False(job.ReadyToStore);
        Assert.Equal(2, job.Missing);
    }

    [Fact]
    public void ACollectedOutfitIsNotReadyToStore()
    {
        var job = Build(holds: _ => true).Single(o => o.SetItemId == 9000);

        Assert.True(job.Collected);
        Assert.False(job.ReadyToStore);
    }

    [Fact]
    public void OutfitsAreGroupedByTheArmoiresCategoryThenByName()
    {
        var outfits = Build();

        Assert.Equal(["Artifact Armor", "Seasonal Gear"], outfits.Select(o => o.Category));
        Assert.Equal(["Set 9000", "Set 9200"], outfits.Select(o => o.Name));
    }

    [Fact]
    public void ASetWithNoPiecesIsNotListed()
    {
        var outfits = OutfitCollection.Build(
            [new SetDefinition(9300, [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0])],
            _ => true, _ => false, _ => null, id => $"Set {id}", _ => "");

        Assert.Empty(outfits);
    }
}
