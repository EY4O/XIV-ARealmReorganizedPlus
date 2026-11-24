using ARealmReorganized.Automation.Batches;
using ARealmReorganized.Automation.Engine;

namespace ARealmReorganized.Tests;

public class MateriaRetrieveBatchTests
{
    private const int Reserve = 5;

    // An inventory that behaves like the recorded game: the item's menu offers Retrieve
    // Materia, the window that opens says which bag slot it is about, and Begin starts a
    // retrieval that the "game" finishes later, taking one materia off the item and
    // either putting it in the bags or destroying it.
    private sealed class FakeGame : IMateriaActions
    {
        public readonly Dictionary<int, (CarriedItem Item, List<uint> Materia)> Items = new();
        public readonly Dictionary<uint, int> Carried = new();
        public readonly Queue<bool> Outcomes = new();
        public readonly List<int> MenusOpened = [];
        public RetrieveEntry MenuOffers = RetrieveEntry.Available;
        public int FreeSlots = 30;
        public int BeginPresses;
        public int ReturnPresses;
        public int MenusClosed;
        public bool FinishAtOnce = true;
        public bool BeginWorks = true;
        public CarriedItem? DialogAbout;
        private CarriedItem? menuFor;
        private CarriedItem? dialogFor;
        private CarriedItem? retrieving;

        public bool IsBusyWindowOpen { get; set; }

        public int MateriaCount(CarriedItem item) =>
            Items.TryGetValue(item.Key, out var held) && held.Item.ItemId == item.ItemId ? held.Materia.Count : -1;

        public int FreeInventorySlots() => FreeSlots;

        public uint NextMateriaItemId(CarriedItem item) => Items[item.Key].Materia[^1];

        public int CountCarried(uint itemId) => Carried.GetValueOrDefault(itemId);

        public void OpenItemMenu(CarriedItem item)
        {
            MenusOpened.Add(item.Key);
            menuFor = item;
        }

        public RetrieveEntry RetrieveEntry => menuFor == null ? RetrieveEntry.MenuNotOpen : MenuOffers;

        public void ChooseRetrieve()
        {
            dialogFor = DialogAbout ?? menuFor;
            menuFor = null;
        }

        public void CloseItemMenu()
        {
            MenusClosed++;
            menuFor = null;
        }

        public RetrieveDialog? Dialog => dialogFor == null
            ? null
            : new RetrieveDialog(dialogFor.Container, dialogFor.Slot, $"{ItemName(dialogFor.ItemId)} ", "Savage Aim Materia XII", "40.00%");

        public bool PressBegin()
        {
            if (dialogFor == null || !BeginWorks) return false;
            BeginPresses++;
            retrieving = dialogFor;
            dialogFor = null;
            if (FinishAtOnce) Finish();
            return true;
        }

        public bool PressReturn()
        {
            if (dialogFor == null) return false;
            ReturnPresses++;
            dialogFor = null;
            return true;
        }

        // The game finishing the retrieval that Begin started.
        public void Finish()
        {
            if (retrieving == null) return;
            var materia = Items[retrieving.Key].Materia;
            var taken = materia[^1];
            materia.RemoveAt(materia.Count - 1);
            if (Outcomes.Count == 0 || Outcomes.Dequeue()) Carried[taken] = Carried.GetValueOrDefault(taken) + 1;
            retrieving = null;
        }

        public string ItemName(uint itemId) => $"Item {itemId}";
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

        public StoreCandidate Carry(uint itemId, params uint[] materia)
        {
            var item = new CarriedItem(
                itemId, 2, (int)itemId % 100, StoreLocation.Inventory, false, materia.Length, false, false,
                CabinetId: itemId + 5000, StoreKey: itemId + 9000);
            Game.Items[item.Key] = (item, materia.ToList());
            return new StoreCandidate(item, false, "Has melded materia, which the armoire removes.");
        }

        public void Start(params StoreCandidate[] picks) =>
            Runner.Start(new MateriaRetrieveBatch(Game, pacer, Log, Reserve).Build(picks));

        // One frame, with game time moving a little, so many frames fit inside a timeout.
        public void Frame()
        {
            Runner.Tick();
            Time += TimeSpan.FromMilliseconds(250);
            Wall += TimeSpan.FromMilliseconds(20);
        }

        public void RunToEnd(int maxFrames = 6000)
        {
            for (var frame = 0; frame < maxFrames && Runner.Running; frame++) Frame();
            Assert.False(Runner.Running);
        }

        public IEnumerable<string> Outcomes => Log.Snapshot().Select(e => e.Outcome);
    }

