using ARealmReorganized.Automation.Batches;
using ARealmReorganized.Automation.Engine;

namespace ARealmReorganized.Tests;

public class ArmoireStorePlanTests
{
    private static CarriedItem Carried(
        uint itemId, int container, int slot, StoreLocation location = StoreLocation.Inventory,
        bool dyed = false, int materia = 0, bool glamour = false, bool gearSet = false) =>
        new(itemId, container, slot, location, dyed, materia, glamour, gearSet, CabinetId: itemId + 5000, StoreKey: itemId + 9000);

    [Fact]
    public void APlainCopyIsOfferedAndTicked()
    {
        var candidate = Assert.Single(ArmoireStorePlan.Candidates([Carried(100, 0, 3)]));

        Assert.True(candidate.SelectedByDefault);
        Assert.Equal("", candidate.Note);
    }

    [Theory]
    [InlineData(true, 0, false, false, "Dyed")]
    [InlineData(false, 2, false, false, "melded materia")]
    [InlineData(false, 0, true, false, "glamour")]
    [InlineData(false, 0, false, true, "gear set")]
    public void ACopyThatWouldLoseSomethingIsOfferedButNotTicked(
        bool dyed, int materia, bool glamour, bool gearSet, string noteFragment)
    {
        var candidate = Assert.Single(
            ArmoireStorePlan.Candidates([Carried(100, 0, 3, dyed: dyed, materia: materia, glamour: glamour, gearSet: gearSet)]));

        Assert.False(candidate.SelectedByDefault);
        Assert.Contains(noteFragment, candidate.Note);
    }

    [Fact]
    public void OnlyOneCopyOfAnItemIsOfferedAndASafeOneIsPreferred()
    {
        var plan = ArmoireStorePlan.Candidates([
            Carried(100, 0, 1, materia: 1),
            Carried(100, 3, 9),
            Carried(100, 1, 4, dyed: true),
        ]);

        var candidate = Assert.Single(plan);
        Assert.Equal((3, 9), (candidate.Item.Container, candidate.Item.Slot));

        // The game could store one of the other two in its place, so the player ticks it.
        Assert.False(candidate.SelectedByDefault);
    }

    [Fact]
    public void CandidatesComeInTheArmoireWindowsLocationOrder()
    {
        var plan = ArmoireStorePlan.Candidates([
            Carried(300, 3205, 0, StoreLocation.ArmouryLegsFeet),
            Carried(100, 2, 7),
            Carried(200, 3200, 1, StoreLocation.ArmouryWeapons),
            Carried(400, 0, 2),
        ]);

        Assert.Equal([400u, 100u, 200u, 300u], plan.Select(c => c.Item.ItemId));
    }

    [Fact]
    public void TheMateriaNoteComesFirst()
    {
        var candidate = Assert.Single(ArmoireStorePlan.Candidates([Carried(100, 0, 3, dyed: true, materia: 1, gearSet: true)]));

        Assert.StartsWith("Has melded materia", candidate.Note);
    }
}

public class ArmoireStoreKeysTests
{
    [Fact]
    public void TheKeyIsThePositionAmongAllRowsSortedByOrder()
    {
        // Row ids and orders deliberately disagree, the way late additions to the sheet do.
        var keys = ArmoireStoreKeys.Build([(10, 500), (11, 300), (12, 400), (13, 200)]);

        Assert.Equal(3u, keys[10]);
        Assert.Equal(1u, keys[11]);
        Assert.Equal(2u, keys[12]);
        Assert.Equal(0u, keys[13]);
    }

    [Fact]
    public void PlaceholderRowsWithOrderZeroStillTakeUpPositions()
    {
        // The recorded keys were all larger than the item's Order would allow on its own,
        // by exactly the number of empty rows sorted ahead of it.
        var keys = ArmoireStoreKeys.Build([(0, 0), (1, 0), (2, 0), (3, 298), (4, 299), (5, 1498)]);

        Assert.Equal(3u, keys[3]);
        Assert.Equal(4u, keys[4]);
        Assert.Equal(5u, keys[5]);
    }

