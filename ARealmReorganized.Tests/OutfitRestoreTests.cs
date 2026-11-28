using ARealmReorganized.Automation.Batches;
using ARealmReorganized.Automation.Engine;

namespace ARealmReorganized.Tests;

// Taking the pieces of an outfit out of the dresser, through the same batch that takes
// loose copies out.
public class OutfitRestoreTests
{
    private const uint OutfitId = 9000;
    private const ushort OutfitSlot = 49;

    // A dresser with one outfit in it, as the recorded game keeps one: a slot under the
    // outfit's own item id, and one bit per piece position that is set once it is empty.
    private sealed class FakeGame : IDresserActions
    {
        public readonly HashSet<int> PositionsInOutfit = [2, 4, 5, 6];
        public readonly HashSet<uint> LooseSlots = [];
        public readonly List<string> Sent = [];
        public readonly HashSet<uint> CarriedUnique = [];
        public int RefusalsLeft;
        public int Free = 30;

        public bool IsDresserOpen => true;

        public bool SlotHolds(ushort slot, uint itemId, byte stain0, byte stain1) => LooseSlots.Contains(slot);

        public RestoreRoom RoomFor(uint itemId) => new(Free, 5, "your bags");

        public bool IsUnique(uint itemId) => CarriedUnique.Contains(itemId);

        public bool AlreadyCarriesUnique(uint itemId) => CarriedUnique.Contains(itemId);

        public bool Restore(ushort slot)
        {
            Sent.Add($"loose {slot}");
            LooseSlots.Remove(slot);
            Free--;
            return true;
        }

        public bool OutfitHolds(ushort slot, uint outfitItemId, int position) =>
            slot == OutfitSlot && outfitItemId == OutfitId && PositionsInOutfit.Contains(position);

        public bool RestoreFromOutfit(ushort slot, int position, uint pieceItemId)
        {
            if (RefusalsLeft > 0)
            {
                RefusalsLeft--;
                return false;
            }
            Sent.Add($"outfit {slot} position {position} item {pieceItemId}");
            PositionsInOutfit.Remove(position);
            Free--;
            return true;
        }

        public string ItemName(uint itemId) => $"Item {itemId}";

        public string OtherCopies(uint itemId, ushort dresserSlot) => "";
    }

    private sealed class Rig
    {
        public readonly FakeGame Game = new();
        public readonly HaltSwitch Halt = new();
        public readonly ActionLog Log = new();
        public readonly TaskRunner Runner;
        public readonly DresserRestoreBatch Batch;
        public TimeSpan Time = TimeSpan.Zero;
        public DateTimeOffset Wall = DateTimeOffset.UnixEpoch;

        public Rig()
        {
            Runner = new TaskRunner(Halt, () => Wall);
            Batch = new DresserRestoreBatch(Game, new ActionPacer(Halt, () => 1000, () => Time), Log);
        }

        public void Run(IReadOnlyList<RestoreCandidate> picks)
        {
            Runner.Start(Batch.Build(picks));
            for (var frame = 0; frame < 6000 && Runner.Running; frame++)
            {
                Runner.Tick();
                Time += TimeSpan.FromMilliseconds(250);
                Wall += TimeSpan.FromMilliseconds(20);
            }
            Assert.False(Runner.Running);
        }
    }

    // The four pieces of the recorded outfit: head, hands, legs and feet.
    private static readonly OutfitCandidate Outfit = new(
        OutfitId, "Set 9000", OutfitSlot,
        [new OutfitPiece(102, 2, false), new OutfitPiece(104, 4, false), new OutfitPiece(105, 5, true), new OutfitPiece(106, 6, false)],
        true, "");

