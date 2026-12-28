using ARealmReorganized.Automation.Batches;
using ARealmReorganized.Automation.Engine;

namespace ARealmReorganized.Tests;

public class ArmoireDiscardTests
{
    // Bags that behave like the game: the item's menu offers Discard, choosing it opens a
    // Yes/No dialog that names the item, and Yes empties the bag slot.
    private sealed class FakeGame : IDiscardActions
    {
        public readonly Dictionary<int, CarriedItem> Slots = new();
        public readonly HashSet<uint> Armoire = new();
        public readonly HashSet<uint> GearSets = new();
        public readonly HashSet<uint> GrandCompany = new();
        public readonly List<int> MenusOpened = [];
        public DiscardEntry MenuOffers = DiscardEntry.Available;
        public string? DialogText;

        // The fixed words of the discard question on a client that is not English, or
        // null for the English client.
        public IReadOnlyList<string>? QuestionWords;
        public int MenusClosed;
        public int YesPresses;
        public int NoPresses;

        // The extra tick box for a unique or untradable item: whether the dialog has
        // one, and whether the game enables Yes once it is set.
        public bool AsksForTick;
        public bool TickEnablesYes = true;
        public int TickCalls;

        // What the player has on the keep list, and whose menu is open when it is not the
        // one the batch asked for.
        public readonly HashSet<uint> KeptItems = new();
        public CarriedItem? OtherMenu;
        private bool yesEnabled;
        private CarriedItem? menuFor;
        private CarriedItem? dialogFor;

        public bool IsBusyWindowOpen { get; set; }

        // The Inventory window. Asked to open, it is open a few frames later, unless it
        // is set to stay closed.
        public bool InventoryIsOpen = true;
        public bool InventoryStaysClosed;
        public bool OnlyTheCommandOpensIt;
        public int InventoryOpens;
        public int InventoryCommands;
        public int InventoryCloses;
        private int framesUntilOpen = -1;

        public bool IsInventoryOpen
        {
            get
            {
                if (framesUntilOpen > 0 && --framesUntilOpen == 0) InventoryIsOpen = true;
                return InventoryIsOpen;
            }
        }

        public void OpenInventory()
        {
            InventoryOpens++;
            if (!InventoryStaysClosed && !OnlyTheCommandOpensIt) framesUntilOpen = 3;
        }

        public bool OpenInventoryAnotherWay()
        {
            InventoryCommands++;
            if (!InventoryStaysClosed) framesUntilOpen = 3;
            return true;
        }

        public void CloseInventory()
        {
            InventoryCloses++;
            InventoryIsOpen = false;
        }

        public bool SameCopy(CarriedItem item) => Slots.TryGetValue(item.Key, out var held) && held == item;

        public bool SlotHolds(CarriedItem item) => Slots.TryGetValue(item.Key, out var held) && held.ItemId == item.ItemId;

        public bool ArmoireHolds(uint cabinetId) => Armoire.Contains(cabinetId);

        public bool InGearSet(uint itemId) => GearSets.Contains(itemId);

        public bool GrandCompanyAccepts(uint itemId) => GrandCompany.Contains(itemId);

        // Like the game: with the Inventory window closed, no menu comes.
        public void OpenItemMenu(CarriedItem item)
        {
            MenusOpened.Add(item.Key);
            if (InventoryIsOpen) menuFor = item;
        }

        public DiscardEntry DiscardEntry => menuFor == null ? DiscardEntry.MenuNotOpen : MenuOffers;

        public void ChooseDiscard()
        {
            dialogFor = menuFor;
            menuFor = null;
            yesEnabled = !AsksForTick;
        }

        public ConfirmTick ConfirmTick =>
            dialogFor == null || !AsksForTick ? ConfirmTick.None : yesEnabled ? ConfirmTick.Ticked : ConfirmTick.Unticked;

        public void SetConfirmTick()
        {
            TickCalls++;
            if (TickEnablesYes) yesEnabled = true;
        }

        public bool IsKept(uint itemId) => KeptItems.Contains(itemId);

        public bool MenuIsFor(CarriedItem item) => (OtherMenu ?? menuFor)?.Key == item.Key;

