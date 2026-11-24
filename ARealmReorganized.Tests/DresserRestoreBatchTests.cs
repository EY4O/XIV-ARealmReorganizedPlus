using ARealmReorganized.Automation.Batches;
using ARealmReorganized.Automation.Engine;
using ARealmReorganized.Logic;
using ARealmReorganized.Models;

namespace ARealmReorganized.Tests;

public class DuplicateRestorePlanTests
{
    private static DuplicateDetection.DuplicatedItem Item(uint itemId, bool inArmoire, params DresserItem[] dresserCopies) =>
        new()
        {
            ItemId = itemId,
            InArmoire = inArmoire,
            DresserCopies = dresserCopies,
            BagCopies = new Dictionary<InventorySource, int>(),
            RetainerCopies = [],
            TotalCopies = dresserCopies.Length,
        };

    private static DuplicateDetection.Result Result(
        DuplicateDetection.DuplicatedItem[]? redundant = null, DuplicateDetection.DuplicatedItem[]? multiple = null) =>
        new() { ArmoireRedundant = redundant ?? [], MultipleCopies = multiple ?? [] };

    private static DresserItem Loose(uint itemId, ushort slot, byte stain0 = 0, byte stain1 = 0) =>
        new(itemId, slot, stain0, stain1);

    [Fact]
    public void AnUndyedCopyTheArmoireAlreadyHoldsIsTicked()
    {
        var plan = DuplicateRestorePlan.Candidates(Result(redundant: [Item(100, true, Loose(100, 7))]));

        var candidate = Assert.Single(plan);
        Assert.Equal((ushort)7, candidate.SlotIndex);
        Assert.True(candidate.SelectedByDefault);
    }

    [Fact]
    public void TwoUndyedCopiesKeepTheFirstAndTickTheRest()
    {
        var plan = DuplicateRestorePlan.Candidates(
            Result(multiple: [Item(100, false, Loose(100, 9), Loose(100, 3), Loose(100, 5))]));

        Assert.Equal([3, 5, 9], plan.Select(c => (int)c.SlotIndex));
        Assert.Equal([false, true, true], plan.Select(c => c.SelectedByDefault));
    }

    [Fact]
    public void ADyedCopyIsNeverTickedAndCoversTheUndyedOnes()
    {
        var plan = DuplicateRestorePlan.Candidates(
            Result(multiple: [Item(100, false, Loose(100, 1), Loose(100, 2, stain0: 12), Loose(100, 3, stain1: 4))]));

        Assert.Equal([true, false, false], plan.Select(c => c.SelectedByDefault));
        Assert.Equal([false, true, true], plan.Select(c => c.IsDyed));
    }

    [Fact]
    public void ADyedCopyStaysEvenWhenTheArmoireHoldsTheItem()
    {
        var plan = DuplicateRestorePlan.Candidates(
            Result(multiple: [Item(100, true, Loose(100, 1, stain0: 12), Loose(100, 2))]));

        Assert.Equal([false, true], plan.Select(c => c.SelectedByDefault));
    }

    [Fact]
    public void AnOutfitPieceIsNotOfferedButCoversALooseCopy()
    {
        var inOutfit = new DresserItem(100, 20, 0, 0, OutfitItemId: 9000);
        var plan = DuplicateRestorePlan.Candidates(Result(multiple: [Item(100, false, inOutfit, Loose(100, 4))]));

        var candidate = Assert.Single(plan);
        Assert.Equal((ushort)4, candidate.SlotIndex);
        Assert.True(candidate.SelectedByDefault);
    }

    [Fact]
    public void TheOnlyDresserCopyOfAnItemOwnedElsewhereIsOfferedButNotTicked()
    {
        var item = new DuplicateDetection.DuplicatedItem
        {
            ItemId = 100,
            InArmoire = false,
            DresserCopies = [Loose(100, 4)],
            BagCopies = new Dictionary<InventorySource, int> { [InventorySource.Inventory] = 1 },
            RetainerCopies = [],
            TotalCopies = 2,
        };

        var candidate = Assert.Single(DuplicateRestorePlan.Candidates(Result(multiple: [item])));
        Assert.False(candidate.SelectedByDefault);
    }

