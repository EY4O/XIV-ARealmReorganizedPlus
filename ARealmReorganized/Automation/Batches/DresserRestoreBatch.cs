using System;
using System.Collections.Generic;
using ARealmReorganized.Automation.Engine;

namespace ARealmReorganized.Automation.Batches;

// The room where a copy taken out of the dresser would land: how many slots are free
// there, how many of them the batch leaves alone, and what the place is called.
public readonly record struct RestoreRoom(int Free, int Reserve, string Where);

// What the batch needs from the game. Kept behind an interface so the order of checks,
// waits and moves can be tested without the game.
public interface IDresserActions
{
    bool IsDresserOpen { get; }

    // True while the dresser slot still holds exactly this item with these dyes.
    bool SlotHolds(ushort slot, uint itemId, byte stain0, byte stain1);

    // True while the game has the dresser's contents in memory. Without them every slot
    // looks empty, which must never pass for a copy that has left.
    bool CanReadDresser => true;

    // The room for a copy of this item, wherever the game would put it.
    RestoreRoom RoomFor(uint itemId);

    bool IsUnique(uint itemId);

    // True when the item is unique and the player already carries one where we can see
    // it, which the game refuses to double up.
    bool AlreadyCarriesUnique(uint itemId);

    // Asks the game to move the item in this dresser slot to the inventory. False when
    // the game refused, in which case it sent nothing and the item has not moved.
    bool Restore(ushort slot);

    // The same two for a piece folded into an outfit. The outfit sits in one dresser slot
    // under its own item id, and the piece is told by its position in the set's own list
    // of pieces. Read off a recording of pieces taken out of an outfit by hand.
    bool OutfitHolds(ushort slot, uint outfitItemId, int position) => false;
    bool RestoreFromOutfit(ushort slot, int position, uint pieceItemId) => false;

    string ItemName(uint itemId);

    // In words, what is known about the copy in this dresser slot and about other copies
    // of the item. For the log, when the game will not give a copy up: the game does not
    // say why, so the line has to carry whatever could explain it.
    string OtherCopies(uint itemId, ushort dresserSlot);
}

// Takes the picked copies out of the Glamour Dresser, one at a time. Each copy is checked
// to still be where the scan saw it, sent once at the pacer's rhythm, and then waited on
// until the game shows the slot has changed. Nothing here can destroy an item: the only
// move is dresser to inventory.
//
// The game says no to roughly every third request, with no message, and then yes to the
// same request a moment later. Saved logs showed it: asked once per copy, most copies of
// a stubborn list were refused run after run; asked again, all thirty of thirty came out,
// none needing more than a second attempt. Why the game does this is not known. A refusal
// sends nothing, so asking again is safe, and each copy is asked for a few times, at the
// pacer's rhythm, before it is left where it is.
public sealed class DresserRestoreBatch(IDresserActions game, ActionPacer pacer, ActionLog log, int maxAttempts = 5)
{
    public const string Action = "Restore";

    // Room for every attempt at the pacer's slowest.
    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan ConfirmTimeout = TimeSpan.FromSeconds(10);

    private const int MaxSpaceRefusalsInARow = 3;

    private readonly List<RestoreCandidate> restoredPicks = [];
    private readonly List<RestoreCandidate> leftOutPicks = [];
    private readonly HashSet<string> fullPlaces = [];
    private int restored;
    private int skipped;
    private int refused;
    private int refusedForSpaceInARow;
    private string? endedEarly;

    // The copies the game has shown to be out of the dresser, as the run goes.
    public IReadOnlyList<RestoreCandidate> Restored => restoredPicks;

    // The copies the game would not give up, which stay in the dresser. Copies held back
    // only for lack of room are not among them: those can go in a later run.
    public IReadOnlyList<RestoreCandidate> LeftOut => leftOutPicks;

    public IReadOnlyList<RunStep> Build(IReadOnlyList<RestoreCandidate> picks)
    {
        var steps = new List<RunStep>(picks.Count * 2 + 1);
        foreach (var pick in picks)
        {
            var name = game.ItemName(pick.ItemId);
            var state = new PickState();
            steps.Add(new RunStep($"Restore {name}", () => Send(pick, name, state), SendTimeout));
            steps.Add(new RunStep($"Confirm {name}", () => Confirm(pick, name, state), ConfirmTimeout, EndsItem: true));
        }
        steps.Add(new RunStep("Finish", () => Finish(picks.Count), SendTimeout));
        return steps;
    }

