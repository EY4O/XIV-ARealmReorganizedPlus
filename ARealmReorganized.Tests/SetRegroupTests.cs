using ARealmReorganized.Automation.Batches;
using ARealmReorganized.Automation.Engine;
using ARealmReorganized.Models;

namespace ARealmReorganized.Tests;

public class SetRegroupPlanTests
{
    // A five-piece set: outfit item 9000, pieces 101 to 105.
    private static readonly SetDefinition FiveSet = new(9000, [0, 0, 101, 102, 103, 104, 105, 0, 0, 0, 0]);

    private static DresserItem Loose(uint itemId, ushort slot, byte stain0 = 0) => new(itemId, slot, stain0, 0);

    private static DresserItem InOutfit(uint itemId, ushort outfitSlot, uint setItemId = 9000) =>
        new(itemId, outfitSlot, 0, 0, OutfitItemId: setItemId);

    private static BagPiece Bag(uint itemId, int slot, int materia = 0, bool gearSet = false, bool dyed = false) =>
        new(itemId, 0, slot, dyed, materia, gearSet);

    private static IReadOnlyList<SetCandidate> Plan(
        IEnumerable<SetDefinition> sets, IEnumerable<DresserItem> dresser, IEnumerable<BagPiece>? bags = null) =>
        SetRegroupPlan.Candidates(sets, dresser, bags ?? [], id => $"Set {id}");

    // The game keeps a unique item in the dresser while one is carried, so for such a
    // piece the carried copy is the one that can go into the outfit.
    [Fact]
    public void ACarriedCopyOfAUniquePieceGoesInInsteadOfTheDressersStuckCopy()
    {
        var plan = SetRegroupPlan.Candidates(
            [FiveSet],
            [InOutfit(103, 40), InOutfit(104, 40), InOutfit(105, 40), Loose(101, 1), Loose(102, 2)],
            [Bag(101, 7), Bag(102, 8)],
            id => $"Set {id}",
            isUnique: _ => true);

        var set = Assert.Single(plan);
        Assert.Equal((ushort)40, set.OutfitSlot);
        Assert.Empty(set.DresserPieces);
        Assert.Equal([101u, 102u], set.BagPieces.Select(p => p.ItemId));
        Assert.Equal(5, set.PiecesAfter);
        Assert.Contains("2 unique pieces come from your bags", set.Note);
    }

    [Fact]
    public void AUniquePieceThatIsNotCarriedStillComesOutOfTheDresser()
    {
        var plan = SetRegroupPlan.Candidates(
            [FiveSet], [Loose(101, 1), Loose(102, 2)], [], id => $"Set {id}", isUnique: _ => true);

        Assert.Equal([101u, 102u], Assert.Single(plan).DresserPieces.Select(p => p.ItemId));
    }

    [Fact]
    public void APieceThatIsNotUniqueStillComesOutOfTheDresserWhenACopyIsCarried()
    {
        var plan = SetRegroupPlan.Candidates(
            [FiveSet], [Loose(101, 1), Loose(102, 2)], [Bag(101, 7)], id => $"Set {id}", isUnique: _ => false);

        var set = Assert.Single(plan);
        Assert.Equal([101u, 102u], set.DresserPieces.Select(p => p.ItemId));
        Assert.Empty(set.BagPieces);
    }

    [Fact]
    public void CarriedUniquePiecesMakeANewOutfitWhenTheDressersCopiesAreStuck()
    {
        var plan = SetRegroupPlan.Candidates(
            [FiveSet], [Loose(101, 1), Loose(102, 2)], [Bag(101, 7), Bag(102, 8)], id => $"Set {id}", isUnique: _ => true);

        var set = Assert.Single(plan);
        Assert.Null(set.OutfitSlot);
        Assert.Empty(set.DresserPieces);
        Assert.Equal(2, set.BagPieces.Count);
    }

    [Fact]
    public void ACarriedUniquePieceWithMateriaIsLeftOutAndTheDresserCopyStays()
    {
        var plan = SetRegroupPlan.Candidates(
            [FiveSet],
            [InOutfit(103, 40), Loose(101, 1), Loose(102, 2)],
            [Bag(101, 7, materia: 1)],
            id => $"Set {id}",
            isUnique: id => id == 101);

        var set = Assert.Single(plan);
        Assert.Equal([102u], set.DresserPieces.Select(p => p.ItemId));
        Assert.Empty(set.BagPieces);
        Assert.Equal(1, set.BagPiecesLeftOut);
    }