        public void CloseItemMenu()
        {
            MenusClosed++;
            menuFor = null;
        }

        public string? ConfirmDialogText =>
            dialogFor == null ? null : DialogText ?? $"Discard the {ItemSingular(dialogFor.ItemId)}?";

        public bool AsksToDiscard(string dialogText) =>
            QuestionWords == null
                ? dialogText.Contains("discard", StringComparison.OrdinalIgnoreCase)
                : ConfirmText.Says(dialogText, QuestionWords);

        public bool PressYes()
        {
            if (dialogFor == null || !yesEnabled) return false;
            YesPresses++;
            Slots.Remove(dialogFor.Key);
            dialogFor = null;
            return true;
        }

        public bool PressNo()
        {
            if (dialogFor == null) return false;
            NoPresses++;
            dialogFor = null;
            return true;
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

        // A carried copy of an item that the armoire holds too.
        public DiscardCandidate Carry(uint itemId, bool dyed = false, int materia = 0)
        {
            var item = Copy(itemId, dyed: dyed, materia: materia);
            Game.Slots[item.Key] = item;
            Game.Armoire.Add(item.CabinetId);
            return new DiscardCandidate(item, true, "");
        }

        public void Start(params DiscardCandidate[] picks) =>
            Runner.Start(new ArmoireDiscardBatch(Game, pacer, Log).Build(picks));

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

        public void RunUntilTheGameAsks(int maxFrames = 600)
        {
            for (var frame = 0; frame < maxFrames && Game.ConfirmDialogText == null; frame++) Frame();
            Assert.NotNull(Game.ConfirmDialogText);
        }

        public IEnumerable<string> Outcomes => Log.Snapshot().Select(e => e.Outcome);
    }

    private static CarriedItem Copy(
        uint itemId, int slot = -1, bool dyed = false, int materia = 0, bool glamour = false, bool inGearSet = false) =>
        new(itemId, 2, slot < 0 ? (int)itemId % 100 : slot, StoreLocation.Inventory, dyed, materia, glamour, inGearSet,
            CabinetId: itemId + 5000, StoreKey: itemId + 9000);

    // ---------------------------------------------------------------- the batch

    [Fact]
    public void DiscardsEachPickedCopyThroughTheGamesOwnConfirmation()
    {
        var rig = new Rig();
        var first = rig.Carry(101);
        var second = rig.Carry(202);

        rig.Start(first, second);
        rig.RunToEnd();

        Assert.Equal([first.Item.Key, second.Item.Key], rig.Game.MenusOpened);
        Assert.Equal(2, rig.Game.YesPresses);
        Assert.Empty(rig.Game.Slots);
        Assert.False(rig.Halt.IsHalted);
        Assert.Equal(
            ["Asked", "Confirmed", "Discarded", "Asked", "Confirmed", "Discarded", "Batch done"], rig.Outcomes);
        Assert.Equal("2 discarded, 0 kept, 0 not started.", rig.Log.Snapshot()[^1].Detail);
    }

    [Fact]
    public void WithTheInventoryWindowClosedTheBatchOpensItFirstAndClosesItAfter()
    {
        var rig = new Rig();
        rig.Game.InventoryIsOpen = false;
        var first = rig.Carry(101);
        var second = rig.Carry(202);

        rig.Start(first, second);
        rig.RunToEnd();

        Assert.Equal(1, rig.Game.InventoryOpens);
        Assert.Equal(0, rig.Game.InventoryCommands);
        Assert.Equal(1, rig.Game.InventoryCloses);
        Assert.Equal([first.Item.Key, second.Item.Key], rig.Game.MenusOpened);
        Assert.Empty(rig.Game.Slots);
        Assert.False(rig.Halt.IsHalted);
        Assert.Equal(
            ["Inventory asked", "Inventory open", "Asked", "Confirmed", "Discarded", "Asked", "Confirmed", "Discarded",
                "Inventory closed", "Batch done"],
            rig.Outcomes);
    }