    [Fact]
    public void AnItemWithNothingLooseInTheDresserOffersNothing()
    {
        var inOutfit = new DresserItem(100, 20, 0, 0, OutfitItemId: 9000);

        Assert.Empty(DuplicateRestorePlan.Candidates(Result(multiple: [Item(100, false, inOutfit)])));
        Assert.Empty(DuplicateRestorePlan.Candidates(Result(redundant: [Item(200, true)])));
    }
}

public class DresserRestoreBatchTests
{
    private const int Reserve = 5;

    // A dresser and an inventory that behave like the game's: a restore is refused when
    // full, and the slot only empties once the "server" answers.
    private sealed class FakeGame : IDresserActions
    {
        public readonly Dictionary<ushort, (uint ItemId, byte Stain0, byte Stain1)> Dresser = new();
        public readonly List<ushort> RestoreCalls = [];
        public readonly List<ushort> Pending = [];
        public readonly HashSet<uint> CarriedUniques = [];
        public readonly HashSet<uint> Uniques = [];
        public readonly HashSet<ushort> RefusedSlots = [];

        // Slots the game says no to this many times before it says yes.
        public readonly Dictionary<ushort, int> RefusalsLeft = new();
        public int FreeSlots = 20;
        public bool AnswerAtOnce = true;

        public bool IsDresserOpen { get; set; } = true;

        public bool SlotHolds(ushort slot, uint itemId, byte stain0, byte stain1) =>
            Dresser.TryGetValue(slot, out var held) && held == (itemId, stain0, stain1);

        public RestoreRoom RoomFor(uint itemId) => new(FreeSlots, Reserve, "your inventory");

        public bool IsUnique(uint itemId) => Uniques.Contains(itemId) || CarriedUniques.Contains(itemId);

        public bool AlreadyCarriesUnique(uint itemId) => CarriedUniques.Contains(itemId);

        public bool Restore(ushort slot)
        {
            RestoreCalls.Add(slot);
            if (FreeSlots == 0 || RefusedSlots.Contains(slot)) return false;
            if (RefusalsLeft.GetValueOrDefault(slot) > 0)
            {
                RefusalsLeft[slot]--;
                return false;
            }
            Pending.Add(slot);
            if (AnswerAtOnce) Answer();
            return true;
        }

        public void Answer()
        {
            foreach (var slot in Pending)
            {
                Dresser.Remove(slot);
                FreeSlots--;
            }
            Pending.Clear();
        }

        public string ItemName(uint itemId) => $"Item {itemId}";
        public string OtherCopies(uint itemId, ushort dresserSlot) => OtherCopiesText;
        public string OtherCopiesText = "";
    }

    private sealed class Rig
    {
        public readonly FakeGame Game = new();
        public readonly HaltSwitch Halt = new();
        public readonly ActionLog Log = new();
        public readonly TaskRunner Runner;
        public TimeSpan Time = TimeSpan.Zero;
        public DateTimeOffset Wall = DateTimeOffset.UnixEpoch;

        // One attempt per copy unless a test is about asking again.
        public int MaxAttempts = 1;
        private readonly ActionPacer pacer;

        public Rig()
        {
            pacer = new ActionPacer(Halt, () => 1000, () => Time);
            Runner = new TaskRunner(Halt, () => Wall);
        }

        public List<RestoreCandidate> Stock(params ushort[] slots)
        {
            var picks = new List<RestoreCandidate>();
            foreach (var slot in slots)
            {
                var itemId = 1000u + slot;
                Game.Dresser[slot] = (itemId, 0, 0);
                picks.Add(new RestoreCandidate(itemId, slot, 0, 0, true, ""));
            }
            return picks;
        }

        public void Start(IReadOnlyList<RestoreCandidate> picks) =>
            Runner.Start(new DresserRestoreBatch(Game, pacer, Log, MaxAttempts).Build(picks));