    [Fact]
    public void ACompleteSetLooseInTheDresserBecomesANewOutfit()
    {
        var plan = Plan([FiveSet], [Loose(101, 1), Loose(102, 2), Loose(103, 3), Loose(104, 4), Loose(105, 5)]);

        var set = Assert.Single(plan);
        Assert.Null(set.OutfitSlot);
        Assert.Equal([101u, 102u, 103u, 104u, 105u], set.DresserPieces.Select(p => p.ItemId));
        Assert.Equal(5, set.PrismCost);
        Assert.Equal(5, set.PiecesAfter);
        Assert.Equal(5, set.TotalPieces);
        Assert.True(set.SelectedByDefault);
    }

    [Fact]
    public void TwoLoosePiecesMakeAPartialOutfitButOneAloneDoesNot()
    {
        Assert.Equal(2, Assert.Single(Plan([FiveSet], [Loose(102, 2), Loose(104, 4)])).PrismCost);
        Assert.Empty(Plan([FiveSet], [Loose(102, 2)]));
    }

    [Fact]
    public void ALoosePieceIsAddedToTheOutfitThatAlreadyExists()
    {
        var plan = Plan([FiveSet], [InOutfit(101, 40), InOutfit(102, 40), Loose(103, 3), Loose(102, 9)]);

        var set = Assert.Single(plan);
        Assert.Equal((ushort)40, set.OutfitSlot);
        Assert.Equal(2, set.PiecesInOutfit);

        // 102 is in the outfit already, so its loose copy is not wanted.
        Assert.Equal([103u], set.DresserPieces.Select(p => p.ItemId));
        Assert.Equal(3, set.PiecesAfter);
    }

    [Fact]
    public void SafeBagPiecesCompleteTheSetAndUnsafeOnesAreLeftOut()
    {
        var plan = Plan(
            [FiveSet],
            [Loose(101, 1), Loose(102, 2)],
            [Bag(103, 10), Bag(104, 11, materia: 2), Bag(105, 12, gearSet: true)]);

        var set = Assert.Single(plan);
        Assert.Equal([103u], set.BagPieces.Select(p => p.ItemId));
        Assert.Equal(2, set.BagPiecesLeftOut);
        Assert.Equal(3, set.PrismCost);
        Assert.Contains("2 bag pieces left out", set.Note);
    }

    // A set with nothing in the dresser can still become an outfit, from what is carried.
    [Fact]
    public void CarriedPiecesAloneMakeANewOutfit()
    {
        var set = Assert.Single(Plan([FiveSet], [], [Bag(101, 1), Bag(102, 2), Bag(103, 3)]));

        Assert.Null(set.OutfitSlot);
        Assert.Empty(set.DresserPieces);
        Assert.Equal([101u, 102u, 103u], set.BagPieces.Select(p => p.ItemId));
        Assert.Equal(3, set.PrismCost);
        Assert.True(set.SelectedByDefault);
        Assert.Contains("Nothing of this set is in the dresser yet.", set.Note);
    }

    [Fact]
    public void OneCarriedPieceAloneIsNotEnoughForANewOutfit()
    {
        Assert.Empty(Plan([FiveSet], [], [Bag(101, 1)]));
    }

    [Fact]
    public void ANewOutfitFromCarriedPiecesLeavesTheArmouryChestAlone()
    {
        // 3201 is an Armoury Chest section; the inventory bags are 0 to 3.
        var inArmoury = new BagPiece(103, 3201, 4, false, 0, false);

        var set = Assert.Single(Plan([FiveSet], [], [Bag(101, 1), Bag(102, 2), inArmoury]));

        Assert.Equal([101u, 102u], set.BagPieces.Select(p => p.ItemId));
        Assert.Empty(Plan([FiveSet], [], [Bag(101, 1), inArmoury]));
    }

    [Fact]
    public void ANewOutfitFromCarriedPiecesLeavesWhatTheArmoireCanHold()
    {
        var plan = SetRegroupPlan.Candidates(
            [FiveSet], [], [Bag(101, 1), Bag(102, 2), Bag(103, 3)], id => $"Set {id}",
            armoireCanHold: id => id == 102);

        Assert.Equal([101u, 103u], Assert.Single(plan).BagPieces.Select(p => p.ItemId));
    }

    [Fact]
    public void ANewOutfitFromCarriedPiecesLeavesMateriaAndGearSetPieces()
    {
        var plan = Plan([FiveSet], [], [Bag(101, 1), Bag(102, 2, materia: 1), Bag(103, 3, gearSet: true), Bag(104, 4)]);

        Assert.Equal([101u, 104u], Assert.Single(plan).BagPieces.Select(p => p.ItemId));
    }