    [Fact]
    public void WhenTheFirstWayDoesNotOpenTheInventoryWindowTheSecondWayIsTried()
    {
        var rig = new Rig();
        rig.Game.InventoryIsOpen = false;
        rig.Game.OnlyTheCommandOpensIt = true;
        var pick = rig.Carry(101);

        rig.Start(pick);
        rig.RunToEnd();

        Assert.Equal(1, rig.Game.InventoryOpens);
        Assert.Equal(1, rig.Game.InventoryCommands);
        Assert.Empty(rig.Game.Slots);
        Assert.False(rig.Halt.IsHalted);
        Assert.Equal(
            ["Inventory asked", "Inventory asked", "Inventory open", "Asked", "Confirmed", "Discarded",
                "Inventory closed", "Batch done"],
            rig.Outcomes);
        Assert.Contains("the second way", rig.Log.Snapshot()[2].Detail);
    }

    [Fact]
    public void AnInventoryWindowThePlayerOpenedStaysOpen()
    {
        var rig = new Rig();
        var pick = rig.Carry(101);

        rig.Start(pick);
        rig.RunToEnd();

        Assert.Equal(0, rig.Game.InventoryOpens);
        Assert.Equal(0, rig.Game.InventoryCloses);
        Assert.True(rig.Game.InventoryIsOpen);
    }

    [Fact]
    public void AnInventoryWindowThatDoesNotOpenHaltsTheRunAndNoMenuIsAskedFor()
    {
        var rig = new Rig();
        rig.Game.InventoryIsOpen = false;
        rig.Game.InventoryStaysClosed = true;
        var pick = rig.Carry(101);

        rig.Start(pick);
        rig.RunToEnd();

        Assert.True(rig.Halt.IsHalted);
        Assert.Contains("The Inventory window did not open", rig.Halt.Reason);
        Assert.Equal(1, rig.Game.InventoryOpens);
        Assert.Equal(1, rig.Game.InventoryCommands);
        Assert.Empty(rig.Game.MenusOpened);
        Assert.Single(rig.Game.Slots);
    }

    [Fact]
    public void ForAUniqueOrUntradableItemTheTickIsSetBeforeYes()
    {
        var rig = new Rig();
        rig.Game.AsksForTick = true;
        var pick = rig.Carry(101);

        rig.Start(pick);
        rig.RunToEnd();

        Assert.Equal(1, rig.Game.TickCalls);
        Assert.Equal(1, rig.Game.YesPresses);
        Assert.Empty(rig.Game.Slots);
        Assert.False(rig.Halt.IsHalted);
        Assert.Equal(["Asked", "Ticked", "Confirmed", "Discarded", "Batch done"], rig.Outcomes);
    }

    [Fact]
    public void WhenYesStaysDisabledTheDialogIsAnsweredNoAndTheCopyStays()
    {
        var rig = new Rig();
        rig.Game.AsksForTick = true;
        rig.Game.TickEnablesYes = false;
        var pick = rig.Carry(101);

        rig.Start(pick);
        rig.RunToEnd();

        Assert.True(rig.Halt.IsHalted);
        Assert.Contains("kept Yes disabled", rig.Halt.Reason);
        Assert.Equal(1, rig.Game.TickCalls);
        Assert.Equal(0, rig.Game.YesPresses);
        Assert.Equal(1, rig.Game.NoPresses);
        Assert.Single(rig.Game.Slots);
    }

    [Fact]
    public void TheTickIsNotSetForADialogAboutAnotherItem()
    {
        var rig = new Rig();
        rig.Game.AsksForTick = true;
        var pick = rig.Carry(101);
        rig.Game.DialogText = "Discard the pair of item 999?";

        rig.Start(pick);
        rig.RunToEnd();

        Assert.True(rig.Halt.IsHalted);
        Assert.Equal(0, rig.Game.TickCalls);
        Assert.Equal(0, rig.Game.YesPresses);
        Assert.Single(rig.Game.Slots);
    }

