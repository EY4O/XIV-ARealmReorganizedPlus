using ARealmReorganized.Automation.Batches;
using ARealmReorganized.Automation.Engine;

namespace ARealmReorganized.Tests;

// Gear from the dresser can land in the bags or in an Armoury Chest section, each with
// its own room and its own slots to leave free.
public class RestoreRoomTests
{
    private sealed class Game : IDresserActions
    {
        public readonly Dictionary<ushort, uint> Dresser = new();
        public readonly Dictionary<uint, string> PlaceOf = new();
        public readonly Dictionary<string, (int Free, int Reserve)> Places = new();
        public readonly List<ushort> RestoreCalls = [];

        public bool IsDresserOpen => true;

        public bool SlotHolds(ushort slot, uint itemId, byte stain0, byte stain1) =>
            Dresser.TryGetValue(slot, out var held) && held == itemId;

        public RestoreRoom RoomFor(uint itemId)
        {
            var place = PlaceOf[itemId];
            return new RestoreRoom(Places[place].Free, Places[place].Reserve, place);
        }

        public bool IsUnique(uint itemId) => false;
        public bool AlreadyCarriesUnique(uint itemId) => false;

        public bool Restore(ushort slot)
        {
            RestoreCalls.Add(slot);
            var place = PlaceOf[Dresser[slot]];
            Places[place] = (Places[place].Free - 1, Places[place].Reserve);
            Dresser.Remove(slot);
            return true;
        }

        public string ItemName(uint itemId) => $"Item {itemId}";
        public string OtherCopies(uint itemId, ushort dresserSlot) => OtherCopiesText;
        public string OtherCopiesText = "";
    }

    private static (Game Game, ActionLog Log, HaltSwitch Halt) Run(Game game, params (uint ItemId, ushort Slot)[] picks)
    {
        var candidates = new List<RestoreCandidate>();
        foreach (var (itemId, slot) in picks)
        {
            game.Dresser[slot] = itemId;
            candidates.Add(new RestoreCandidate(itemId, slot, 0, 0, true, ""));
        }

        var halt = new HaltSwitch();
        var log = new ActionLog();
        var time = TimeSpan.Zero;
        var runner = new TaskRunner(halt);
        runner.Start(new DresserRestoreBatch(game, new ActionPacer(halt, () => 1000, () => time), log).Build(candidates));
        for (var frame = 0; frame < 400 && runner.Running; frame++)
        {
            runner.Tick();
            time += TimeSpan.FromSeconds(1);
        }
        Assert.False(runner.Running);
        return (game, log, halt);
    }

    [Fact]
    public void AFullSectionOnlyHoldsBackTheCopiesBoundForIt()
    {
        var game = new Game();
        game.Places["the Armoury Chest (Head)"] = (3, 2);
        game.Places["the Armoury Chest (Body)"] = (10, 2);
        foreach (var hat in new uint[] { 1, 2, 3 }) game.PlaceOf[hat] = "the Armoury Chest (Head)";
        foreach (var coat in new uint[] { 11, 12 }) game.PlaceOf[coat] = "the Armoury Chest (Body)";

        var (_, log, halt) = Run(game, (1, 1), (2, 2), (11, 11), (3, 3), (12, 12));

        // One hat fits before the head section is down to the two it keeps; both coats go.
        Assert.Equal([1, 11, 12], game.RestoreCalls.Select(s => (int)s));
        Assert.Equal(2, game.Places["the Armoury Chest (Head)"].Free);
        Assert.False(halt.IsHalted);

        var last = log.Snapshot()[^1];
        Assert.Equal("Ended early", last.Outcome);
        Assert.Contains("No room left in the Armoury Chest (Head).", last.Detail);
        Assert.Contains("3 moved to the inventory, 0 skipped, 2 not started.", last.Detail);
    }

    [Fact]
    public void TheNoRoomNoteIsLoggedOncePerPlace()
    {
        var game = new Game();
        game.Places["your inventory"] = (5, 5);
        foreach (var item in new uint[] { 1, 2, 3, 4 }) game.PlaceOf[item] = "your inventory";

        var (_, log, _) = Run(game, (1, 1), (2, 2), (3, 3), (4, 4));

        Assert.Empty(game.RestoreCalls);
        Assert.Single(log.Snapshot(), e => e.Outcome == "No room");
    }

    [Fact]
    public void EachPlaceKeepsItsOwnNumberOfSlotsFree()
    {
        var game = new Game();
        game.Places["your inventory"] = (7, 5);
        game.Places["the Armoury Chest (Feet)"] = (4, 2);
        foreach (var item in new uint[] { 1, 2, 3 }) game.PlaceOf[item] = "your inventory";
        foreach (var item in new uint[] { 21, 22, 23 }) game.PlaceOf[item] = "the Armoury Chest (Feet)";

        Run(game, (1, 1), (2, 2), (3, 3), (21, 21), (22, 22), (23, 23));

        Assert.Equal(5, game.Places["your inventory"].Free);
        Assert.Equal(2, game.Places["the Armoury Chest (Feet)"].Free);
        Assert.Equal([1, 2, 21, 22], game.RestoreCalls.Select(s => (int)s));
    }
}
