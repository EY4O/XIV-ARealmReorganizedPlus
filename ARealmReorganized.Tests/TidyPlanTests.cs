using ARealmReorganized.Automation.Batches;

namespace ARealmReorganized.Tests;

public class TidyPlanTests
{
    private static StoreCandidate Carried(uint itemId, int materia = 0, bool inGearSet = false, bool dyed = false) =>
        new(new CarriedItem(itemId, 2, (int)itemId % 100, StoreLocation.Inventory, dyed, materia, false, inGearSet,
                CabinetId: itemId + 5000, StoreKey: itemId + 9000),
            false, "");

    private static RestoreCandidate InDresser(uint itemId, ushort slot, bool ticked, bool dyed = false) =>
        new(itemId, slot, dyed ? (byte)5 : (byte)0, 0, ticked, "");

    private static OutfitCandidate Outfit(uint setItemId, ushort slot, params uint[] pieceIds) =>
        new(setItemId, $"Set {setItemId}", slot,
            pieceIds.Select((id, index) => new OutfitPiece(id, index + 2, false)).ToList(), true, "");

    [Fact]
    public void TheArmoireComesBeforeTheOutfitsAndMateriaBeforeTheArmoire()
    {
        var order = TidyPlan.Order.ToList();

        Assert.True(order.IndexOf(TidyStage.DresserToArmoire) < order.IndexOf(TidyStage.SetsIntoOutfits));
        Assert.True(order.IndexOf(TidyStage.BagsToArmoire) < order.IndexOf(TidyStage.SetsIntoOutfits));
        Assert.True(order.IndexOf(TidyStage.RetrieveMateria) < order.IndexOf(TidyStage.BagsToArmoire));
    }

    [Fact]
    public void CopiesAreDiscardedOnlyAfterTheArmoireHasWhatItCanTake()
    {
        var order = TidyPlan.Order.ToList();

        Assert.True(order.IndexOf(TidyStage.DresserToArmoire) < order.IndexOf(TidyStage.Discard));
        Assert.True(order.IndexOf(TidyStage.BagsToArmoire) < order.IndexOf(TidyStage.Discard));
        Assert.True(order.IndexOf(TidyStage.DuplicatesOut) < order.IndexOf(TidyStage.Discard));
    }

    [Fact]
    public void ThePlanGoesThroughEveryStageOnceAndThenIsDone()
    {
        var plan = new TidyPlan();
        var seen = new List<TidyStage>();

        while (plan.Current is { } stage)
        {
            Assert.Equal(seen.Count + 1, plan.Number);
            seen.Add(stage);
            plan.Advance();
        }

        Assert.Equal(TidyPlan.Order, seen);
        Assert.Equal(seen.Count, plan.Count);
        Assert.Equal(TidyPlan.TidyAllName, plan.Name);
        plan.Advance();
        Assert.Null(plan.Current);
    }

    [Fact]
    public void EveryDresserItemTheArmoireCanTakeIsMovedDyedOrNot()
    {
        var picks = new TidyPlan().TransferPicks([InDresser(101, 1, ticked: true), InDresser(202, 2, ticked: false, dyed: true)]);

        Assert.Equal([101u, 202u], picks.Select(p => p.ItemId));
    }

    [Fact]
    public void EveryOutfitTheArmoireCanReplaceIsTakenApartAfterTheLooseCopies()
    {
        var picks = new TidyPlan().TransferPicks([InDresser(101, 1, ticked: true)], [Outfit(9000, 40, 201, 202)]);

        Assert.Equal([101u, 201u, 202u], picks.Select(p => p.ItemId));
        Assert.Equal([false, true, true], picks.Select(p => p.IsInOutfit));
    }

    [Fact]
    public void TakingDuplicatesOutKeepsToTheScansOwnTicks()
    {
        var picks = new TidyPlan().DuplicatePicks(
            [InDresser(101, 1, ticked: true), InDresser(101, 2, ticked: false), InDresser(202, 3, ticked: false, dyed: true)]);

        Assert.Equal([(ushort)1], picks.Select(p => p.SlotIndex));
    }

