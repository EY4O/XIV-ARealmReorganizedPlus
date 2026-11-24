using ARealmReorganized.Automation.Batches;
using ARealmReorganized.Automation.Engine;
using ARealmReorganized.Models;

namespace ARealmReorganized.Tests;

public class DresserToArmoirePlanTests
{
    private static readonly IReadOnlySet<uint> NoPlates = new HashSet<uint>();

    private static DresserItem Loose(uint itemId, ushort slot, byte stain0 = 0, byte stain1 = 0) =>
        new(itemId, slot, stain0, stain1);

    private static DresserItem InOutfit(uint itemId, ushort slot) => new(itemId, slot, 0, 0, OutfitItemId: 9000);

    [Fact]
    public void AnUndyedStorableCopyIsOfferedAndTicked()
    {
        var plan = DresserToArmoirePlan.Candidates([Loose(100, 7)], _ => true, NoPlates);

        var candidate = Assert.Single(plan);
        Assert.Equal((ushort)7, candidate.SlotIndex);
        Assert.True(candidate.SelectedByDefault);
        Assert.Equal("", candidate.Note);
    }

    [Fact]
    public void AnItemTheArmoireCannotTakeIsNotOffered()
    {
        var plan = DresserToArmoirePlan.Candidates([Loose(100, 1), Loose(200, 2)], id => id == 200, NoPlates);

        Assert.Equal([200u], plan.Select(c => c.ItemId));
    }

    [Fact]
    public void APieceInsideAnOutfitIsLeftAlone()
    {
        var plan = DresserToArmoirePlan.Candidates([InOutfit(100, 4), Loose(200, 5)], _ => true, NoPlates);

        Assert.Equal([200u], plan.Select(c => c.ItemId));
    }

    [Fact]
    public void OneCopyPerItemIsOfferedAndTheUndyedOneIsPreferred()
    {
        var plan = DresserToArmoirePlan.Candidates(
            [Loose(100, 2, stain0: 5), Loose(100, 9), Loose(100, 6)], _ => true, NoPlates);

        var candidate = Assert.Single(plan);
        Assert.Equal((ushort)6, candidate.SlotIndex);
        Assert.False(candidate.IsDyed);
        Assert.True(candidate.SelectedByDefault);
    }

    [Fact]
    public void AnItemWithOnlyDyedCopiesIsOfferedButNotTicked()
    {
        var plan = DresserToArmoirePlan.Candidates([Loose(100, 8, stain1: 3), Loose(100, 4, stain0: 5)], _ => true, NoPlates);

        var candidate = Assert.Single(plan);
        Assert.Equal((ushort)4, candidate.SlotIndex);
        Assert.False(candidate.SelectedByDefault);
        Assert.Contains("Dyed", candidate.Note);
    }

    [Fact]
    public void AnItemUsedInAGlamourPlateIsTickedAndSaysSo()
    {
        var plates = new HashSet<uint> { 100 };
        var plan = DresserToArmoirePlan.Candidates([Loose(100, 1), Loose(200, 2)], _ => true, plates);

        Assert.All(plan, c => Assert.True(c.SelectedByDefault));
        Assert.Equal("Used in a glamour plate.", plan.Single(c => c.ItemId == 100).Note);
        Assert.Equal("", plan.Single(c => c.ItemId == 200).Note);
    }

    [Fact]
    public void CandidatesComeInDresserSlotOrder()
    {
        var plan = DresserToArmoirePlan.Candidates([Loose(300, 30), Loose(100, 10), Loose(200, 20)], _ => true, NoPlates);

        Assert.Equal([100u, 200u, 300u], plan.Select(c => c.ItemId));
    }
}

public class DresserRestoreBatchHandoverTests
{
    private sealed class Game : IDresserActions
    {
        public readonly Dictionary<ushort, uint> Dresser = new();
        public readonly HashSet<ushort> Refused = [];
        public bool IsDresserOpen { get; set; } = true;
        public bool SlotHolds(ushort slot, uint itemId, byte stain0, byte stain1) =>
            Dresser.TryGetValue(slot, out var held) && held == itemId;
        public RestoreRoom RoomFor(uint itemId) => new(50, 5, "your inventory");
        public bool IsUnique(uint itemId) => true;
        public bool AlreadyCarriesUnique(uint itemId) => false;
        public bool Restore(ushort slot)
        {
            if (Refused.Contains(slot)) return false;
            Dresser.Remove(slot);
            return true;
        }
        public string ItemName(uint itemId) => $"Item {itemId}";
        public string OtherCopies(uint itemId, ushort dresserSlot) => OtherCopiesText;
        public string OtherCopiesText = "";
    }

    // The armoire stage is built from this list, so it must hold what really left the
    // dresser and nothing else.
    [Fact]
    public void RestoredListsOnlyTheCopiesThatLeftTheDresser()
    {
        var game = new Game();
        var picks = new List<RestoreCandidate>();
        foreach (var slot in new ushort[] { 1, 2, 3 })
        {
            game.Dresser[slot] = 1000u + slot;
            picks.Add(new RestoreCandidate(1000u + slot, slot, 0, 0, true, ""));
        }
        game.Refused.Add(2);

        var halt = new HaltSwitch();
        var time = TimeSpan.Zero;
        var batch = new DresserRestoreBatch(game, new ActionPacer(halt, () => 1000, () => time), new ActionLog(), maxAttempts: 1);
        var runner = new TaskRunner(halt);
        runner.Start(batch.Build(picks));
        for (var frame = 0; frame < 200 && runner.Running; frame++)
        {
            runner.Tick();
            time += TimeSpan.FromSeconds(1);
        }

        Assert.Equal([1001u, 1003u], batch.Restored.Select(r => r.ItemId));
    }

    [Fact]
    public void AStoppedRunStillReportsWhatItHadMoved()
    {
        var game = new Game();
        var picks = new List<RestoreCandidate>();
        foreach (var slot in new ushort[] { 1, 2, 3 })
        {
            game.Dresser[slot] = 1000u + slot;
            picks.Add(new RestoreCandidate(1000u + slot, slot, 0, 0, true, ""));
        }

        var halt = new HaltSwitch();
        var time = TimeSpan.Zero;
        var batch = new DresserRestoreBatch(game, new ActionPacer(halt, () => 1000, () => time), new ActionLog(), maxAttempts: 1);
        var runner = new TaskRunner(halt);
        runner.Start(batch.Build(picks));
        runner.Tick();
        runner.Tick();
        halt.Halt("STOP button");
        runner.Tick();

        Assert.False(runner.Running);
        Assert.Equal([1001u], batch.Restored.Select(r => r.ItemId));
    }
}
