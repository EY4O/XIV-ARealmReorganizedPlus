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
        plan.Advance();
        Assert.Null(plan.Current);
    }

    [Fact]
    public void EveryDresserItemTheArmoireCanTakeIsMovedDyedOrNot()
    {
        var picks = TidyPlan.TransferPicks([InDresser(101, 1, ticked: true), InDresser(202, 2, ticked: false, dyed: true)]);

        Assert.Equal([101u, 202u], picks.Select(p => p.ItemId));
    }

    [Fact]
    public void TakingDuplicatesOutKeepsToTheScansOwnTicks()
    {
        var picks = TidyPlan.DuplicatePicks(
            [InDresser(101, 1, ticked: true), InDresser(101, 2, ticked: false), InDresser(202, 3, ticked: false, dyed: true)]);

        Assert.Equal([(ushort)1], picks.Select(p => p.SlotIndex));
    }

    [Fact]
    public void NothingAGearSetUsesIsStoredOrOpenedForMateria()
    {
        var carried = new[] { Carried(101), Carried(202, inGearSet: true), Carried(303, materia: 2, inGearSet: true) };

        Assert.Equal([101u], TidyPlan.StorePicks(carried).Select(p => p.Item.ItemId));
        Assert.Empty(TidyPlan.MateriaPicks(carried));
    }

    [Fact]
    public void AnItemWithMateriaGoesToTheRetrievalStageAndIsNotStoredWhileItHasAny()
    {
        var carried = new[] { Carried(101), Carried(202, materia: 1), Carried(303, dyed: true) };

        Assert.Equal([202u], TidyPlan.MateriaPicks(carried).Select(p => p.Item.ItemId));
        Assert.Equal([101u, 303u], TidyPlan.StorePicks(carried).Select(p => p.Item.ItemId));
    }

    [Fact]
    public void OnceItsMateriaIsOutTheItemIsStored()
    {
        var afterRetrieval = new[] { Carried(202, materia: 0) };

        Assert.Empty(TidyPlan.MateriaPicks(afterRetrieval));
        Assert.Equal([202u], TidyPlan.StorePicks(afterRetrieval).Select(p => p.Item.ItemId));
    }

    [Fact]
    public void EveryStageHasAName()
    {
        var names = TidyPlan.Order.Select(TidyPlan.Name).ToList();

        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.All(names, name => Assert.False(string.IsNullOrWhiteSpace(name)));
    }
}