    [Fact]
    public void YesIsNotPressedForADialogAboutAnotherItem()
    {
        var rig = new Rig();
        var pick = rig.Carry(101);
        rig.Game.DialogText = "Discard the pair of item 999?";

        rig.Start(pick);
        rig.RunToEnd();

        Assert.Equal(0, rig.Game.YesPresses);
        Assert.Equal(1, rig.Game.NoPresses);
        Assert.True(rig.Halt.IsHalted);
        Assert.Contains("other than to discard Item 101", rig.Halt.Reason);
        Assert.Contains("nothing was discarded", rig.Halt.Reason);
        Assert.True(rig.Game.SlotHolds(pick.Item));
    }

    [Fact]
    public void YesIsNotPressedForADialogThatDoesNotAskToDiscard()
    {
        var rig = new Rig();
        var pick = rig.Carry(101);
        rig.Game.DialogText = "Sell the pair of item 101 for 12 gil?";

        rig.Start(pick);
        rig.RunToEnd();

        Assert.Equal(0, rig.Game.YesPresses);
        Assert.Equal(1, rig.Game.NoPresses);
        Assert.True(rig.Halt.IsHalted);
        Assert.True(rig.Game.SlotHolds(pick.Item));
    }

    [Fact]
    public void OnAnotherLanguageTheQuestionIsReadByTheGamesOwnFixedWords()
    {
        var rig = new Rig();
        var pick = rig.Carry(101);
        rig.Game.QuestionWords = ["wegwerfen?"];
        rig.Game.DialogText = "pair of item 101 wegwerfen?";

        rig.Start(pick);
        rig.RunToEnd();

        Assert.Equal(1, rig.Game.YesPresses);
        Assert.False(rig.Halt.IsHalted);
        Assert.Empty(rig.Game.Slots);
    }

    [Fact]
    public void OnAnotherLanguageADifferentQuestionAboutTheSameItemIsAnsweredNo()
    {
        var rig = new Rig();
        var pick = rig.Carry(101);
        rig.Game.QuestionWords = ["wegwerfen?"];
        rig.Game.DialogText = "pair of item 101 verkaufen?";

        rig.Start(pick);
        rig.RunToEnd();

        Assert.Equal(0, rig.Game.YesPresses);
        Assert.Equal(1, rig.Game.NoPresses);
        Assert.True(rig.Halt.IsHalted);
        Assert.True(rig.Game.SlotHolds(pick.Item));
    }

    [Fact]
    public void ACopyIsKeptWhenTheGameDoesNotShowTheItemInTheArmoire()
    {
        var rig = new Rig();
        var gone = rig.Carry(101);
        var held = rig.Carry(202);
        rig.Game.Armoire.Remove(gone.Item.CabinetId);

        rig.Start(gone, held);
        rig.RunToEnd();

        Assert.True(rig.Game.SlotHolds(gone.Item));
        Assert.False(rig.Game.SlotHolds(held.Item));
        Assert.Equal([held.Item.Key], rig.Game.MenusOpened);
        Assert.False(rig.Halt.IsHalted);
        Assert.Contains("does not show this item in the armoire", rig.Log.Snapshot().First(e => e.Outcome == "Kept").Detail);
        Assert.Equal("1 discarded, 1 kept, 0 not started.", rig.Log.Snapshot()[^1].Detail);
    }

    [Fact]
    public void ACopyTheGrandCompanyAcceptsStaysInTheInventory()
    {
        var rig = new Rig();
        var pick = rig.Carry(101);
        rig.Game.GrandCompany.Add(101);

        rig.Start(pick);
        rig.RunToEnd();

        Assert.True(rig.Game.SlotHolds(pick.Item));
        Assert.Empty(rig.Game.MenusOpened);
        Assert.Equal(0, rig.Game.YesPresses);
        Assert.False(rig.Halt.IsHalted);
        var kept = rig.Log.Snapshot().Single(e => e.Outcome == "Kept");
        Assert.Contains("Grand Company", kept.Detail);
        Assert.Contains("stays in your inventory", kept.Detail);
    }