        // Runs frames, one second of game time apiece, until the run ends.
        public void RunToEnd(int maxFrames = 500)
        {
            for (var frame = 0; frame < maxFrames && Runner.Running; frame++)
            {
                Runner.Tick();
                Time += TimeSpan.FromSeconds(1);
                Wall += TimeSpan.FromSeconds(1);
            }
            Assert.False(Runner.Running);
        }

        public IEnumerable<string> Outcomes => Log.Snapshot().Select(e => e.Outcome);
    }

    [Fact]
    public void MovesEveryPickOnceAndConfirmsEach()
    {
        var rig = new Rig();
        var picks = rig.Stock(3, 8, 15);

        rig.Start(picks);
        rig.RunToEnd();

        Assert.Equal([3, 8, 15], rig.Game.RestoreCalls.Select(s => (int)s));
        Assert.Empty(rig.Game.Dresser);
        Assert.False(rig.Halt.IsHalted);
        Assert.Equal("Complete", rig.Runner.Status);
        Assert.Equal(["Sent", "Done", "Sent", "Done", "Sent", "Done", "Batch done"], rig.Outcomes);
        Assert.StartsWith("3 moved to the inventory, 0 skipped, 0 not started.", rig.Log.Snapshot()[^1].Detail);
    }

    [Fact]
    public void TheNextMoveWaitsForTheGameToShowTheLastOneLanded()
    {
        var rig = new Rig();
        rig.Game.AnswerAtOnce = false;
        rig.Start(rig.Stock(3, 8));

        // Plenty of frames and time for the pacer, but the first move has not come back.
        for (var frame = 0; frame < 5; frame++)
        {
            rig.Runner.Tick();
            rig.Time += TimeSpan.FromSeconds(1);
        }
        Assert.Equal([3], rig.Game.RestoreCalls.Select(s => (int)s));

        rig.Game.Answer();
        rig.Runner.Tick();
        rig.Runner.Tick();
        Assert.Equal([3, 8], rig.Game.RestoreCalls.Select(s => (int)s));
    }

    [Fact]
    public void AMoveThatNeverLandsHaltsAndIsNotSentAgain()
    {
        var rig = new Rig();
        rig.Game.AnswerAtOnce = false;
        rig.Start(rig.Stock(3, 8));

        rig.RunToEnd();

        Assert.True(rig.Halt.IsHalted);
        Assert.StartsWith("Failed: Timed out: Confirm Item 1003", rig.Halt.Reason);
        Assert.Equal([3], rig.Game.RestoreCalls.Select(s => (int)s));
    }

    [Fact]
    public void EndsCleanlyWhenTheFreeSlotReserveIsReached()
    {
        var rig = new Rig();
        rig.Game.FreeSlots = Reserve + 2;
        rig.Start(rig.Stock(1, 2, 3, 4));

        rig.RunToEnd();

        Assert.Equal([1, 2], rig.Game.RestoreCalls.Select(s => (int)s));
        Assert.Equal(Reserve, rig.Game.FreeSlots);
        Assert.False(rig.Halt.IsHalted);
        Assert.Equal("Complete", rig.Runner.Status);

        var last = rig.Log.Snapshot()[^1];
        Assert.Equal("Ended early", last.Outcome);
        Assert.Contains("2 moved to the inventory, 0 skipped, 2 not started.", last.Detail);
    }

    [Fact]
    public void MovesNothingWhenTheInventoryIsAlreadyAtTheReserve()
    {
        var rig = new Rig();
        rig.Game.FreeSlots = Reserve;
        rig.Start(rig.Stock(1, 2));

        rig.RunToEnd();

        Assert.Empty(rig.Game.RestoreCalls);
        Assert.False(rig.Halt.IsHalted);
    }

    [Fact]
    public void HaltsWithoutMovingWhenTheDresserIsClosed()
    {
        var rig = new Rig();
        rig.Game.IsDresserOpen = false;
        rig.Start(rig.Stock(1));

        rig.RunToEnd();

        Assert.Empty(rig.Game.RestoreCalls);
        Assert.True(rig.Halt.IsHalted);
        Assert.Contains("The Glamour Dresser was closed", rig.Halt.Reason);
    }