    [Fact]
    public void OnlyCopiesThatLoseNothingAreDiscarded()
    {
        var plain = new DiscardCandidate(Carried(101).Item, true, "");
        var dyed = new DiscardCandidate(Carried(202, dyed: true).Item, false, "Dyed.");

        Assert.Equal([101u], new TidyPlan().DiscardPicks([plain, dyed]).Select(p => p.Item.ItemId));
    }

    [Fact]
    public void AnItemTheGameCouldMixUpWithABetterCopyIsNotStored()
    {
        var ambiguous = Carried(101) with { IsAmbiguous = true };

        Assert.Equal([202u], new TidyPlan().StorePicks([ambiguous, Carried(202)]).Select(p => p.Item.ItemId));
    }

    [Fact]
    public void NothingAGearSetUsesIsStoredOrOpenedForMateria()
    {
        var plan = new TidyPlan();
        var carried = new[] { Carried(101), Carried(202, inGearSet: true), Carried(303, materia: 2, inGearSet: true) };

        Assert.Equal([101u], plan.StorePicks(carried).Select(p => p.Item.ItemId));
        Assert.Empty(plan.MateriaPicks(carried));
    }

    [Fact]
    public void AnItemWithMateriaGoesToTheRetrievalStageAndIsNotStoredWhileItHasAny()
    {
        var plan = new TidyPlan();
        var carried = new[] { Carried(101), Carried(202, materia: 1), Carried(303, dyed: true) };

        Assert.Equal([202u], plan.MateriaPicks(carried).Select(p => p.Item.ItemId));
        Assert.Equal([101u, 303u], plan.StorePicks(carried).Select(p => p.Item.ItemId));
    }

    [Fact]
    public void OnceItsMateriaIsOutTheItemIsStored()
    {
        var plan = new TidyPlan();
        var afterRetrieval = new[] { Carried(202, materia: 0) };

        Assert.Empty(plan.MateriaPicks(afterRetrieval));
        Assert.Equal([202u], plan.StorePicks(afterRetrieval).Select(p => p.Item.ItemId));
    }

    [Fact]
    public void EveryStageHasAName()
    {
        var names = TidyPlan.Order.Select(TidyPlan.StageName).ToList();

        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.All(names, name => Assert.False(string.IsNullOrWhiteSpace(name)));
    }

    // ---------------------------------------------------------------- a narrower plan

    private static TidyPlan StoreOwned(params uint[] pieces) =>
        new("Store owned pieces", TidyPlan.IntoArmoire, pieces.ToHashSet());

    [Fact]
    public void ANarrowerPlanHasOnlyItsOwnStagesAndItsOwnName()
    {
        var plan = StoreOwned(101);

        Assert.Equal("Store owned pieces", plan.Name);
        Assert.Equal(3, plan.Count);
        Assert.DoesNotContain(TidyStage.Discard, plan.Stages);
        Assert.DoesNotContain(TidyStage.SetsIntoOutfits, plan.Stages);
        Assert.DoesNotContain(TidyStage.DuplicatesOut, plan.Stages);
    }

    [Fact]
    public void ANarrowerPlanTouchesOnlyTheItemsItNames()
    {
        var plan = StoreOwned(101, 303);

        Assert.Equal([101u], plan.TransferPicks([InDresser(101, 1, true), InDresser(202, 2, true)]).Select(p => p.ItemId));
        Assert.Equal([303u], plan.StorePicks([Carried(303), Carried(404)]).Select(p => p.Item.ItemId));
        Assert.Empty(plan.MateriaPicks([Carried(404, materia: 1)]));
    }

    [Fact]
    public void AnOutfitComesApartAsAWholeWhenOneOfItsPiecesIsWanted()
    {
        var plan = StoreOwned(201);

        var picks = plan.TransferPicks([], [Outfit(9000, 40, 201, 202), Outfit(9100, 41, 301, 302)]);

        Assert.Equal([201u, 202u], picks.Select(p => p.ItemId));
    }

    [Fact]
    public void ANarrowerPlanMakesNoOutfits()
    {
        var sets = new[] { new SetCandidate(9000, "Set", 5, null, 0, [], [], 0, true, "") };

        Assert.Empty(StoreOwned(101).SetPicks(sets));
        Assert.Single(new TidyPlan().SetPicks(sets));
    }
}