    [Fact]
    public void RowsWithTheSameOrderKeepTheirSheetOrder()
    {
        var keys = ArmoireStoreKeys.Build([(9, 700), (3, 700), (1, 100)]);

        Assert.Equal(0u, keys[1]);
        Assert.Equal(1u, keys[3]);
        Assert.Equal(2u, keys[9]);
    }
}

public class ArmoireStoreBatchTests
{
    // An armoire window that behaves like the recorded one: it lists one location at a
    // time, answers a store request for a listed item with a Yes/No dialog naming it, and
    // only moves the item once Yes is pressed and the "server" has answered.
    private sealed class FakeGame : IArmoireActions
    {
        public readonly Dictionary<int, CarriedItem> Bags = new();
        public readonly HashSet<uint> Stored = [];
        public readonly List<StoreLocation> LocationCalls = [];
        public readonly List<uint> StoreRequests = [];
        public readonly Dictionary<uint, string> DialogOverride = new();
        public StoreLocation Shown = StoreLocation.ArmouryWristsRing;
        public int YesPresses;
        public int NoPresses;
        public bool DialogAppears = true;
        public bool AnswerAtOnce = true;
        public bool YesWorks = true;
        public string? Dialog;
        private CarriedItem? asked;
        private CarriedItem? pending;

        public bool IsStoreWindowOpen { get; set; } = true;

        public bool SlotHolds(CarriedItem item) => Bags.TryGetValue(item.Key, out var held) && held.ItemId == item.ItemId;

        public bool SameCopy(CarriedItem item) => Bags.TryGetValue(item.Key, out var held) && held == item;

        public bool HasRiskyTwin(CarriedItem item) => item.HasRiskyTwin(Bags.Values);

        public bool IsStored(uint cabinetId) => Stored.Contains(cabinetId);

        public void SelectLocation(StoreLocation location)
        {
            LocationCalls.Add(location);
            Shown = location;
        }

        public void RequestStore(uint storeKey)
        {
            StoreRequests.Add(storeKey);
            var item = Bags.Values.FirstOrDefault(i => i.StoreKey == storeKey && i.Location == Shown);
            if (item == null || !DialogAppears) return;
            asked = item;
            Dialog = DialogOverride.GetValueOrDefault(storeKey) ?? $"Placing {ItemName(item.ItemId)} in the armoire will remove any melded materia.";
        }

        public string? ConfirmDialogText => Dialog;

        public bool PressYes()
        {
            if (Dialog == null || !YesWorks) return false;
            YesPresses++;
            Dialog = null;
            pending = asked;
            asked = null;
            if (AnswerAtOnce) Answer();
            return true;
        }

        public bool PressNo()
        {
            if (Dialog == null) return false;
            NoPresses++;
            Dialog = null;
            asked = null;
            return true;
        }

        public void Answer()
        {
            if (pending == null) return;
            Bags.Remove(pending.Key);
            Stored.Add(pending.CabinetId);
            pending = null;
        }

        public string ItemName(uint itemId) => $"Item {itemId}";

        public string ItemSingular(uint itemId) => $"pair of item {itemId}";
    }

    private sealed class Rig
    {
        public readonly FakeGame Game = new();
        public readonly HaltSwitch Halt = new();
        public readonly ActionLog Log = new();
        public readonly TaskRunner Runner;
        public TimeSpan Time = TimeSpan.Zero;
        public DateTimeOffset Wall = DateTimeOffset.UnixEpoch;
        private readonly ActionPacer pacer;

        public Rig()
        {
            pacer = new ActionPacer(Halt, () => 1000, () => Time);
            Runner = new TaskRunner(Halt, () => Wall);
        }

        public StoreCandidate Carry(uint itemId, StoreLocation location = StoreLocation.Inventory, int materia = 0)
        {
            var item = new CarriedItem(
                itemId, (int)location * 10, (int)itemId % 100, location, false, materia, false, false,
                CabinetId: itemId + 5000, StoreKey: itemId + 9000);
            Game.Bags[item.Key] = item;
            return new StoreCandidate(item, true, "");
        }

        public void Start(params StoreCandidate[] picks) =>
            Runner.Start(new ArmoireStoreBatch(Game, pacer, Log).Build(picks));