    [Fact]
    public void ASetInTheDresserStillTakesPiecesFromTheArmouryChest()
    {
        var inArmoury = new BagPiece(103, 3201, 4, false, 0, false);

        var set = Assert.Single(Plan([FiveSet], [Loose(101, 1), Loose(102, 2)], [inArmoury]));

        Assert.Equal([103u], set.BagPieces.Select(p => p.ItemId));
    }

    [Fact]
    public void OneLoosePieceAndABagPieceAreEnoughForANewOutfit()
    {
        var set = Assert.Single(Plan([FiveSet], [Loose(101, 1)], [Bag(102, 7)]));

        Assert.Single(set.DresserPieces);
        Assert.Single(set.BagPieces);
    }

    [Fact]
    public void DyedPiecesGoInAndTheSetSaysTheDyeIsLost()
    {
        var set = Assert.Single(Plan([FiveSet], [Loose(101, 1, stain0: 7), Loose(102, 2)]));

        Assert.Equal(1, set.DyedPieces);
        Assert.True(set.SelectedByDefault);
        Assert.Contains("1 dyed piece will lose the dye", set.Note);
    }

    [Fact]
    public void AnUndyedCopyIsUsedBeforeADyedOne()
    {
        var set = Assert.Single(Plan([FiveSet], [Loose(101, 1, stain0: 7), Loose(101, 8), Loose(102, 2)]));

        Assert.Equal((ushort)8, set.DresserPieces.Single(p => p.ItemId == 101).DresserSlot);
        Assert.Equal(0, set.DyedPieces);
    }

    [Fact]
    public void APieceSharedByTwoSetsIsPromisedToOnlyOne()
    {
        var other = new SetDefinition(9100, [0, 0, 101, 201, 0, 0, 0, 0, 0, 0, 0]);
        var plan = Plan([FiveSet, other], [Loose(101, 1), Loose(102, 2), Loose(103, 3), Loose(201, 20)]);

        // The bigger set takes 101; the other is left with one piece, which is not enough.
        var set = Assert.Single(plan);
        Assert.Equal(9000u, set.SetItemId);
        Assert.Equal(3, set.DresserPieces.Count);
    }

    [Fact]
    public void NoMoreThanNinePiecesAreHandedOverAtOnce()
    {
        var big = new SetDefinition(9200, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11]);
        var dresser = Enumerable.Range(1, 11).Select(i => Loose((uint)i, (ushort)i));

        Assert.Equal(9, Assert.Single(Plan([big], dresser)).PrismCost);
    }
}

public class SetRegroupBatchTests
{
    private const int Reserve = 5;
    private const int BagSize = 40;

    // A dresser and bags that behave like the game's: a piece taken out only shows up in
    // the bags once the "server" answers, and an outfit is only built from carried pieces.
    private sealed class FakeGame : ISetActions
    {
        public readonly Dictionary<ushort, (uint Item, byte Stain0, byte Stain1)> Dresser = new();
        public readonly Dictionary<uint, (ushort Slot, HashSet<uint> Pieces)> Outfits = new();
        public readonly Dictionary<(int Container, int Slot), uint> Bags = new();
        public readonly List<ushort> RestoreCalls = [];
        public readonly List<(uint SetItemId, ushort? OutfitSlot, List<(int Container, int Slot)> Pieces)> StoreCalls = [];
        public readonly HashSet<uint> CarriedUniques = [];
        public readonly HashSet<ushort> RefusedRestores = [];
        public readonly Dictionary<ushort, int> RefusalsLeft = new();
        private readonly List<ushort> pending = [];
        public int Prisms = 100;
        public bool AnswerAtOnce = true;
        public bool RefuseStore;
        public int StoreRefusalsLeft;
        public bool StoreLands = true;

        // What a bag slot shows when it is not the plain copy the tests otherwise use.
        public readonly Dictionary<(int Container, int Slot), BagPiece> OtherCopy = new();

        public bool IsDresserOpen { get; set; } = true;

        public bool SlotHolds(ushort slot, uint itemId, byte stain0, byte stain1) =>
            Dresser.TryGetValue(slot, out var held) && held == (itemId, stain0, stain1);

        public RestoreRoom RoomFor(uint itemId) => new(BagSize - Bags.Count, Reserve, "your inventory");
        public bool IsUnique(uint itemId) => CarriedUniques.Contains(itemId);
        public bool AlreadyCarriesUnique(uint itemId) => CarriedUniques.Contains(itemId);

