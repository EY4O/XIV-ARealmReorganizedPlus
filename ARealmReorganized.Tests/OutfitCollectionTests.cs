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
    public void OutfitsAreGroupedByTheArmoiresCategory()
    {
        var outfits = Build();

        Assert.Equal(["Artifact Armor", "Seasonal Gear"], outfits.Select(o => o.Category));
        Assert.Equal(["Set 9000", "Set 9200"], outfits.Select(o => o.Name));
    }

    // Three outfits in one category, to see the order inside it.
    private static IReadOnlyList<CollectionOutfit> OneCategory(Func<uint, bool> holds, Func<uint, string?>? whereOwned = null) =>
        OutfitCollection.Build(
            [
                new SetDefinition(9000, [0, 0, 101, 102, 103, 0, 0, 0, 0, 0, 0]),
                new SetDefinition(9100, [0, 0, 201, 202, 203, 0, 0, 0, 0, 0, 0]),
                new SetDefinition(9200, [0, 0, 301, 302, 303, 0, 0, 0, 0, 0, 0]),
            ],
            _ => true, holds, whereOwned ?? (_ => null), id => $"Set {id}", _ => "Artifact Armor");

    [Fact]
    public void InsideACategoryTheOutfitsWithTheFewestMissingPiecesComeFirstAndTheCollectedOnesLast()
    {
        // 9000 is collected, 9100 misses one piece, 9200 misses three.
        var outfits = OneCategory(holds: id => id is 101 or 102 or 103 or 201 or 202);

        Assert.Equal([9100u, 9200u, 9000u], outfits.Select(o => o.SetItemId));
    }

    [Fact]
    public void AnOutfitThatOnlyNeedsStoringComesBeforeOneWithAPieceToFind()
    {
        // 9100 is owned in full outside the armoire; 9000 misses one piece.
        var outfits = OneCategory(
            holds: id => id is 101 or 102,
            whereOwned: id => id is 201 or 202 or 203 ? "your bags" : null);

        Assert.Equal(9100u, outfits[0].SetItemId);
        Assert.True(outfits[0].ReadyToStore);
    }

    [Fact]
    public void ThePiecesOwnedOutsideTheArmoireAreWhatTheBatchesCanStore()
    {
        var outfits = OneCategory(
            holds: id => id == 101,
            whereOwned: id => id is 102 or 201 ? "the dresser" : null);

        Assert.Equal([102u, 201u], OutfitCollection.OwnedNotStored(outfits).Order());
    }

    [Fact]
    public void TheShoppingListHasTheMissingPiecesOfTheWishedOutfitsOnly()
    {
        var outfits = OneCategory(holds: id => id is 101 or 201, whereOwned: id => id == 102 ? "your bags" : null);

        var list = OutfitCollection.ShoppingList(outfits, new HashSet<uint> { 9000 });

        // 101 is in the armoire and 102 is owned, so only 103 is still to get.
        var item = Assert.Single(list);
        Assert.Equal(103u, item.ItemId);
        Assert.Equal(["Set 9000"], item.Outfits);
    }

    [Fact]
    public void APieceSharedByTwoWishedOutfitsIsListedOnceWithBoth()
    {
        var outfits = OutfitCollection.Build(
            [
                new SetDefinition(9000, [0, 0, 101, 500, 0, 0, 0, 0, 0, 0, 0]),
                new SetDefinition(9100, [0, 0, 201, 500, 0, 0, 0, 0, 0, 0, 0]),
            ],
            _ => true, id => id is 101 or 201, _ => null, id => $"Set {id}", _ => "Artifact Armor");

        var item = Assert.Single(OutfitCollection.ShoppingList(outfits, new HashSet<uint> { 9000, 9100 }));

        Assert.Equal(500u, item.ItemId);
        Assert.Equal(["Set 9000", "Set 9100"], item.Outfits);
    }

    [Fact]
    public void AnEmptyWishListGivesAnEmptyShoppingList()
    {
        Assert.Empty(OutfitCollection.ShoppingList(OneCategory(_ => false), new HashSet<uint>()));
    }

    [Fact]
    public void TheExportSaysForEachOutfitWhatIsThereAndWhatIsMissing()
    {
        var outfits = OneCategory(
            holds: id => id is 101 or 102 or 103 or 201,
            whereOwned: id => id == 202 ? "your bags" : null);

        var text = CollectionExport.Text(
            outfits, new HashSet<uint> { 9100 }, id => $"Item {id}",
            id => id == 203 ? ["Quest: The Last Piece"] : [], new DateTime(2026, 11, 27, 21, 30, 0));

        Assert.Contains("A Realm Reorganized+ collection, 2026-11-27 21:30", text);
        Assert.Contains("1 of 3 outfits in the armoire.", text);
        Assert.Contains("== Artifact Armor (1 / 3)", text);
        Assert.Contains("[x] Set 9000", text);
        Assert.Contains("[ ] Set 9100 * - 1 of 3 in the armoire, 1 missing", text);
        Assert.Contains("in the armoire: Item 201", text);
        Assert.Contains("owned, in your bags: Item 202", text);
        Assert.Contains("missing: Item 203", text);
        Assert.Contains("Quest: The Last Piece", text);

        // A collected outfit is one line; its pieces are not listed.
        Assert.DoesNotContain("Item 101", text);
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
