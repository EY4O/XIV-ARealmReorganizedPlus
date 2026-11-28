using ARealmReorganized.Automation.Batches;
using ARealmReorganized.Logic;

namespace ARealmReorganized.Tests;

public class KeepListTests
{
    private static KeepList Keep(params uint[] itemIds) => new(new HashSet<uint>(itemIds));

    private static RestoreCandidate InDresser(uint itemId, ushort slot, bool ticked = true) =>
        new(itemId, slot, 0, 0, ticked, "");

    private static StoreCandidate Carried(uint itemId) =>
        new(new CarriedItem(itemId, 2, (int)itemId % 100, StoreLocation.Inventory, false, 0, false, false,
                CabinetId: itemId + 5000, StoreKey: itemId + 9000),
            true, "");

    private static OutfitCandidate Outfit(uint setItemId, ushort slot, params uint[] pieceIds) =>
        new(setItemId, $"Set {setItemId}", slot,
            pieceIds.Select((id, index) => new OutfitPiece(id, index + 2, false)).ToList(), true, "");

    private static SetCandidate Set(uint setItemId, uint[] dresserPieces, uint[] bagPieces) =>
        new(setItemId, $"Set {setItemId}", 5, null, 0,
            dresserPieces.Select((id, index) => new DresserPiece(id, (ushort)(index + 1), 0, 0)).ToList(),
            bagPieces.Select((id, index) => new BagPiece(id, 0, index, false, 0, false)).ToList(),
            0, true, "");

    // ---------------------------------------------------------------- the list itself

    [Fact]
    public void AToggleAddsAnItemAndASecondToggleRemovesIt()
    {
        var saved = new HashSet<uint>();
        var keep = new KeepList(saved);

        Assert.True(keep.Toggle(100));
        Assert.True(keep.Holds(100));
        Assert.Contains(100u, saved);

        Assert.False(keep.Toggle(100));
        Assert.False(keep.Holds(100));
        Assert.Empty(saved);
    }

    [Fact]
    public void TheFirstKeptItemOfAGroupIsFound()
    {
        var keep = Keep(200, 300);

        Assert.Equal(200u, keep.FirstHeld([100, 200, 300]));
        Assert.Equal(0u, keep.FirstHeld([100, 400]));
    }

    // ---------------------------------------------------------------- what the list locks

    [Fact]
    public void AKeptItemIsLockedInEveryList()
    {
        var keep = Keep(100);

        Assert.True(KeepRules.Locks(keep, InDresser(100, 1)));
        Assert.True(KeepRules.Locks(keep, Carried(100)));
        Assert.True(KeepRules.Locks(keep, new DiscardCandidate(Carried(100).Item, true, "")));
        Assert.False(KeepRules.Locks(keep, InDresser(200, 2)));
        Assert.False(KeepRules.Locks(keep, Carried(200)));
    }

    [Fact]
    public void OneKeptPieceLocksTheWholeOutfit()
    {
        var keep = Keep(102);
        var outfit = Outfit(9000, 4, 101, 102, 103);

        Assert.True(KeepRules.Locks(keep, outfit));
        Assert.Equal(102u, KeepRules.KeptPiece(keep, outfit));
        Assert.False(KeepRules.Locks(keep, Outfit(9001, 5, 201, 202)));
    }

    [Fact]
    public void AKeptOutfitIsLockedAndSoAreItsPiecesWhenTheyAreTakenOut()
    {
        var keep = Keep(9000);
        var outfit = Outfit(9000, 4, 101, 102);

        Assert.True(KeepRules.Locks(keep, outfit));
        Assert.Equal(0u, KeepRules.KeptPiece(keep, outfit));
        Assert.All(OutfitToArmoirePlan.Pieces(outfit), piece => Assert.True(KeepRules.Locks(keep, piece)));
    }