        public bool Restore(ushort slot)
        {
            RestoreCalls.Add(slot);
            if (RefusedRestores.Contains(slot)) return false;
            if (RefusalsLeft.GetValueOrDefault(slot) > 0)
            {
                RefusalsLeft[slot]--;
                return false;
            }
            pending.Add(slot);
            if (AnswerAtOnce) Answer();
            return true;
        }

        public void Answer()
        {
            foreach (var slot in pending)
            {
                var item = Dresser[slot].Item;
                Dresser.Remove(slot);
                var free = Enumerable.Range(0, BagSize).First(i => !Bags.ContainsKey((0, i)));
                Bags[(0, free)] = item;
            }
            pending.Clear();
        }

        public string ItemName(uint itemId) => $"Item {itemId}";
        public string OtherCopies(uint itemId, ushort dresserSlot) => OtherCopiesText;
        public string OtherCopiesText = "";

        public uint DresserItemAt(ushort slot)
        {
            foreach (var (setId, outfit) in Outfits)
                if (outfit.Slot == slot) return setId;
            return Dresser.TryGetValue(slot, out var held) ? held.Item : 0;
        }

        public IReadOnlyList<(int Container, int Slot)> SlotsHolding(uint itemId) =>
            Bags.Where(b => b.Value == itemId).Select(b => b.Key).OrderBy(k => k.Slot).ToList();

        public bool BagSlotHolds(int container, int slot, uint itemId) =>
            Bags.TryGetValue((container, slot), out var held) && held == itemId;

        public BagPiece? BagPieceAt(int container, int slot) =>
            !Bags.TryGetValue((container, slot), out var held) ? null
            : OtherCopy.GetValueOrDefault((container, slot)) ?? new BagPiece(held, container, slot, false, 0, false);

        public int GlamourPrisms() => Prisms;

        public bool StoreOutfit(uint setItemId, ushort? outfitSlot, IReadOnlyList<(int Container, int Slot)> pieces)
        {
            StoreCalls.Add((setItemId, outfitSlot, pieces.ToList()));
            if (RefuseStore) return false;
            if (StoreRefusalsLeft > 0)
            {
                StoreRefusalsLeft--;
                return false;
            }
            if (!StoreLands) return true;

            if (!Outfits.TryGetValue(setItemId, out var outfit))
                outfit = ((ushort)(500 + Outfits.Count), new HashSet<uint>());
            foreach (var piece in pieces)
            {
                outfit.Pieces.Add(Bags[piece]);
                Bags.Remove(piece);
            }
            Outfits[setItemId] = outfit;
            Prisms -= pieces.Count;
            return true;
        }

        public bool OutfitHolds(uint setItemId, IReadOnlyCollection<uint> pieceIds) =>
            Outfits.TryGetValue(setItemId, out var outfit) && pieceIds.All(outfit.Pieces.Contains);
    }

    private sealed class Rig
    {
        public readonly FakeGame Game = new();
        public readonly HaltSwitch Halt = new();
        public readonly ActionLog Log = new();
        public readonly TaskRunner Runner;
        public TimeSpan Time = TimeSpan.Zero;
        public DateTimeOffset Wall = DateTimeOffset.UnixEpoch;

        // One attempt per piece unless a test is about asking again.
        public int MaxAttempts = 1;

        // How many glamour prisms the batch is told to leave alone.
        public int PrismReserve;
        private readonly ActionPacer pacer;

        public Rig()
        {
            pacer = new ActionPacer(Halt, () => 1000, () => Time);
            Runner = new TaskRunner(Halt, () => Wall);
        }

        // A set whose pieces sit loose in the dresser at the given slots.
        public SetCandidate LooseSet(uint setItemId, params (uint ItemId, ushort Slot)[] pieces)
        {
            foreach (var (itemId, slot) in pieces) Game.Dresser[slot] = (itemId, 0, 0);
            return new SetCandidate(
                setItemId, $"Set {setItemId}", 5, null, 0,
                pieces.Select(p => new DresserPiece(p.ItemId, p.Slot, 0, 0)).ToList(), [], 0, true, "");
        }

        // A set whose pieces are all carried already, in the bags.
        public SetCandidate CarriedSet(uint setItemId, params uint[] itemIds)
        {
            var pieces = new List<BagPiece>();
            foreach (var itemId in itemIds)
            {
                var slot = Enumerable.Range(0, BagSize).First(i => !Game.Bags.ContainsKey((0, i)));
                Game.Bags[(0, slot)] = itemId;
                pieces.Add(new BagPiece(itemId, 0, slot, false, 0, false));
            }
            return new SetCandidate(setItemId, $"Set {setItemId}", 5, null, 0, [], pieces, 0, true, "");
        }