    [Fact]
    public void HaltsWhenTheDresserIsClosedPartWayThrough()
    {
        var rig = new Rig();
        rig.Start(rig.Stock(1, 2, 3));

        rig.Runner.Tick();
        rig.Runner.Tick();
        rig.Game.IsDresserOpen = false;
        rig.RunToEnd();

        Assert.Equal([1], rig.Game.RestoreCalls.Select(s => (int)s));
        Assert.True(rig.Halt.IsHalted);
    }

    [Fact]
    public void HaltsWithoutMovingWhenASlotNoLongerHoldsTheScannedItem()
    {
        var rig = new Rig();
        var picks = rig.Stock(1, 2);
        rig.Game.Dresser[2] = (4242, 0, 0);
        rig.Start(picks);

        rig.RunToEnd();

        Assert.Equal([1], rig.Game.RestoreCalls.Select(s => (int)s));
        Assert.True(rig.Halt.IsHalted);
        Assert.Contains("Dresser slot 2 no longer holds Item 1002", rig.Halt.Reason);
    }

    [Fact]
    public void ADifferentDyeInTheSlotCountsAsADifferentItem()
    {
        var rig = new Rig();
        var picks = rig.Stock(1);
        rig.Game.Dresser[1] = (1001, 12, 0);
        rig.Start(picks);

        rig.RunToEnd();

        Assert.Empty(rig.Game.RestoreCalls);
        Assert.True(rig.Halt.IsHalted);
    }

    [Fact]
    public void SkipsAUniqueItemAlreadyCarriedAndCarriesOn()
    {
        var rig = new Rig();
        var picks = rig.Stock(1, 2);
        rig.Game.CarriedUniques.Add(1001);
        rig.Start(picks);

        rig.RunToEnd();

        Assert.Equal([2], rig.Game.RestoreCalls.Select(s => (int)s));
        Assert.False(rig.Halt.IsHalted);
        Assert.Equal(["Skipped", "Sent", "Done", "Batch done"], rig.Outcomes);
        Assert.StartsWith("1 moved to the inventory, 1 skipped, 0 not started.", rig.Log.Snapshot()[^1].Detail);
    }

    [Fact]
    public void ARefusedUniqueItemStaysInTheDresserAndTheBatchCarriesOn()
    {
        // The game finds a copy somewhere we do not look, such as a retainer.
        var rig = new Rig();
        var picks = rig.Stock(1, 2, 3);
        rig.Game.Uniques.Add(1002);
        rig.Game.RefusedSlots.Add(2);
        rig.Start(picks);

        rig.RunToEnd();

        Assert.Equal([1, 2, 3], rig.Game.RestoreCalls.Select(s => (int)s));
        Assert.Equal([2], rig.Game.Dresser.Keys.Select(s => (int)s));
        Assert.False(rig.Halt.IsHalted);
        Assert.Equal("Complete", rig.Runner.Status);
        Assert.Equal(["Sent", "Done", "Refused", "Sent", "Done", "Batch done"], rig.Outcomes);

        var refusal = rig.Log.Snapshot().Single(e => e.Outcome == "Refused");
        Assert.Equal("Item 1002", refusal.Item);
        Assert.Contains("does not say why", refusal.Detail);
        Assert.Contains("It stays in the dresser.", refusal.Detail);
        Assert.StartsWith(
            "2 moved to the inventory, 1 skipped (1 refused by the game), 0 not started.", rig.Log.Snapshot()[^1].Detail);
    }