    [Fact]
    public void ACopyAGearSetUsesStaysInTheInventory()
    {
        var rig = new Rig();
        var pick = rig.Carry(101);
        rig.Game.GearSets.Add(101);

        rig.Start(pick);
        rig.RunToEnd();

        Assert.True(rig.Game.SlotHolds(pick.Item));
        Assert.Empty(rig.Game.MenusOpened);
        Assert.Contains("gear set", rig.Log.Snapshot().Single(e => e.Outcome == "Kept").Detail);
    }

    [Theory]
    [InlineData(DiscardEntry.NotOffered, "has no Discard")]
    [InlineData(DiscardEntry.Disabled, "does not allow Discard")]
    public void ACopyIsKeptWhenItsMenuDoesNotOfferDiscard(DiscardEntry offers, string said)
    {
        var rig = new Rig();
        var pick = rig.Carry(101);
        rig.Game.MenuOffers = offers;

        rig.Start(pick);
        rig.RunToEnd();

        Assert.Equal(1, rig.Game.MenusClosed);
        Assert.Equal(0, rig.Game.YesPresses);
        Assert.True(rig.Game.SlotHolds(pick.Item));
        Assert.False(rig.Halt.IsHalted);
        Assert.Contains(said, rig.Log.Snapshot().Single(e => e.Outcome == "Kept").Detail);
    }

    [Fact]
    public void TheRunHaltsWhenTheBagSlotHoldsADifferentCopy()
    {
        var rig = new Rig();
        var pick = rig.Carry(101);
        // The same item, but now a dyed copy sits in that slot.
        rig.Game.Slots[pick.Item.Key] = pick.Item with { IsDyed = true };

        rig.Start(pick);
        rig.RunToEnd();

        Assert.True(rig.Halt.IsHalted);
        Assert.Contains("Scan again", rig.Halt.Reason);
        Assert.Empty(rig.Game.MenusOpened);
        Assert.Single(rig.Game.Slots);
    }

    [Fact]
    public void TheRunHaltsWhileTheDresserOrTheArmoireIsOpen()
    {
        var rig = new Rig();
        var pick = rig.Carry(101);
        rig.Game.IsBusyWindowOpen = true;

        rig.Start(pick);
        rig.RunToEnd();

        Assert.True(rig.Halt.IsHalted);
        Assert.Empty(rig.Game.MenusOpened);
        Assert.True(rig.Game.SlotHolds(pick.Item));
    }

    [Fact]
    public void TheGuardsAreCheckedAgainBeforeYes()
    {
        var rig = new Rig();
        var pick = rig.Carry(101);

        rig.Start(pick);
        rig.RunUntilTheGameAsks();
        rig.Game.Armoire.Remove(pick.Item.CabinetId);
        rig.RunToEnd();

        Assert.Equal(0, rig.Game.YesPresses);
        Assert.Equal(1, rig.Game.NoPresses);
        Assert.True(rig.Halt.IsHalted);
        Assert.Contains("no longer shows Item 101 in the armoire", rig.Halt.Reason);
        Assert.True(rig.Game.SlotHolds(pick.Item));
    }

    // Everything that can change between the menu and the game's question.
    [Theory]
    [InlineData("gear set")]
    [InlineData("grand company")]
    [InlineData("keep list")]
    [InlineData("copy")]
    public void AGuardThatFailsWhileTheGameAsksIsAnsweredNo(string change)
    {
        var rig = new Rig();
        var pick = rig.Carry(101);

        rig.Start(pick);
        rig.RunUntilTheGameAsks();
        switch (change)
        {
            case "gear set": rig.Game.GearSets.Add(101); break;
            case "grand company": rig.Game.GrandCompany.Add(101); break;
            case "keep list": rig.Game.KeptItems.Add(101); break;
            default: rig.Game.Slots[pick.Item.Key] = pick.Item with { MateriaCount = 1 }; break;
        }
        rig.RunToEnd();

        Assert.Equal(0, rig.Game.YesPresses);
        Assert.Equal(1, rig.Game.NoPresses);
        Assert.True(rig.Halt.IsHalted);
        Assert.Single(rig.Game.Slots);
    }

