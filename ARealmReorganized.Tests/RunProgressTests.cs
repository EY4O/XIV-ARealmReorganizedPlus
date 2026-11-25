using ARealmReorganized.Automation;
using ARealmReorganized.Automation.Batches;
using ARealmReorganized.Automation.Engine;

namespace ARealmReorganized.Tests;

public class RunProgressTests
{
    private static RunStep Step(string name, bool endsItem = false) =>
        new(name, () => StepResult.Done, TimeSpan.FromSeconds(10), EndsItem: endsItem);

    [Fact]
    public void ProgressIsCountedInItemsNotSteps()
    {
        var runner = new TaskRunner(new HaltSwitch());
        runner.Start([
            Step("send a"), Step("confirm a", endsItem: true),
            Step("send b"), Step("confirm b", endsItem: true),
            Step("finish"),
        ]);

        Assert.Equal(2, runner.TotalItems);
        Assert.Equal(5, runner.TotalSteps);
        Assert.Equal(0, runner.CompletedItems);

        runner.Tick();
        Assert.Equal(0, runner.CompletedItems);
        runner.Tick();
        Assert.Equal(1, runner.CompletedItems);
        runner.Tick();
        runner.Tick();
        Assert.Equal(2, runner.CompletedItems);
    }

    [Fact]
    public void ANewRunStartsItsCountAgain()
    {
        var runner = new TaskRunner(new HaltSwitch());
        runner.Start([Step("a", endsItem: true)]);
        runner.Tick();
        runner.Tick();
        Assert.False(runner.Running);

        runner.Start([Step("b", endsItem: true), Step("c", endsItem: true), Step("d", endsItem: true)]);

        Assert.Equal(3, runner.TotalItems);
        Assert.Equal(0, runner.CompletedItems);
    }

    [Fact]
    public void TheTimeLeftComesFromTheSpeedSoFar()
    {
        var time = DateTimeOffset.UnixEpoch;
        var runner = new TaskRunner(new HaltSwitch(), () => time);
        runner.Start([
            Step("a", endsItem: true), Step("b", endsItem: true), Step("c", endsItem: true), Step("d", endsItem: true),
        ]);

        // Nothing done yet, so there is no speed to go by.
        Assert.Null(runner.TimeLeft);

        time += TimeSpan.FromSeconds(3);
        runner.Tick();

        // One item took three seconds; three are left.
        Assert.Equal(TimeSpan.FromSeconds(9), runner.TimeLeft);

        time += TimeSpan.FromSeconds(3);
        runner.Tick();
        Assert.Equal(TimeSpan.FromSeconds(6), runner.TimeLeft);
    }

    [Fact]
    public void ThereIsNoTimeLeftOnceEverythingIsDoneOrTheRunHasEnded()
    {
        var time = DateTimeOffset.UnixEpoch;
        var runner = new TaskRunner(new HaltSwitch(), () => time);
        runner.Start([Step("a", endsItem: true), Step("finish")]);

        time += TimeSpan.FromSeconds(2);
        runner.Tick();
        Assert.Null(runner.TimeLeft);

        runner.Tick();
        runner.Tick();
        Assert.False(runner.Running);
        Assert.Null(runner.TimeLeft);
    }

    [Fact]
    public void ARunWithNoItemsHasNothingToCount()
    {
        var runner = new TaskRunner(new HaltSwitch());
        runner.Start([Step("only step")]);

        Assert.Equal(0, runner.TotalItems);
        Assert.Null(runner.TimeLeft);
    }

    [Theory]
    [InlineData(0, "a few seconds left")]
    [InlineData(9, "a few seconds left")]
    [InlineData(10, "about 10 s left")]
    [InlineData(24, "about 20 s left")]
    [InlineData(26, "about 30 s left")]
    [InlineData(54, "about 50 s left")]
    [InlineData(55, "about 1 min left")]
    [InlineData(89, "about 1 min left")]
    [InlineData(91, "about 2 min left")]
    [InlineData(600, "about 10 min left")]
    [InlineData(3569, "about 59 min left")]
    [InlineData(3600, "about 1 h left")]
    [InlineData(5400, "about 1 h 30 min left")]
    [InlineData(7170, "about 2 h left")]
    public void TheTimeLeftIsSaidAsRoughlyAsItIsKnown(int seconds, string text) =>
        Assert.Equal(text, RunProgress.TimeLeft(TimeSpan.FromSeconds(seconds)));

    // Each batch marks the last step of every item, so the count matches what was ticked.
    [Fact]
    public void TheDryRunCountsOneItemPerStep()
    {
        var halt = new HaltSwitch();
        var runner = new TaskRunner(halt);
        runner.Start(DryRun.Build(new ActionPacer(halt, () => 1000), new ActionLog(), count: 6));

        Assert.Equal(6, runner.TotalItems);
    }

    [Fact]
    public void TheMateriaBatchCountsOneItemPerMateria()
    {
        var item = new CarriedItem(101, 2, 1, StoreLocation.Inventory, false, 3, false, false, CabinetId: 5101, StoreKey: 9101);
        var batch = new MateriaRetrieveBatch(new NoGame(), new ActionPacer(new HaltSwitch(), () => 1000), new ActionLog(), 5);

        var steps = batch.Build([new StoreCandidate(item, false, "")]);

        Assert.Equal(3, steps.Count(s => s.EndsItem));
    }

    private sealed class NoGame : IMateriaActions
    {
        public bool IsBusyWindowOpen => false;
        public int MateriaCount(CarriedItem item) => 0;
        public int FreeInventorySlots() => 30;
        public uint NextMateriaItemId(CarriedItem item) => 0;
        public int CountCarried(uint itemId) => 0;
        public void OpenItemMenu(CarriedItem item) { }
        public RetrieveEntry RetrieveEntry => RetrieveEntry.MenuNotOpen;
        public void ChooseRetrieve() { }
        public void CloseItemMenu() { }
        public RetrieveDialog? Dialog => null;
        public bool PressBegin() => false;
        public bool PressReturn() => false;
        public string ItemName(uint itemId) => $"Item {itemId}";
    }
}