        public void Start(params SetCandidate[] picks) =>
            Runner.Start(new SetRegroupBatch(Game, pacer, Log, MaxAttempts, PrismReserve).Build(picks));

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
    }

    [Fact]
    public void TakesTheLoosePiecesOutThenStoresThemAsOneNewOutfit()
    {
        var rig = new Rig();
        var set = rig.LooseSet(9000, (101, 1), (102, 2), (103, 3));

        rig.Start(set);
        rig.RunToEnd();

        Assert.Equal([1, 2, 3], rig.Game.RestoreCalls.Select(s => (int)s));
        var call = Assert.Single(rig.Game.StoreCalls);
        Assert.Equal(9000u, call.SetItemId);
        Assert.Null(call.OutfitSlot);
        Assert.Equal(3, call.Pieces.Count);

        Assert.Empty(rig.Game.Dresser);
        Assert.Empty(rig.Game.Bags);
        Assert.Equal([101u, 102u, 103u], rig.Game.Outfits[9000].Pieces.Order());
        Assert.Equal(97, rig.Game.Prisms);
        Assert.False(rig.Halt.IsHalted);
        Assert.Equal("1 outfit, 3 pieces and glamour prisms, 0 sets skipped, 0 not started.", rig.Log.Snapshot()[^1].Detail);
    }

    [Fact]
    public void PiecesAreAddedToAnOutfitThatAlreadyExists()
    {
        var rig = new Rig();
        rig.Game.Outfits[9000] = (40, [101]);
        rig.Game.Dresser[3] = (103, 0, 0);
        var set = new SetCandidate(9000, "Set 9000", 5, 40, 1, [new DresserPiece(103, 3, 0, 0)], [], 0, true, "");

        rig.Start(set);
        rig.RunToEnd();

        var call = Assert.Single(rig.Game.StoreCalls);
        Assert.Equal((ushort)40, call.OutfitSlot);
        Assert.Equal([101u, 103u], rig.Game.Outfits[9000].Pieces.Order());
        Assert.False(rig.Halt.IsHalted);
    }

    [Fact]
    public void ACarriedPieceIsUsedWhereItIs()
    {
        var rig = new Rig();
        rig.Game.Dresser[1] = (101, 0, 0);
        rig.Game.Bags[(0, 30)] = 102;
        var set = new SetCandidate(
            9000, "Set 9000", 5, null, 0,
            [new DresserPiece(101, 1, 0, 0)], [new BagPiece(102, 0, 30, false, 0, false)], 0, true, "");

        rig.Start(set);
        rig.RunToEnd();

        Assert.Equal([1], rig.Game.RestoreCalls.Select(s => (int)s));
        Assert.Contains((0, 30), Assert.Single(rig.Game.StoreCalls).Pieces);
        Assert.Equal([101u, 102u], rig.Game.Outfits[9000].Pieces.Order());
        Assert.Empty(rig.Game.Bags);
    }

    // The outfit must be told the slot the piece arrived in, not one that held a copy before.
    [Fact]
    public void ThePieceThatArrivedIsUsedNotACopyAlreadyCarried()
    {
        var rig = new Rig();
        rig.Game.Bags[(0, 0)] = 101;
        var set = rig.LooseSet(9000, (101, 1), (102, 2));

        rig.Start(set);
        rig.RunToEnd();

        var call = Assert.Single(rig.Game.StoreCalls);
        Assert.DoesNotContain((0, 0), call.Pieces);
        Assert.Equal(101u, rig.Game.Bags[(0, 0)]);
        Assert.Equal([101u, 102u], rig.Game.Outfits[9000].Pieces.Order());
    }

    [Fact]
    public void NothingIsStoredBeforeEveryPieceHasArrivedInTheBags()
    {
        var rig = new Rig();
        rig.Game.AnswerAtOnce = false;
        rig.Start(rig.LooseSet(9000, (101, 1), (102, 2)));

        for (var frame = 0; frame < 6; frame++) rig.Frame();
        Assert.Equal([1], rig.Game.RestoreCalls.Select(s => (int)s));
        Assert.Empty(rig.Game.StoreCalls);

        rig.Game.AnswerAtOnce = true;
        rig.Game.Answer();
        rig.RunToEnd();
        Assert.Single(rig.Game.StoreCalls);
        Assert.False(rig.Halt.IsHalted);
    }

    [Fact]
    public void APieceThatNeverArrivesHaltsAndNothingIsStored()
    {
        var rig = new Rig();
        rig.Game.AnswerAtOnce = false;
        rig.Start(rig.LooseSet(9000, (101, 1), (102, 2)));

        rig.RunToEnd();

        Assert.True(rig.Halt.IsHalted);
        Assert.StartsWith("Failed: Timed out: Find Item 101", rig.Halt.Reason);
        Assert.Empty(rig.Game.StoreCalls);
    }