    [Fact]
    public void RetrievesEveryMateriaFromTheItemOneAtATime()
    {
        var rig = new Rig();
        var pick = rig.Carry(101, 7001, 7002, 7003);

        rig.Start(pick);
        rig.RunToEnd();

        Assert.Equal(3, rig.Game.BeginPresses);
        Assert.Equal(3, rig.Game.MenusOpened.Count);
        Assert.Equal(0, rig.Game.MateriaCount(pick.Item));
        Assert.Equal(1, rig.Game.Carried[7001]);
        Assert.Equal(1, rig.Game.Carried[7002]);
        Assert.Equal(1, rig.Game.Carried[7003]);
        Assert.False(rig.Halt.IsHalted);
        Assert.Equal(
            ["Begun", "Retrieved", "Begun", "Retrieved", "Begun", "Retrieved", "Batch done"], rig.Outcomes);
        Assert.Equal("3 materia retrieved, 0 lost, 0 items left out.", rig.Log.Snapshot()[^1].Detail);
    }

    [Fact]
    public void AFailedRetrievalIsLoggedAsLostAndTheBatchCarriesOn()
    {
        var rig = new Rig();
        var pick = rig.Carry(101, 7001, 7002);
        rig.Game.Outcomes.Enqueue(false);
        rig.Game.Outcomes.Enqueue(true);

        rig.Start(pick);
        rig.RunToEnd();

        Assert.Equal(["Begun", "Lost", "Begun", "Retrieved", "Batch done"], rig.Outcomes);
        Assert.Equal(0, rig.Game.MateriaCount(pick.Item));
        Assert.False(rig.Game.Carried.ContainsKey(7002));
        Assert.Equal(1, rig.Game.Carried[7001]);
        Assert.False(rig.Halt.IsHalted);
        Assert.Equal("1 materia retrieved, 1 lost, 0 items left out.", rig.Log.Snapshot()[^1].Detail);
    }

    [Fact]
    public void TheLogSaysWhichMateriaAndTheGamesSuccessRate()
    {
        var rig = new Rig();
        rig.Start(rig.Carry(101, 7001));

        rig.RunToEnd();

        var begun = rig.Log.Snapshot().Single(e => e.Outcome == "Begun");
        Assert.Equal("Savage Aim Materia XII, success rate 40.00%.", begun.Detail);
        Assert.Equal("Item 101", begun.Item);
    }

    [Fact]
    public void BeginIsNotPressedForAWindowAboutAnotherItem()
    {
        var rig = new Rig();
        var pick = rig.Carry(101, 7001);
        var other = rig.Carry(202, 7009);
        rig.Game.DialogAbout = other.Item;

        rig.Start(pick);
        rig.RunToEnd();

        Assert.Equal(0, rig.Game.BeginPresses);
        Assert.Equal(1, rig.Game.ReturnPresses);
        Assert.True(rig.Halt.IsHalted);
        Assert.Contains("not Item 101", rig.Halt.Reason);
        Assert.Contains("nothing was retrieved", rig.Halt.Reason);
        Assert.Equal(1, rig.Game.MateriaCount(pick.Item));
        Assert.Equal(1, rig.Game.MateriaCount(other.Item));
    }

    [Fact]
    public void AnItemWhoseMenuHasNoRetrieveMateriaIsLeftOutAndKeepsItsMateria()
    {
        var rig = new Rig();
        var pick = rig.Carry(101, 7001, 7002);
        rig.Game.MenuOffers = RetrieveEntry.NotOffered;

        rig.Start(pick);
        rig.RunToEnd();

        Assert.Single(rig.Game.MenusOpened);
        Assert.Equal(1, rig.Game.MenusClosed);
        Assert.Equal(0, rig.Game.BeginPresses);
        Assert.Equal(2, rig.Game.MateriaCount(pick.Item));
        Assert.False(rig.Halt.IsHalted);
        Assert.Equal(["Left out", "Batch done"], rig.Outcomes);
    }

    [Fact]
    public void AGreyedOutEntryLeavesTheItemOutToo()
    {
        var rig = new Rig();
        var pick = rig.Carry(101, 7001);
        rig.Game.MenuOffers = RetrieveEntry.Disabled;

        rig.Start(pick, rig.Carry(102, 7002));
        rig.RunToEnd();

        Assert.Equal(1, rig.Game.MateriaCount(pick.Item));
        Assert.Contains("does not allow Retrieve Materia", rig.Log.Snapshot().First(e => e.Outcome == "Left out").Detail);
        Assert.False(rig.Halt.IsHalted);
    }