        public void Frame()
        {
            Runner.Tick();
            Time += TimeSpan.FromSeconds(1);
            Wall += TimeSpan.FromSeconds(1);
        }

        public void RunToEnd(int maxFrames = 800)
        {
            for (var frame = 0; frame < maxFrames && Runner.Running; frame++) Frame();
            Assert.False(Runner.Running);
        }

        public IEnumerable<string> Outcomes => Log.Snapshot().Select(e => e.Outcome);
    }

    [Fact]
    public void StoresEveryPickAndPressesYesOnceForEach()
    {
        var rig = new Rig();
        var a = rig.Carry(101);
        var b = rig.Carry(102);

        rig.Start(a, b);
        rig.RunToEnd();

        Assert.Equal([9101u, 9102u], rig.Game.StoreRequests);
        Assert.Equal(2, rig.Game.YesPresses);
        Assert.Equal(0, rig.Game.NoPresses);
        Assert.Empty(rig.Game.Bags);
        Assert.Equal([5101u, 5102u], rig.Game.Stored.Order());
        Assert.False(rig.Halt.IsHalted);
        Assert.Equal(
            ["Asked", "Confirmed", "Done", "Asked", "Confirmed", "Done", "Batch done"], rig.Outcomes);
        Assert.Equal("2 stored in the armoire, 0 skipped, 0 not started.", rig.Log.Snapshot()[^1].Detail);
    }

    [Fact]
    public void ShowsTheRightLocationFirstAndChangesItOnlyWhenTheBagsChange()
    {
        var rig = new Rig();
        var picks = new[]
        {
            rig.Carry(101),
            rig.Carry(102),
            rig.Carry(201, StoreLocation.ArmouryWeapons),
            rig.Carry(202, StoreLocation.ArmouryWeapons),
            rig.Carry(301, StoreLocation.ArmouryLegsFeet),
        };

        rig.Start(picks);
        rig.RunToEnd();

        Assert.Equal(
            [StoreLocation.Inventory, StoreLocation.ArmouryWeapons, StoreLocation.ArmouryLegsFeet], rig.Game.LocationCalls);
        Assert.Empty(rig.Game.Bags);
    }

    [Fact]
    public void YesIsNotPressedBeforeTheGameAsks()
    {
        var rig = new Rig();
        rig.Game.DialogAppears = false;
        rig.Start(rig.Carry(101));

        rig.RunToEnd();

        Assert.Equal(0, rig.Game.YesPresses);
        Assert.Single(rig.Game.StoreRequests);
        Assert.True(rig.Halt.IsHalted);
        Assert.StartsWith("Failed: Timed out: Confirm Item 101", rig.Halt.Reason);
        Assert.Single(rig.Game.Bags);
    }

    [Fact]
    public void ADialogAboutAnotherItemIsAnsweredNoAndHalts()
    {
        var rig = new Rig();
        var pick = rig.Carry(101);
        rig.Game.DialogOverride[9101] = "Placing Item 777 in the armoire will remove any melded materia.";
        rig.Start(pick, rig.Carry(102));

        rig.RunToEnd();

        Assert.Equal(0, rig.Game.YesPresses);
        Assert.Equal(1, rig.Game.NoPresses);
        Assert.Empty(rig.Game.Stored);
        Assert.Equal(2, rig.Game.Bags.Count);
        Assert.True(rig.Halt.IsHalted);
        Assert.Contains("something other than Item 101", rig.Halt.Reason);
        Assert.Contains("answered No", rig.Halt.Reason);
        Assert.Equal([9101u], rig.Game.StoreRequests);
    }

    // What the game really asks for most gear: lower case, with an article and a counter.
    [Fact]
    public void ADialogThatNamesTheItemAsACommonNounIsAccepted()
    {
        var rig = new Rig();
        var pick = rig.Carry(101);
        rig.Game.DialogOverride[9101] = "Placing the pair of item 101 in the armoire will remove any melded materia.";
        rig.Start(pick);

        rig.RunToEnd();

        Assert.Equal(1, rig.Game.YesPresses);
        Assert.Equal(0, rig.Game.NoPresses);
        Assert.Empty(rig.Game.Bags);
        Assert.False(rig.Halt.IsHalted);
    }