    [Fact]
    public void AUniquePieceAlreadyCarriedStaysLooseAndTheRestIsStored()
    {
        var rig = new Rig();
        var set = rig.LooseSet(9000, (101, 1), (102, 2), (103, 3));
        rig.Game.CarriedUniques.Add(102);

        rig.Start(set);
        rig.RunToEnd();

        Assert.Equal([1, 3], rig.Game.RestoreCalls.Select(s => (int)s));
        Assert.Equal(2, Assert.Single(rig.Game.StoreCalls).Pieces.Count);
        Assert.Equal((102u, (byte)0, (byte)0), rig.Game.Dresser[2]);
        Assert.False(rig.Halt.IsHalted);
    }

    [Fact]
    public void APieceTheGameWillNotTakeOutStaysLooseAndTheRestIsStored()
    {
        var rig = new Rig();
        var set = rig.LooseSet(9000, (101, 1), (102, 2), (103, 3));
        rig.Game.RefusedRestores.Add(1);

        rig.Start(set);
        rig.RunToEnd();

        Assert.Equal([102u, 103u], rig.Game.Outfits[9000].Pieces.Order());
        Assert.True(rig.Game.Dresser.ContainsKey(1));
        Assert.False(rig.Halt.IsHalted);
    }

    [Fact]
    public void APieceTheGameRefusesAtFirstIsAskedForAgainAndGoesIntoTheOutfit()
    {
        var rig = new Rig { MaxAttempts = 5 };
        var set = rig.LooseSet(9000, (101, 1), (102, 2));
        rig.Game.RefusalsLeft[1] = 2;

        rig.Start(set);
        rig.RunToEnd();

        Assert.Equal([1, 1, 1, 2], rig.Game.RestoreCalls.Select(s => (int)s));
        Assert.Equal([101u, 102u], rig.Game.Outfits[9000].Pieces.Order());
        Assert.False(rig.Halt.IsHalted);
    }

    [Fact]
    public void AnOutfitTheGameRefusesAtFirstIsAskedForAgain()
    {
        var rig = new Rig { MaxAttempts = 5 };
        rig.Game.StoreRefusalsLeft = 2;
        rig.Start(rig.LooseSet(9000, (101, 1), (102, 2)));

        rig.RunToEnd();

        Assert.False(rig.Halt.IsHalted);
        Assert.Equal(3, rig.Game.StoreCalls.Count);
        Assert.Equal([101u, 102u], rig.Game.Outfits[9000].Pieces.Order());
        Assert.Contains(rig.Log.Snapshot(), e => e.Outcome == "Sent" && e.Detail.EndsWith("On attempt 3."));
    }

    [Fact]
    public void ARefusedOutfitFromCarriedPiecesIsSkippedAndTheNextSetGoesOn()
    {
        var rig = new Rig { MaxAttempts = 3 };
        rig.Game.StoreRefusalsLeft = 3;
        rig.Start(rig.CarriedSet(9000, 101, 102), rig.CarriedSet(9100, 201, 202));

        rig.RunToEnd();

        Assert.False(rig.Halt.IsHalted);
        Assert.Equal(4, rig.Game.StoreCalls.Count);
        Assert.False(rig.Game.Outfits.ContainsKey(9000));
        Assert.Equal([201u, 202u], rig.Game.Outfits[9100].Pieces.Order());

        var skipped = Assert.Single(rig.Log.Snapshot(), e => e.Outcome == "Skipped");
        Assert.Equal("Set 9000", skipped.Item);
        Assert.Contains("3 times", skipped.Detail);
        Assert.Contains("a new outfit from 2 pieces: Item 101, Item 102", skipped.Detail);
        Assert.Equal("1 outfit, 2 pieces and glamour prisms, 1 sets skipped, 0 not started.", rig.Log.Snapshot()[^1].Detail);
    }

    [Fact]
    public void ARefusedOutfitHaltsAndSaysThePiecesAreInTheInventory()
    {
        var rig = new Rig();
        rig.Game.RefuseStore = true;
        rig.Start(rig.LooseSet(9000, (101, 1), (102, 2)), rig.LooseSet(9100, (201, 11), (202, 12)));

        rig.RunToEnd();

        Assert.True(rig.Halt.IsHalted);
        Assert.Contains("The game refused to store Set 9000 as an outfit", rig.Halt.Reason);
        Assert.Contains("2 of its pieces are in your inventory, not lost", rig.Halt.Reason);
        Assert.Single(rig.Game.StoreCalls);

        // The next set was never touched.
        Assert.Equal([1, 2], rig.Game.RestoreCalls.Select(s => (int)s));
        Assert.Equal(2, rig.Game.Bags.Count);
    }

