using ARealmReorganized.Automation.Batches;
using ARealmReorganized.Automation.Engine;

namespace ARealmReorganized.Tests;

public class TransferPlanTests
{
    private static List<RestoreCandidate> Approved(params ushort[] slots) =>
        slots.Select(slot => new RestoreCandidate(1000u + slot, slot, 0, 0, true, "")).ToList();

    [Fact]
    public void ANewPlanHasEverythingStillInTheDresser()
    {
        var plan = new TransferPlan(Approved(1, 2, 3));

        Assert.Equal(3, plan.Total);
        Assert.Equal(1, plan.Cycle);
        Assert.Equal(3, plan.Remaining.Count);
        Assert.Equal(0, plan.Stored(0));
        Assert.False(plan.IsDone(0));
    }

    [Fact]
    public void WhatADresserRunTookOutLeavesTheListAndTheRestStays()
    {
        var approved = Approved(1, 2, 3, 4, 5);
        var plan = new TransferPlan(approved);

        plan.DresserRunEnded(restored: approved.Take(2), leftOut: []);

        Assert.Equal([3, 4, 5], plan.Remaining.Select(r => (int)r.SlotIndex));
        Assert.Equal(2, plan.TakenOut);

        // Still in the bags, so not in the armoire yet.
        Assert.Equal(0, plan.Stored(waitingInBags: 2));
        Assert.Equal(2, plan.Stored(waitingInBags: 0));
        Assert.False(plan.IsDone(0));
    }

    [Fact]
    public void ACopyTheGameWouldNotGiveUpIsNotAskedForAgain()
    {
        var approved = Approved(1, 2, 3);
        var plan = new TransferPlan(approved);

        plan.DresserRunEnded(restored: [approved[0]], leftOut: [approved[1]]);

        Assert.Equal([3], plan.Remaining.Select(r => (int)r.SlotIndex));
        Assert.Equal(1, plan.LeftOut);
        Assert.Equal(1, plan.TakenOut);
    }

    [Fact]
    public void ThePlanIsDoneWhenNothingIsLeftInTheDresserOrTheBags()
    {
        var approved = Approved(1, 2);
        var plan = new TransferPlan(approved);
        plan.DresserRunEnded(approved, []);

        Assert.False(plan.IsDone(waitingInBags: 2));
        Assert.True(plan.IsDone(waitingInBags: 0));
        Assert.Equal(2, plan.Stored(0));
    }

    [Fact]
    public void EachFurtherDresserRunCountsAsANewCycle()
    {
        var approved = Approved(1, 2, 3, 4);
        var plan = new TransferPlan(approved);

        plan.DresserRunEnded(approved.Take(2), []);
        plan.NextCycleStarted();
        plan.DresserRunEnded(approved.Skip(2), []);

        Assert.Equal(2, plan.Cycle);
        Assert.Empty(plan.Remaining);
        Assert.Equal(4, plan.TakenOut);
    }

    [Fact]
    public void ARunThatMovedNothingChangesNothing()
    {
        var plan = new TransferPlan(Approved(1, 2));

        plan.DresserRunEnded([], []);

        Assert.Equal(2, plan.Remaining.Count);
        Assert.Equal(0, plan.TakenOut);
    }

    // The plan is fed by the batch's own lists, so those have to tell the three cases
    // apart: taken out, kept by the game, and held back only for room.
    [Fact]
    public void TheBatchReportsWhatItTookOutAndWhatTheGameKeptButNotWhatLackedRoom()
    {
        var game = new Game { Free = 7, Reserve = 5 };
        var approved = Approved(1, 2, 3, 4, 5);
        foreach (var pick in approved) game.Dresser[pick.SlotIndex] = pick.ItemId;
        game.CarriedUniques.Add(1002);

        var halt = new HaltSwitch();
        var time = TimeSpan.Zero;
        var batch = new DresserRestoreBatch(game, new ActionPacer(halt, () => 1000, () => time), new ActionLog());
        var runner = new TaskRunner(halt);
        runner.Start(batch.Build(approved));
        for (var frame = 0; frame < 300 && runner.Running; frame++)
        {
            runner.Tick();
            time += TimeSpan.FromSeconds(1);
        }

        // Slot 2 is a unique already carried; two fit before the bags reach their limit.
        Assert.Equal([1, 3], batch.Restored.Select(r => (int)r.SlotIndex));
        Assert.Equal([2], batch.LeftOut.Select(r => (int)r.SlotIndex));

        var plan = new TransferPlan(approved);
        plan.DresserRunEnded(batch.Restored, batch.LeftOut);
        Assert.Equal([4, 5], plan.Remaining.Select(r => (int)r.SlotIndex));
    }

    private sealed class Game : IDresserActions
    {
        public readonly Dictionary<ushort, uint> Dresser = new();
        public readonly HashSet<uint> CarriedUniques = [];
        public int Free;
        public int Reserve;

        public bool IsDresserOpen => true;
        public bool SlotHolds(ushort slot, uint itemId, byte stain0, byte stain1) =>
            Dresser.TryGetValue(slot, out var held) && held == itemId;
        public RestoreRoom RoomFor(uint itemId) => new(Free, Reserve, "your inventory");
        public bool IsUnique(uint itemId) => CarriedUniques.Contains(itemId);
        public bool AlreadyCarriesUnique(uint itemId) => CarriedUniques.Contains(itemId);
        public bool Restore(ushort slot)
        {
            Dresser.Remove(slot);
            Free--;
            return true;
        }
        public string ItemName(uint itemId) => $"Item {itemId}";
        public string OtherCopies(uint itemId, ushort dresserSlot) => OtherCopiesText;
        public string OtherCopiesText = "";
    }
}