    [Fact]
    public void TheNameIsMatchedWithoutRegardToCase()
    {
        var rig = new Rig();
        var pick = rig.Carry(101);
        rig.Game.DialogOverride[9101] = "Placing the ITEM 101 in the armoire will remove any melded materia.";
        rig.Start(pick);

        rig.RunToEnd();

        Assert.Equal(1, rig.Game.YesPresses);
        Assert.False(rig.Halt.IsHalted);
    }

    [Fact]
    public void ACopyThatChangesWhileTheGameAsksIsAnsweredNo()
    {
        var rig = new Rig();
        var pick = rig.Carry(101);
        rig.Start(pick);

        for (var frame = 0; frame < 100 && rig.Game.Dialog == null; frame++) rig.Frame();
        Assert.NotNull(rig.Game.Dialog);
        rig.Game.Bags[pick.Item.Key] = pick.Item with { MateriaCount = 2 };
        rig.RunToEnd();

        Assert.Equal(0, rig.Game.YesPresses);
        Assert.Equal(1, rig.Game.NoPresses);
        Assert.Empty(rig.Game.Stored);
        Assert.True(rig.Halt.IsHalted);
        Assert.Contains("changed while the game asked", rig.Halt.Reason);
    }

    [Fact]
    public void ADifferentCopyInTheSlotIsNotAskedFor()
    {
        var rig = new Rig();
        var pick = rig.Carry(101);
        rig.Game.Bags[pick.Item.Key] = pick.Item with { Details = new CopyDetails(5, 0, 0, "", false), IsDyed = true };

        rig.Start(pick);
        rig.RunToEnd();

        Assert.True(rig.Halt.IsHalted);
        Assert.Empty(rig.Game.StoreRequests);
    }

    [Fact]
    public void AnItemWithAMoreValuableTwinThatCameAfterTheScanIsLeftOut()
    {
        var rig = new Rig();
        var pick = rig.Carry(101);
        var next = rig.Carry(102);
        var twin = pick.Item with { Slot = 40, MateriaCount = 3 };
        rig.Game.Bags[twin.Key] = twin;

        rig.Start(pick, next);
        rig.RunToEnd();

        Assert.False(rig.Halt.IsHalted);
        Assert.Equal([9102u], rig.Game.StoreRequests);
        Assert.Equal([5102u], rig.Game.Stored.Order());
        Assert.Equal("1 stored in the armoire, 1 skipped, 0 not started.", rig.Log.Snapshot()[^1].Detail);
    }

    [Fact]
    public void ADialogAlreadyOpenIsNeverAnsweredForTheBatch()
    {
        var rig = new Rig();
        rig.Game.Dialog = "Discard Item 5?";
        rig.Start(rig.Carry(101));

        rig.RunToEnd();

        Assert.Empty(rig.Game.StoreRequests);
        Assert.Equal(0, rig.Game.YesPresses);
        Assert.Equal(0, rig.Game.NoPresses);
        Assert.True(rig.Halt.IsHalted);
        Assert.Contains("already open", rig.Halt.Reason);
    }

    [Fact]
    public void AnItemTheArmoireAlreadyHoldsIsSkipped()
    {
        var rig = new Rig();
        var held = rig.Carry(101);
        rig.Game.Stored.Add(held.Item.CabinetId);
        rig.Start(held, rig.Carry(102));

        rig.RunToEnd();

        Assert.Equal([9102u], rig.Game.StoreRequests);
        Assert.False(rig.Halt.IsHalted);
        Assert.Equal("1 stored in the armoire, 1 skipped, 0 not started.", rig.Log.Snapshot()[^1].Detail);
    }

    [Fact]
    public void TheNextItemWaitsUntilTheLastOneIsInTheArmoire()
    {
        var rig = new Rig();
        rig.Game.AnswerAtOnce = false;
        rig.Start(rig.Carry(101), rig.Carry(102));

        for (var frame = 0; frame < 8; frame++) rig.Frame();
        Assert.Equal(1, rig.Game.YesPresses);
        Assert.Equal([9101u], rig.Game.StoreRequests);

        rig.Game.Answer();
        for (var frame = 0; frame < 4; frame++) rig.Frame();
        Assert.Equal([9101u, 9102u], rig.Game.StoreRequests);
    }