    [Fact]
    public void AnOutfitThatNeverShowsUpHaltsAndIsNotSentAgain()
    {
        var rig = new Rig();
        rig.Game.StoreLands = false;
        rig.Start(rig.LooseSet(9000, (101, 1), (102, 2)));

        rig.RunToEnd();

        Assert.True(rig.Halt.IsHalted);
        Assert.StartsWith("Failed: Timed out: Confirm Set 9000", rig.Halt.Reason);
        Assert.Single(rig.Game.StoreCalls);
    }

    [Fact]
    public void EndsCleanlyBeforeTouchingASetThereAreNoPrismsFor()
    {
        var rig = new Rig();
        rig.Game.Prisms = 3;
        rig.Start(rig.LooseSet(9000, (101, 1), (102, 2)), rig.LooseSet(9100, (201, 11), (202, 12)));

        rig.RunToEnd();

        Assert.Equal([1, 2], rig.Game.RestoreCalls.Select(s => (int)s));
        Assert.Single(rig.Game.StoreCalls);
        Assert.Equal(1, rig.Game.Prisms);
        Assert.False(rig.Halt.IsHalted);

        var last = rig.Log.Snapshot()[^1];
        Assert.Equal("Ended early", last.Outcome);
        Assert.Contains("1 glamour prisms left; Set 9100 needs 2.", last.Detail);
        Assert.True(rig.Game.Dresser.ContainsKey(11));
    }

    [Fact]
    public void ThePrismReserveIsLeftAlone()
    {
        var rig = new Rig { PrismReserve = 10 };
        rig.Game.Prisms = 13;
        rig.Start(rig.LooseSet(9000, (101, 1), (102, 2)), rig.LooseSet(9100, (201, 11), (202, 12)));

        rig.RunToEnd();

        // The first set takes 13 down to 11; the second would take it under the 10 to keep.
        Assert.Equal([9000u], rig.Game.StoreCalls.Select(c => c.SetItemId));
        Assert.Equal(11, rig.Game.Prisms);
        Assert.False(rig.Halt.IsHalted);

        var last = rig.Log.Snapshot()[^1];
        Assert.Equal("Ended early", last.Outcome);
        Assert.Contains("11 glamour prisms left; Set 9100 needs 2 and the batch keeps 10.", last.Detail);
        Assert.True(rig.Game.Dresser.ContainsKey(11));
    }

    [Fact]
    public void ASetThatWouldEndExactlyOnTheReserveStillGoes()
    {
        var rig = new Rig { PrismReserve = 10 };
        rig.Game.Prisms = 12;
        rig.Start(rig.LooseSet(9000, (101, 1), (102, 2)));

        rig.RunToEnd();

        Assert.Single(rig.Game.StoreCalls);
        Assert.Equal(10, rig.Game.Prisms);
    }

    [Fact]
    public void EndsCleanlyWhenThereIsNoRoomToTakeTheLoosePiecesOut()
    {
        var rig = new Rig();
        for (var i = 0; i < BagSize - Reserve - 1; i++) rig.Game.Bags[(0, i)] = 5000u + (uint)i;
        rig.Start(rig.LooseSet(9000, (101, 1), (102, 2)));

        rig.RunToEnd();

        Assert.Empty(rig.Game.RestoreCalls);
        Assert.Empty(rig.Game.StoreCalls);
        Assert.False(rig.Halt.IsHalted);
        Assert.Equal("Ended early", rig.Log.Snapshot()[^1].Outcome);
    }

    [Fact]
    public void ClosingTheDresserPartWayHaltsAndSaysWhereThePiecesAre()
    {
        var rig = new Rig();
        rig.Start(rig.LooseSet(9000, (101, 1), (102, 2), (103, 3)));

        for (var frame = 0; frame < 4; frame++) rig.Frame();
        rig.Game.IsDresserOpen = false;
        rig.RunToEnd();

        Assert.True(rig.Halt.IsHalted);
        Assert.Contains("The Glamour Dresser was closed", rig.Halt.Reason);
        Assert.Empty(rig.Game.StoreCalls);
        Assert.NotEmpty(rig.Game.Bags);
    }