    // What the saved logs showed: the same slot refused, then taken a moment later.
    [Fact]
    public void ACopyTheGameRefusesAtFirstIsAskedForAgainAndTaken()
    {
        var rig = new Rig { MaxAttempts = 5 };
        var picks = rig.Stock(1, 2);
        rig.Game.RefusalsLeft[1] = 3;
        rig.Start(picks);

        rig.RunToEnd();

        Assert.Equal([1, 1, 1, 1, 2], rig.Game.RestoreCalls.Select(s => (int)s));
        Assert.Empty(rig.Game.Dresser);
        Assert.False(rig.Halt.IsHalted);
        Assert.Equal(["Sent", "Done", "Sent", "Done", "Batch done"], rig.Outcomes);

        var sent = rig.Log.Snapshot().First(e => e.Outcome == "Sent");
        Assert.EndsWith("on attempt 4.", sent.Detail);
        Assert.StartsWith("2 moved to the inventory, 0 skipped, 0 not started.", rig.Log.Snapshot()[^1].Detail);
    }

    [Fact]
    public void ACopyRefusedOnEveryAttemptIsLeftInTheDresserAndTheBatchCarriesOn()
    {
        var rig = new Rig { MaxAttempts = 5 };
        var picks = rig.Stock(1, 2);
        rig.Game.Uniques.Add(1001);
        rig.Game.RefusedSlots.Add(1);
        rig.Start(picks);

        rig.RunToEnd();

        Assert.Equal([1, 1, 1, 1, 1, 2], rig.Game.RestoreCalls.Select(s => (int)s));
        Assert.Equal([1], rig.Game.Dresser.Keys.Select(s => (int)s));
        Assert.False(rig.Halt.IsHalted);

        var refusal = rig.Log.Snapshot().Single(e => e.Outcome == "Refused");
        Assert.StartsWith("The game refused 5 times to take it out", refusal.Detail);
        Assert.Contains("1 moved to the inventory, 1 skipped (1 refused by the game), 0 not started.", rig.Log.Snapshot()[^1].Detail);
    }

    [Fact]
    public void EveryAttemptWaitsForThePacer()
    {
        var rig = new Rig { MaxAttempts = 5 };
        rig.Game.RefusalsLeft[1] = 2;
        rig.Start(rig.Stock(1));

        // Sixty frames inside one second: one attempt, not a burst of them.
        for (var frame = 0; frame < 60; frame++) rig.Runner.Tick();
        Assert.Single(rig.Game.RestoreCalls);

        rig.Time += TimeSpan.FromSeconds(1);
        for (var frame = 0; frame < 60; frame++) rig.Runner.Tick();
        Assert.Equal(2, rig.Game.RestoreCalls.Count);
    }

    [Fact]
    public void AStopBetweenAttemptsAsksForNothingMore()
    {
        var rig = new Rig { MaxAttempts = 5 };
        rig.Game.RefusedSlots.Add(1);
        rig.Start(rig.Stock(1, 2));

        rig.Runner.Tick();
        rig.Halt.Halt("STOP button");
        rig.Time += TimeSpan.FromMinutes(1);
        rig.RunToEnd();

        Assert.Single(rig.Game.RestoreCalls);
        Assert.Equal("Stopped", rig.Runner.Status);
    }

    // A refusal is only useful to the player if it says where the copy in the way is.
    [Fact]
    public void ARefusedUniqueItemSaysWhereItsOtherCopiesAre()
    {
        var rig = new Rig();
        var picks = rig.Stock(1);
        rig.Game.Uniques.Add(1001);
        rig.Game.RefusedSlots.Add(1);
        rig.Game.OtherCopiesText = "Other copies the plugin knows of: the armoire.";
        rig.Start(picks);

        rig.RunToEnd();

        var refusal = rig.Log.Snapshot().Single(e => e.Outcome == "Refused");
        Assert.Contains("It stays in the dresser.", refusal.Detail);
        Assert.EndsWith("Other copies the plugin knows of: the armoire.", refusal.Detail);
    }

    [Fact]
    public void ACarriedUniqueItemSaysWhereItsOtherCopiesAreToo()
    {
        var rig = new Rig();
        var picks = rig.Stock(1);
        rig.Game.CarriedUniques.Add(1001);
        rig.Game.OtherCopiesText = "Other copies the plugin knows of: your bags.";
        rig.Start(picks);

        rig.RunToEnd();

        var skipped = rig.Log.Snapshot().Single(e => e.Outcome == "Skipped");
        Assert.EndsWith("Other copies the plugin knows of: your bags.", skipped.Detail);
    }