    [Fact]
    public void AStoreThatNeverLandsHaltsAndIsNotAskedForAgain()
    {
        var rig = new Rig();
        rig.Game.AnswerAtOnce = false;
        rig.Start(rig.Carry(101), rig.Carry(102));

        rig.RunToEnd();

        Assert.True(rig.Halt.IsHalted);
        Assert.StartsWith("Failed: Timed out: Check Item 101", rig.Halt.Reason);
        Assert.Equal([9101u], rig.Game.StoreRequests);
        Assert.Equal(1, rig.Game.YesPresses);
    }

    [Fact]
    public void AYesButtonThatIsNotReadyIsWaitedForNotSkipped()
    {
        var rig = new Rig();
        rig.Game.YesWorks = false;
        rig.Start(rig.Carry(101));

        for (var frame = 0; frame < 6; frame++) rig.Frame();
        Assert.Equal(0, rig.Game.YesPresses);
        Assert.True(rig.Runner.Running);

        rig.Game.YesWorks = true;
        rig.RunToEnd();

        Assert.Equal(1, rig.Game.YesPresses);
        Assert.Empty(rig.Game.Bags);
        Assert.False(rig.Halt.IsHalted);
    }

    [Fact]
    public void HaltsWithoutAskingWhenTheStoreWindowIsClosed()
    {
        var rig = new Rig();
        rig.Game.IsStoreWindowOpen = false;
        rig.Start(rig.Carry(101));

        rig.RunToEnd();

        Assert.Empty(rig.Game.StoreRequests);
        Assert.Empty(rig.Game.LocationCalls);
        Assert.True(rig.Halt.IsHalted);
        Assert.Contains("store window was closed", rig.Halt.Reason);
    }

    [Fact]
    public void HaltsWithoutAskingWhenTheItemHasLeftItsSlot()
    {
        var rig = new Rig();
        var pick = rig.Carry(101);
        rig.Game.Bags.Remove(pick.Item.Key);
        rig.Start(pick);

        rig.RunToEnd();

        Assert.Empty(rig.Game.StoreRequests);
        Assert.True(rig.Halt.IsHalted);
        Assert.Contains("no longer where the scan saw it", rig.Halt.Reason);
    }

    [Fact]
    public void AStopMidBatchAsksForNothingMore()
    {
        var rig = new Rig();
        rig.Start(rig.Carry(101), rig.Carry(102), rig.Carry(103));

        for (var frame = 0; frame < 5; frame++) rig.Frame();
        var askedBefore = rig.Game.StoreRequests.Count;
        var yesBefore = rig.Game.YesPresses;
        rig.Halt.Halt("STOP button");
        rig.Time += TimeSpan.FromMinutes(1);
        rig.RunToEnd();

        Assert.Equal(askedBefore, rig.Game.StoreRequests.Count);
        Assert.Equal(yesBefore, rig.Game.YesPresses);
        Assert.Equal("Stopped", rig.Runner.Status);
    }

    [Fact]
    public void EverythingSentIsSpacedByThePacer()
    {
        var rig = new Rig();
        rig.Start(rig.Carry(101));

        // Sixty frames inside one second: only the first thing may go, never a burst.
        for (var frame = 0; frame < 60; frame++) rig.Runner.Tick();
        Assert.Single(rig.Game.LocationCalls);
        Assert.Empty(rig.Game.StoreRequests);

        rig.Time += TimeSpan.FromSeconds(1);
        for (var frame = 0; frame < 60; frame++) rig.Runner.Tick();
        Assert.Single(rig.Game.StoreRequests);
        Assert.Equal(0, rig.Game.YesPresses);

        rig.Time += TimeSpan.FromSeconds(1);
        for (var frame = 0; frame < 60; frame++) rig.Runner.Tick();
        Assert.Equal(1, rig.Game.YesPresses);
    }
}