    [Fact]
    public void EachPieceOfAnOutfitIsACopyOfItsOwnInTheOutfitsSlot()
    {
        var pieces = OutfitToArmoirePlan.Pieces(Outfit);

        Assert.Equal([102u, 104u, 105u, 106u], pieces.Select(p => p.ItemId));
        Assert.All(pieces, p => Assert.Equal(OutfitSlot, p.SlotIndex));
        Assert.All(pieces, p => Assert.Equal(OutfitId, p.OutfitItemId));
        Assert.Equal([2, 4, 5, 6], pieces.Select(p => p.OutfitPosition));
        Assert.Equal(4, pieces.Select(p => p.Key).Distinct().Count());
        Assert.Contains("Spare copy", pieces.Single(p => p.ItemId == 105).Note);
    }

    [Fact]
    public void ThePiecesComeOutOneAtATimeByTheirPosition()
    {
        var rig = new Rig();

        rig.Run(OutfitToArmoirePlan.Pieces(Outfit));

        Assert.Equal(
            [
                "outfit 49 position 2 item 102", "outfit 49 position 4 item 104",
                "outfit 49 position 5 item 105", "outfit 49 position 6 item 106",
            ],
            rig.Game.Sent);
        Assert.Empty(rig.Game.PositionsInOutfit);
        Assert.Equal(4, rig.Batch.Restored.Count);
        Assert.False(rig.Halt.IsHalted);
    }

    [Fact]
    public void LooseCopiesAndOutfitPiecesGoThroughTheSameRun()
    {
        var rig = new Rig();
        rig.Game.LooseSlots.Add(7);
        var loose = new RestoreCandidate(301, 7, 0, 0, true, "");

        rig.Run([loose, .. OutfitToArmoirePlan.Pieces(Outfit)]);

        Assert.Equal("loose 7", rig.Game.Sent[0]);
        Assert.Equal(5, rig.Game.Sent.Count);
        Assert.Equal(5, rig.Batch.Restored.Count);
    }

    [Fact]
    public void ARefusedPieceIsAskedForAgain()
    {
        var rig = new Rig();
        rig.Game.RefusalsLeft = 2;

        rig.Run(OutfitToArmoirePlan.Pieces(Outfit));

        Assert.Empty(rig.Game.PositionsInOutfit);
        Assert.Contains(rig.Log.Snapshot(), e => e.Outcome == "Sent" && e.Detail.Contains("on attempt 3"));
        Assert.False(rig.Halt.IsHalted);
    }

    [Fact]
    public void TheRunHaltsWhenAPieceIsNoLongerInTheOutfit()
    {
        var rig = new Rig();
        rig.Game.PositionsInOutfit.Remove(4);

        rig.Run(OutfitToArmoirePlan.Pieces(Outfit));

        Assert.True(rig.Halt.IsHalted);
        Assert.Contains("The outfit in dresser slot 49 no longer holds Item 104", rig.Halt.Reason);
        Assert.Equal(["outfit 49 position 2 item 102"], rig.Game.Sent);
    }

    [Fact]
    public void AUniquePieceThatIsAlreadyCarriedStaysInTheOutfit()
    {
        var rig = new Rig();
        rig.Game.CarriedUnique.Add(104);

        rig.Run(OutfitToArmoirePlan.Pieces(Outfit));

        Assert.Contains(4, rig.Game.PositionsInOutfit);
        Assert.Equal(3, rig.Batch.Restored.Count);
        Assert.Equal([104u], rig.Batch.LeftOut.Select(p => p.ItemId));
        Assert.False(rig.Halt.IsHalted);
    }

    [Fact]
    public void WhenTheBagsAreFullTheRestOfTheOutfitWaitsForTheNextCycle()
    {
        var rig = new Rig();
        rig.Game.Free = 7;
        var pieces = OutfitToArmoirePlan.Pieces(Outfit);
        var plan = new TransferPlan(pieces);

        rig.Run(pieces);
        plan.DresserRunEnded(rig.Batch.Restored, rig.Batch.LeftOut);

        // Seven free and five kept: two pieces fit, two stay in the outfit for later.
        Assert.Equal(2, rig.Batch.Restored.Count);
        Assert.Equal([5, 6], plan.Remaining.Select(p => p.OutfitPosition));
        Assert.Equal(2, plan.TakenOut);
    }
}