    [Fact]
    public void ARefusedItemIsAskedForOnlyOnce()
    {
        var rig = new Rig();
        var picks = rig.Stock(1);
        rig.Game.RefusedSlots.Add(1);
        rig.Start(picks);

        rig.RunToEnd();

        Assert.Equal([1], rig.Game.RestoreCalls.Select(s => (int)s));
        Assert.False(rig.Halt.IsHalted);
    }

    [Fact]
    public void AnyNumberOfRefusedUniqueItemsDoesNotEndTheBatch()
    {
        var rig = new Rig();
        var picks = rig.Stock(1, 2, 3, 4, 5);
        foreach (var slot in new ushort[] { 1, 2, 3, 4 })
        {
            rig.Game.Uniques.Add(1000u + slot);
            rig.Game.RefusedSlots.Add(slot);
        }
        rig.Start(picks);

        rig.RunToEnd();

        Assert.Equal([1, 2, 3, 4, 5], rig.Game.RestoreCalls.Select(s => (int)s));
        Assert.Equal([1, 2, 3, 4], rig.Game.Dresser.Keys.Order().Select(s => (int)s));
    }

    [Fact]
    public void ThreeRefusalsInARowForLackOfRoomEndTheBatchCleanly()
    {
        // Free bag slots, but the game still has no room: gear headed for a full
        // armoury chest section.
        var rig = new Rig();
        var picks = rig.Stock(1, 2, 3, 4, 5, 6);
        foreach (var slot in new ushort[] { 2, 3, 4, 5, 6 }) rig.Game.RefusedSlots.Add(slot);
        rig.Start(picks);

        rig.RunToEnd();

        Assert.Equal([1, 2, 3, 4], rig.Game.RestoreCalls.Select(s => (int)s));
        Assert.False(rig.Halt.IsHalted);
        Assert.Equal("Complete", rig.Runner.Status);

        var last = rig.Log.Snapshot()[^1];
        Assert.Equal("Ended early", last.Outcome);
        Assert.Contains("The game refused 3 moves in a row for lack of room.", last.Detail);
        Assert.Contains("1 moved to the inventory, 3 skipped (3 refused by the game), 2 not started.", last.Detail);
    }

    [Fact]
    public void ASuccessfulMoveResetsTheCountOfRefusalsInARow()
    {
        var rig = new Rig();
        var picks = rig.Stock(1, 2, 3, 4, 5, 6);
        foreach (var slot in new ushort[] { 1, 2, 4, 5 }) rig.Game.RefusedSlots.Add(slot);
        rig.Start(picks);

        rig.RunToEnd();

        Assert.Equal([1, 2, 3, 4, 5, 6], rig.Game.RestoreCalls.Select(s => (int)s));
        Assert.Equal("Batch done", rig.Log.Snapshot()[^1].Outcome);
    }

    [Fact]
    public void AStopMidBatchSendsNothingMore()
    {
        var rig = new Rig();
        rig.Start(rig.Stock(1, 2, 3));

        rig.Runner.Tick();
        rig.Halt.Halt("STOP button");
        rig.Time += TimeSpan.FromMinutes(1);
        rig.RunToEnd();

        Assert.Equal([1], rig.Game.RestoreCalls.Select(s => (int)s));
        Assert.Equal("Stopped", rig.Runner.Status);
    }

    [Fact]
    public void MovesAreSpacedByThePacer()
    {
        var rig = new Rig();
        rig.Start(rig.Stock(1, 2, 3));

        // Sixty frames inside a single second: one move may go, never a burst.
        for (var frame = 0; frame < 60; frame++) rig.Runner.Tick();
        Assert.Single(rig.Game.RestoreCalls);

        rig.Time += TimeSpan.FromSeconds(1);
        for (var frame = 0; frame < 60; frame++) rig.Runner.Tick();
        Assert.Equal(2, rig.Game.RestoreCalls.Count);
    }
}