    private StepResult Send(RestoreCandidate pick, string name, PickState state)
    {
        if (endedEarly != null)
        {
            state.Skip = true;
            return StepResult.Done;
        }

        RequireDresser();
        if (!Holds(pick))
            throw new InvalidOperationException(
                (pick.IsInOutfit
                    ? $"The outfit in dresser slot {pick.SlotIndex} no longer holds {name}."
                    : $"Dresser slot {pick.SlotIndex} no longer holds {name}.") +
                " Scan again before the next batch.");

        // A place that is full only holds back the copies bound for it; the rest go on.
        var room = game.RoomFor(pick.ItemId);
        if (room.Free <= room.Reserve)
        {
            if (fullPlaces.Add(room.Where))
                log.Record(Action, "No room",
                    $"{room.Free} free slots left in {room.Where}; the batch keeps {room.Reserve}. " +
                    "Copies bound for it stay in the dresser.");
            state.Skip = true;
            return StepResult.Done;
        }

        if (game.AlreadyCarriesUnique(pick.ItemId))
        {
            log.Record(Action, "Skipped",
                $"Unique item, and you already carry one. It stays in the dresser. {game.OtherCopies(pick.ItemId, pick.SlotIndex)}",
                name);
            state.Skip = true;
            skipped++;
            leftOutPicks.Add(pick);
            return StepResult.Done;
        }

        if (!pacer.TryAcquire(Action)) return StepResult.Wait;

        state.Attempts++;
        var sent = pick.IsInOutfit
            ? game.RestoreFromOutfit(pick.SlotIndex, pick.OutfitPosition, pick.ItemId)
            : game.Restore(pick.SlotIndex);
        if (!sent)
        {
            // Nothing was sent, so the same copy can be asked for again on a later frame.
            if (state.Attempts < maxAttempts) return StepResult.Wait;

            Refused(pick, name, state, room);
            return StepResult.Done;
        }

        refusedForSpaceInARow = 0;
        var from = pick.IsInOutfit ? $"Out of the outfit in dresser slot {pick.SlotIndex}" : $"Dresser slot {pick.SlotIndex}";
        log.Record(Action, "Sent",
            state.Attempts == 1
                ? $"{from} to the inventory."
                : $"{from} to the inventory, on attempt {state.Attempts}.",
            name);
        return StepResult.Done;
    }

    // A refusal means the game sent nothing, so the copy is still in the dresser and it is
    // safe to leave it there and carry on. The game does not say why it refused, and a
    // saved log showed that "unique, and another copy is held" does not explain it: unique
    // items with no other copy anywhere were refused, others went through. So the line
    // only reports the facts. A few refusals in a row of items that are not unique still
    // end the batch, since those are the ones a lack of room would cause.
    private void Refused(RestoreCandidate pick, string name, PickState state, RestoreRoom room)
    {
        state.Skip = true;
        skipped++;
        refused++;
        leftOutPicks.Add(pick);

        if (game.IsUnique(pick.ItemId))
        {
            log.Record(Action, "Refused",
                $"The game refused {state.Attempts} times to take it out, and does not say why. It stays in the dresser. " +
                game.OtherCopies(pick.ItemId, pick.SlotIndex),
                name);
            return;
        }

        log.Record(Action, "Refused",
            $"The game refused {state.Attempts} times with {room.Free} free slots in {room.Where}, and does not say why. " +
            "It stays in the dresser. " +
            game.OtherCopies(pick.ItemId, pick.SlotIndex),
            name);
        if (++refusedForSpaceInARow >= MaxSpaceRefusalsInARow)
            endedEarly = $"The game refused {MaxSpaceRefusalsInARow} moves in a row for lack of room.";
    }

    // The move is only done once the game itself shows the slot changed. Until then the
    // next copy does not start; if it never shows, the step times out and the run halts.
    private StepResult Confirm(RestoreCandidate pick, string name, PickState state)
    {
        if (state.Skip) return StepResult.Done;
        if (!game.CanReadDresser || Holds(pick)) return StepResult.Wait;

        restored++;
        restoredPicks.Add(pick);
        log.Record(Action, "Done",
            pick.IsInOutfit ? $"Left the outfit in dresser slot {pick.SlotIndex}." : $"Left dresser slot {pick.SlotIndex}.", name);
        return StepResult.Done;
    }

    // True while the copy is still where the scan saw it: in a slot of its own, or in its outfit.
    private bool Holds(RestoreCandidate pick) => pick.IsInOutfit
        ? game.OutfitHolds(pick.SlotIndex, pick.OutfitItemId, pick.OutfitPosition)
        : game.SlotHolds(pick.SlotIndex, pick.ItemId, pick.Stain0, pick.Stain1);

    private StepResult Finish(int picked)
    {
        var left = picked - restored - skipped;
        var skippedText = refused > 0 ? $"{skipped} skipped ({refused} refused by the game)" : $"{skipped} skipped";
        var summary = $"{restored} moved to the inventory, {skippedText}, {left} not started.";
        var reasons = new List<string>();
        if (endedEarly != null) reasons.Add(endedEarly);
        if (fullPlaces.Count > 0) reasons.Add($"No room left in {string.Join(" and ", fullPlaces)}.");
        log.Record(Action, reasons.Count > 0 ? "Ended early" : "Batch done",
            reasons.Count > 0 ? $"{string.Join(" ", reasons)} {summary}" : summary);
        return StepResult.Done;
    }

    private void RequireDresser()
    {
        if (!game.IsDresserOpen)
            throw new InvalidOperationException("The Glamour Dresser was closed. Open it before you resume.");
    }

    private sealed class PickState
    {
        public bool Skip;
        public int Attempts;
    }
}