    [Fact]
    public void TheNextRetrievalWaitsUntilTheItemShowsOneMateriaFewer()
    {
        var rig = new Rig();
        var pick = rig.Carry(101, 7001, 7002);
        rig.Game.FinishAtOnce = false;
        rig.Start(pick);

        for (var frame = 0; frame < 60; frame++) rig.Frame();
        Assert.Equal(1, rig.Game.BeginPresses);
        Assert.Single(rig.Game.MenusOpened);

        rig.Game.FinishAtOnce = true;
        rig.Game.Finish();
        rig.RunToEnd();
        Assert.Equal(2, rig.Game.BeginPresses);
        Assert.False(rig.Halt.IsHalted);
    }

    [Fact]
    public void ARetrievalThatNeverFinishesHaltsAndIsNotStartedAgain()
    {
        var rig = new Rig();
        rig.Game.FinishAtOnce = false;
        rig.Start(rig.Carry(101, 7001, 7002));

        rig.RunToEnd();

        Assert.True(rig.Halt.IsHalted);
        Assert.StartsWith("Failed: Timed out: Retrieve from Item 101", rig.Halt.Reason);
        Assert.Equal(1, rig.Game.BeginPresses);
    }

    [Fact]
    public void AWindowThatNeverOpensHaltsWithoutPressingAnything()
    {
        var rig = new Rig();
        rig.Game.MenuOffers = RetrieveEntry.MenuNotOpen;
        rig.Start(rig.Carry(101, 7001));

        rig.RunToEnd();

        Assert.True(rig.Halt.IsHalted);
        Assert.StartsWith("Failed: Timed out: Choose retrieval for Item 101", rig.Halt.Reason);
        Assert.Equal(0, rig.Game.BeginPresses);
    }

    [Fact]
    public void EndsCleanlyWhenTheFreeSlotReserveIsReached()
    {
        var rig = new Rig();
        rig.Game.FreeSlots = Reserve;
        var pick = rig.Carry(101, 7001);

        rig.Start(pick);
        rig.RunToEnd();

        Assert.Empty(rig.Game.MenusOpened);
        Assert.Equal(1, rig.Game.MateriaCount(pick.Item));
        Assert.False(rig.Halt.IsHalted);
        Assert.Equal("Ended early", rig.Log.Snapshot()[^1].Outcome);
    }

    [Fact]
    public void HaltsWithoutOpeningAMenuWhileTheDresserOrArmoireIsOpen()
    {
        var rig = new Rig();
        rig.Game.IsBusyWindowOpen = true;
        rig.Start(rig.Carry(101, 7001));

        rig.RunToEnd();

        Assert.Empty(rig.Game.MenusOpened);
        Assert.True(rig.Halt.IsHalted);
        Assert.Contains("Close the Glamour Dresser and the armoire", rig.Halt.Reason);
    }

    [Fact]
    public void HaltsWhenTheItemHasLeftItsSlot()
    {
        var rig = new Rig();
        var pick = rig.Carry(101, 7001);
        rig.Game.Items.Remove(pick.Item.Key);

        rig.Start(pick);
        rig.RunToEnd();

        Assert.Empty(rig.Game.MenusOpened);
        Assert.True(rig.Halt.IsHalted);
        Assert.Contains("no longer where the scan saw it", rig.Halt.Reason);
    }

    [Fact]
    public void AnItemThatAlreadyLostItsMateriaIsPassedOver()
    {
        var rig = new Rig();
        var pick = rig.Carry(101, 7001, 7002);
        rig.Game.Items[pick.Item.Key].Materia.Clear();

        rig.Start(pick);
        rig.RunToEnd();

        Assert.Empty(rig.Game.MenusOpened);
        Assert.False(rig.Halt.IsHalted);
        Assert.Equal(["Batch done"], rig.Outcomes);
    }

    [Fact]
    public void ABeginButtonThatIsNotReadyIsWaitedFor()
    {
        var rig = new Rig();
        rig.Game.BeginWorks = false;
        rig.Start(rig.Carry(101, 7001));

        for (var frame = 0; frame < 30; frame++) rig.Frame();
        Assert.Equal(0, rig.Game.BeginPresses);
        Assert.True(rig.Runner.Running);

        rig.Game.BeginWorks = true;
        rig.RunToEnd();
        Assert.Equal(1, rig.Game.BeginPresses);
        Assert.False(rig.Halt.IsHalted);
    }

    [Fact]
    public void AStopMidBatchStartsNoMoreRetrievals()
    {
        var rig = new Rig();
        rig.Start(rig.Carry(101, 7001, 7002, 7003));

        for (var frame = 0; frame < 40 && rig.Game.BeginPresses == 0; frame++) rig.Frame();
        var before = rig.Game.BeginPresses;
        rig.Halt.Halt("STOP button");
        rig.Time += TimeSpan.FromMinutes(1);
        rig.RunToEnd();

        Assert.Equal(before, rig.Game.BeginPresses);
        Assert.Equal("Stopped", rig.Runner.Status);
    }
}