    [Fact]
    public void HaltsWhenALoosePieceIsNoLongerInItsDresserSlot()
    {
        var rig = new Rig();
        var set = rig.LooseSet(9000, (101, 1), (102, 2));
        rig.Game.Dresser[2] = (4242, 0, 0);

        rig.Start(set);
        rig.RunToEnd();

        Assert.True(rig.Halt.IsHalted);
        Assert.Contains("Dresser slot 2 no longer holds Item 102", rig.Halt.Reason);
        Assert.Contains("1 of its pieces are in your inventory, not lost", rig.Halt.Reason);
        Assert.Empty(rig.Game.StoreCalls);
    }

    [Fact]
    public void HaltsWhenTheOutfitToAddToIsGone()
    {
        var rig = new Rig();
        rig.Game.Dresser[3] = (103, 0, 0);
        var set = new SetCandidate(9000, "Set 9000", 5, 40, 1, [new DresserPiece(103, 3, 0, 0)], [], 0, true, "");

        rig.Start(set);
        rig.RunToEnd();

        Assert.True(rig.Halt.IsHalted);
        Assert.Contains("is no longer in dresser slot 40", rig.Halt.Reason);
        Assert.Empty(rig.Game.RestoreCalls);
    }

    [Fact]
    public void AStopMidSetSendsNothingMore()
    {
        var rig = new Rig();
        rig.Start(rig.LooseSet(9000, (101, 1), (102, 2), (103, 3)));

        for (var frame = 0; frame < 3; frame++) rig.Frame();
        var before = rig.Game.RestoreCalls.Count;
        rig.Halt.Halt("STOP button");
        rig.Time += TimeSpan.FromMinutes(1);
        rig.RunToEnd();

        Assert.Equal(before, rig.Game.RestoreCalls.Count);
        Assert.Empty(rig.Game.StoreCalls);
        Assert.Equal("Stopped", rig.Runner.Status);
    }

    [Fact]
    public void ACarriedPieceThatIsAnotherCopyNowIsLeftOutAndTheRestIsStored()
    {
        var rig = new Rig();
        var set = rig.CarriedSet(9000, 101, 102, 103);
        rig.Game.OtherCopy[(0, 1)] = set.BagPieces[1] with { MateriaCount = 2 };

        rig.Start(set);
        rig.RunToEnd();

        Assert.False(rig.Halt.IsHalted);
        Assert.Equal([101u, 103u], rig.Game.Outfits[9000].Pieces.Order());
        Assert.Equal([102u], rig.Game.Bags.Values.Order());
        Assert.Contains(rig.Log.Snapshot(), e => e.Outcome == "Left out" && e.Item == "Item 102");
    }

    [Fact]
    public void ASetWithOnePieceLeftIsSkippedBeforeAnythingMoves()
    {
        var rig = new Rig();
        rig.Game.Dresser[1] = (101, 0, 0);
        var set = new SetCandidate(
            9000, "Set 9000", 5, null, 0,
            [new DresserPiece(101, 1, 0, 0)], [new BagPiece(102, 0, 30, false, 0, false)], 0, true, "");

        rig.Start(set);
        rig.RunToEnd();

        Assert.False(rig.Halt.IsHalted);
        Assert.Empty(rig.Game.RestoreCalls);
        Assert.Empty(rig.Game.StoreCalls);
        Assert.Contains("Nothing of it has moved", Assert.Single(rig.Log.Snapshot(), e => e.Outcome == "Skipped").Detail);
        Assert.Equal(100, rig.Game.Prisms);
    }

    [Fact]
    public void AnOutfitOfOnePieceIsNotMadeWhenTheOtherPieceDropsOut()
    {
        var rig = new Rig();
        rig.Game.RefusedRestores.Add(2);
        rig.Start(rig.LooseSet(9000, (101, 1), (102, 2)));

        rig.RunToEnd();

        Assert.False(rig.Halt.IsHalted);
        Assert.Empty(rig.Game.StoreCalls);
        Assert.Equal(100, rig.Game.Prisms);
        Assert.Contains("Item 101 came out of the dresser",
            Assert.Single(rig.Log.Snapshot(), e => e.Outcome == "Skipped").Detail);
    }

    [Fact]
    public void TwoSetsAreDoneOneAfterTheOther()
    {
        var rig = new Rig();
        rig.Start(rig.LooseSet(9000, (101, 1), (102, 2)), rig.LooseSet(9100, (201, 11), (202, 12)));

        rig.RunToEnd();

        Assert.Equal([9000u, 9100u], rig.Game.StoreCalls.Select(c => c.SetItemId));
        Assert.Empty(rig.Game.Dresser);
        Assert.Empty(rig.Game.Bags);
        Assert.Equal(96, rig.Game.Prisms);
    }
}