    [Fact]
    public void OneKeptPieceLocksTheSetItWouldGoInto()
    {
        var fromDresser = Set(9000, dresserPieces: [101, 102], bagPieces: [103]);
        var fromBags = Set(9001, dresserPieces: [201], bagPieces: [202, 203]);

        Assert.True(KeepRules.Locks(Keep(102), fromDresser));
        Assert.True(KeepRules.Locks(Keep(203), fromBags));
        Assert.True(KeepRules.Locks(Keep(9000), fromDresser));
        Assert.False(KeepRules.Locks(Keep(999), fromDresser));
    }

    // ---------------------------------------------------------------- the ticks of a list

    private static PickList<RestoreCandidate, ushort> ListOf(KeepList keep, params RestoreCandidate[] candidates)
    {
        var list = new PickList<RestoreCandidate, ushort>(c => c.SlotIndex, c => c.SelectedByDefault, c => KeepRules.Locks(keep, c));
        list.Load(candidates);
        return list;
    }

    [Fact]
    public void ALockedCandidateIsListedButHasNoTickAndIsNotOpen()
    {
        var list = ListOf(Keep(100), InDresser(100, 1), InDresser(200, 2));

        Assert.Equal(2, list.Candidates.Count);
        Assert.Equal([200u], list.Open.Select(c => c.ItemId));
        Assert.False(list.IsPicked(1));
        Assert.Equal([200u], list.Picked.Select(c => c.ItemId));
    }

    [Fact]
    public void ALockedCandidateCannotBeTickedByHandOrByCheckAll()
    {
        var list = ListOf(Keep(100), InDresser(100, 1), InDresser(200, 2, ticked: false));

        list.Set(1, true);
        Assert.False(list.IsPicked(1));

        list.All();
        Assert.Equal([200u], list.Picked.Select(c => c.ItemId));
        Assert.Equal(1, list.Count);

        list.Defaults();
        Assert.Empty(list.Picked);
    }

    [Fact]
    public void ALockThatIsAddedRemovesTheTickAndALockThatIsRemovedGivesTheScansTickBack()
    {
        var keep = Keep();
        var list = ListOf(keep, InDresser(100, 1), InDresser(200, 2, ticked: false), InDresser(300, 3));
        list.Set(2, true);

        keep.Toggle(100);
        keep.Toggle(200);
        list.Relock();

        Assert.Equal([300u], list.Picked.Select(c => c.ItemId));
        Assert.Equal(1, list.Count);

        keep.Toggle(100);
        keep.Toggle(200);
        list.Relock();

        // 100 was ticked by the scan and gets that tick back; 200 was not, and stays without one.
        Assert.Equal([100u, 300u], list.Picked.Select(c => c.ItemId));
    }

    [Fact]
    public void ARelockLeavesTheTicksOfTheOtherCandidatesAsTheyAre()
    {
        var keep = Keep();
        var list = ListOf(keep, InDresser(100, 1), InDresser(200, 2), InDresser(300, 3, ticked: false));
        list.Set(2, false);
        list.Set(3, true);

        keep.Toggle(100);
        list.Relock();

        Assert.Equal([300u], list.Picked.Select(c => c.ItemId));
    }

    // ---------------------------------------------------------------- a plan takes only what is open

    [Fact]
    public void ATidyPlanThatWorksFromTheOpenCandidatesLeavesKeptItemsAlone()
    {
        var keep = Keep(100, 302);
        var loose = ListOf(keep, InDresser(100, 1), InDresser(200, 2));
        var outfits = new PickList<OutfitCandidate, ushort>(c => c.DresserSlot, c => c.SelectedByDefault, c => KeepRules.Locks(keep, c));
        outfits.Load([Outfit(9000, 10, 301, 302), Outfit(9001, 11, 401, 402)]);

        var picks = new TidyPlan().TransferPicks(loose.Open, outfits.Open);

        Assert.Equal([200u, 401u, 402u], picks.Select(p => p.ItemId));
    }
}