    [Fact]
    public void AKeptItemIsNotDiscarded()
    {
        var rig = new Rig();
        var pick = rig.Carry(101);
        rig.Game.KeptItems.Add(101);

        rig.Start(pick);
        rig.RunToEnd();

        Assert.False(rig.Halt.IsHalted);
        Assert.Empty(rig.Game.MenusOpened);
        Assert.Single(rig.Game.Slots);
        Assert.Contains("Kept", rig.Outcomes);
    }

    [Fact]
    public void NothingIsChosenInTheMenuOfAnotherSlot()
    {
        var rig = new Rig();
        var pick = rig.Carry(101);
        rig.Game.OtherMenu = Copy(202, slot: 30);

        rig.Start(pick);
        rig.RunToEnd();

        Assert.True(rig.Halt.IsHalted);
        Assert.Contains("not the one of Item 101", rig.Halt.Reason);
        Assert.Null(rig.Game.ConfirmDialogText);
        Assert.Single(rig.Game.Slots);
    }

    [Fact]
    public void ProgressCountsOneItemPerCopy()
    {
        var rig = new Rig();
        var batch = new ArmoireDiscardBatch(rig.Game, new ActionPacer(rig.Halt, () => 1000), rig.Log);

        var steps = batch.Build([rig.Carry(101), rig.Carry(202), rig.Carry(303)]);

        Assert.Equal(3, steps.Count(s => s.EndsItem));
    }

    // ---------------------------------------------------------------- the plan

    [Fact]
    public void EveryCopyOfAnItemTheArmoireHoldsIsOfferedAndTicked()
    {
        var offer = ArmoireDiscardPlan.Build(
            [Copy(101, slot: 7), Copy(101, slot: 3), Copy(202, slot: 5)], _ => false);

        Assert.Equal([3, 5, 7], offer.Candidates.Select(c => c.Item.Slot));
        Assert.All(offer.Candidates, c => Assert.True(c.SelectedByDefault));
        Assert.Empty(offer.Kept);
    }

    [Fact]
    public void AnItemTheGrandCompanyAcceptsIsNotOffered()
    {
        var offer = ArmoireDiscardPlan.Build([Copy(101), Copy(202)], itemId => itemId == 101);

        Assert.Equal([202u], offer.Candidates.Select(c => c.Item.ItemId));
        Assert.Equal(ArmoireDiscardPlan.GrandCompanyReason, offer.Kept[101]);
    }

    [Fact]
    public void AnItemAGearSetUsesIsNotOffered()
    {
        var offer = ArmoireDiscardPlan.Build([Copy(101, inGearSet: true), Copy(202)], _ => false);

        Assert.Equal([202u], offer.Candidates.Select(c => c.Item.ItemId));
        Assert.Equal(ArmoireDiscardPlan.GearSetReason, offer.Kept[101]);
    }

    [Fact]
    public void TheNoteSaysWhatACopyWouldLose()
    {
        var offer = ArmoireDiscardPlan.Build(
            [Copy(101), Copy(202, dyed: true, materia: 2), Copy(303, glamour: true)], _ => false);

        var notes = offer.Candidates.ToDictionary(c => c.Item.ItemId, c => c.Note);
        Assert.Equal("", notes[101]);
        Assert.Contains("materia", notes[202]);
        Assert.Contains("Dyed", notes[202]);
        Assert.Contains("glamour", notes[303]);

        // Only the plain copy starts ticked.
        Assert.Equal([101u], offer.Candidates.Where(c => c.SelectedByDefault).Select(c => c.Item.ItemId));
    }

    // ---------------------------------------------------------------- the Grand Company rule

    // Drawn wide on purpose: whatever a vendor would buy is kept, whatever its icon colour.
    [Theory]
    [InlineData(true, 120u, true)]    // gear with a sell value, of any rarity
    [InlineData(true, 1u, true)]      // even the cheapest
    [InlineData(true, 0u, false)]     // job gear the Calamity Salvager sells back: no sell value
    [InlineData(false, 40u, false)]   // not a weapon or armour
    public void AnyGearAVendorWouldBuyIsKeptForTheGrandCompany(bool isEquipment, uint sellPrice, bool kept) =>
        Assert.Equal(kept, ExpertDelivery.MayAccept(isEquipment, sellPrice));
}
