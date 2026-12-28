using System;
using System.Collections.Generic;
using System.Linq;
using ARealmReorganized.Automation.Engine;

namespace ARealmReorganized.Automation.Batches;

// What the regroup batch needs from the game, on top of what taking a piece out of the
// dresser already needs.
public interface ISetActions : IDresserActions
{
    // The item id in a dresser slot, 0 when the slot is empty.
    uint DresserItemAt(ushort slot);

    // Every bag and armoury slot that holds this item right now.
    IReadOnlyList<(int Container, int Slot)> SlotsHolding(uint itemId);

    bool BagSlotHolds(int container, int slot, uint itemId);

    // The copy in this bag or armoury slot as it is right now, or null when the slot is
    // empty or cannot be read.
    BagPiece? BagPieceAt(int container, int slot);

    // True while this bag can be read. An unread bag shows no items at all.
    bool CanReadBag(int container) => true;

    int GlamourPrisms();

    // Asks the game to store these carried pieces as an outfit: a new one, or into the
    // outfit already in this dresser slot. False when the game refused, in which case it
    // sent nothing and no piece has moved.
    bool StoreOutfit(uint setItemId, ushort? outfitSlot, IReadOnlyList<(int Container, int Slot)> pieces);

    // True once the dresser holds this set's outfit with all of these pieces in it.
    bool OutfitHolds(uint setItemId, IReadOnlyCollection<uint> pieceIds);
}

// Regroups sets into outfits, one set at a time, at the open Glamour Dresser.
//
// The game makes an outfit only from carried pieces. So for each set the loose dresser
// pieces are first taken out to the bags, each one waited on and then found in the bags;
// then the game's own outfit function is called once with every piece; then the dresser
// is watched until it shows the outfit holding them. Each piece that goes in costs one
// glamour prism.
//
// The game can refuse the outfit, and it does not say why. A refusal sends nothing, so
// the batch asks again a few times, as it does for a piece the game will not take out:
// a saved log of 2026-11-28 showed a refusal one second after the outfit before it was
// stored. A later log of that day showed the game refuse the same set five times, so for
// that set the reason is another one, and it is not known. If the game still refuses and pieces were taken out of the dresser for this
// set, the run halts and says so: those pieces are in the bags, not lost. If every piece
// was carried already, nothing is out of place, so the set is skipped and the batch goes on.
//
// As in the plain dresser batch, a piece the game will not take out is asked for a few
// times before it is left loose: the game refuses and then accepts the same slot.
public sealed class SetRegroupBatch(
    ISetActions game, ActionPacer pacer, ActionLog log, int maxAttempts = 5, int prismReserve = 0)
{
    public const string Action = "Outfit";

    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan ConfirmTimeout = TimeSpan.FromSeconds(10);

    private int outfits;
    private int piecesStored;
    private int setsSkipped;
    private string? endedEarly;

    public IReadOnlyList<RunStep> Build(IReadOnlyList<SetCandidate> picks)
    {
        var steps = new List<RunStep>();
        foreach (var set in picks)
        {
            var state = new SetState();
            steps.Add(new RunStep($"Check {set.Name}", () => Check(set, state), SendTimeout));
            foreach (var piece in set.DresserPieces)
            {
                var name = game.ItemName(piece.ItemId);
                var pieceState = new PieceState();
                steps.Add(new RunStep($"Take out {name}", () => TakeOut(set, piece, name, state, pieceState), SendTimeout));
                steps.Add(new RunStep($"Find {name}", () => Locate(piece, name, state, pieceState), ConfirmTimeout));
            }
            steps.Add(new RunStep($"Store {set.Name}", () => Store(set, state), SendTimeout));
            steps.Add(new RunStep($"Confirm {set.Name}", () => Confirm(set, state), ConfirmTimeout, EndsItem: true));
        }
        steps.Add(new RunStep("Finish", () => Finish(picks.Count), SendTimeout));
        return steps;
    }

    // Before anything of a set moves: the dresser is open, the outfit it adds to is still
    // there, there are prisms for every piece, and room to take the loose pieces out.
    private StepResult Check(SetCandidate set, SetState state)
    {
        if (endedEarly != null)
        {
            state.Skip = true;
            return StepResult.Done;
        }

        RequireDresser();
        if (set.OutfitSlot is { } outfitSlot && game.DresserItemAt(outfitSlot) != set.SetItemId)
            throw new InvalidOperationException(
                $"The outfit {set.Name} is no longer in dresser slot {outfitSlot}. Scan again before the next batch.");

        var prisms = game.GlamourPrisms();
        if (prisms - set.PrismCost < prismReserve)
        {
            endedEarly = $"{prisms} glamour prisms left; {set.Name} needs {set.PrismCost}" +
                         (prismReserve == 0 ? "." : $" and the batch keeps {prismReserve}.");
            state.Skip = true;
            return StepResult.Done;
        }

        // Every loose piece needs room where the game will put it, and pieces bound for
        // the same place share that room.
        var needs = new Dictionary<string, (RestoreRoom Room, int Count)>();
        foreach (var piece in set.DresserPieces)
        {
            var room = game.RoomFor(piece.ItemId);
            needs[room.Where] = (room, needs.GetValueOrDefault(room.Where).Count + 1);
        }
        foreach (var (place, need) in needs)
        {
            if (need.Room.Free - need.Count >= need.Room.Reserve) continue;
            endedEarly = $"{need.Room.Free} free slots in {place}; {set.Name} needs {need.Count} and the batch keeps {need.Room.Reserve}.";
            state.Skip = true;
            return StepResult.Done;
        }

        // Pieces already carried are used where they are, if the same copy is still there.
        foreach (var piece in set.BagPieces)
        {
            if (game.BagPieceAt(piece.Container, piece.Slot) == piece)
                state.Pieces.Add(piece);
            else
                log.Record(Action, "Left out", "No longer in the bag slot the scan saw, or the copy there changed.",
                    game.ItemName(piece.ItemId));
        }

        // Too few are left before anything has moved, so nothing has to come out.
        if (TooFew(set, state.Pieces.Count + set.DresserPieces.Count))
        {
            log.Record(Action, "Skipped", $"{TooFewText} Nothing of it has moved.", set.Name);
            state.Skip = true;
        }
        return StepResult.Done;
    }

    private const string TooFewText = "Fewer than two pieces of this set could be used, and an outfit of one piece frees no slot.";

    // A new outfit needs two pieces. One that exists already takes a single piece too.
    private static bool TooFew(SetCandidate set, int pieces) => set.OutfitSlot == null && pieces < MinPiecesForNewOutfit;

    private const int MinPiecesForNewOutfit = 2;

    private StepResult TakeOut(SetCandidate set, DresserPiece piece, string name, SetState state, PieceState pieceState)
    {
        if (state.Skip)
        {
            pieceState.Skip = true;
            return StepResult.Done;
        }

        RequireDresser();
        if (!game.SlotHolds(piece.DresserSlot, piece.ItemId, piece.Stain0, piece.Stain1))
            throw new InvalidOperationException(
                $"Dresser slot {piece.DresserSlot} no longer holds {name}. {InBags(state)}Scan again before the next batch.");

        if (game.AlreadyCarriesUnique(piece.ItemId))
        {
            log.Record(Action, "Left out", "Unique item, and you already carry one. It stays loose in the dresser.", name);
            pieceState.Skip = true;
            return StepResult.Done;
        }

        if (!pacer.TryAcquire("Restore")) return StepResult.Wait;

        // Where this item already sits, so the copy that arrives can be told apart.
        pieceState.Before = game.SlotsHolding(piece.ItemId).ToHashSet();
        pieceState.Attempts++;
        if (!game.Restore(piece.DresserSlot))
        {
            if (pieceState.Attempts < maxAttempts) return StepResult.Wait;

            log.Record(Action, "Left out",
                $"The game refused {pieceState.Attempts} times to take it out, and does not say why. It stays loose in the dresser. " +
                game.OtherCopies(piece.ItemId, piece.DresserSlot),
                name);
            pieceState.Skip = true;
            return StepResult.Done;
        }

        log.Record(Action, "Taken out", $"Dresser slot {piece.DresserSlot} to the inventory, for {set.Name}.", name);
        return StepResult.Done;
    }

    // Out of the dresser is not enough: the outfit function needs to be told which bag
    // slot the piece landed in.
    private StepResult Locate(DresserPiece piece, string name, SetState state, PieceState pieceState)
    {
        if (pieceState.Skip) return StepResult.Done;
        if (game.SlotHolds(piece.DresserSlot, piece.ItemId, piece.Stain0, piece.Stain1)) return StepResult.Wait;

        foreach (var slot in game.SlotsHolding(piece.ItemId))
        {
            if (pieceState.Before.Contains(slot)) continue;

            // Nothing in the dresser has materia, so a copy that does is not the one that
            // came out: the player put it there in the same moment.
            if (game.BagPieceAt(slot.Container, slot.Slot) is not { MateriaCount: 0 } arrived) continue;
            state.Pieces.Add(arrived);
            state.TakenOut++;
            return StepResult.Done;
        }
        return StepResult.Wait;
    }

    private StepResult Store(SetCandidate set, SetState state)
    {
        if (state.Skip)
        {
            setsSkipped++;
            return StepResult.Done;
        }

        if (state.Pieces.Count == 0)
        {
            log.Record(Action, "Skipped", "No piece of this set could be used.", set.Name);
            state.Skip = true;
            setsSkipped++;
            return StepResult.Done;
        }

        // Pieces can drop out while the others are taken out. One piece alone would spend a
        // prism on an outfit that frees no slot, so it stays where it is now.
        if (TooFew(set, state.Pieces.Count))
        {
            var where = state.TakenOut == 0 ? "It stays where it is."
                : $"{game.ItemName(state.Pieces[0].ItemId)} came out of the dresser and is in your inventory now.";
            log.Record(Action, "Skipped", $"{TooFewText} {where}", set.Name);
            state.Skip = true;
            setsSkipped++;
            return StepResult.Done;
        }

        RequireDresser(state);
        foreach (var piece in state.Pieces)
        {
            if (game.BagPieceAt(piece.Container, piece.Slot) != piece)
                throw new InvalidOperationException(
                    $"{game.ItemName(piece.ItemId)} moved or changed before {set.Name} could be stored. {InBags(state)}Scan again before the next batch.");
        }

        if (!pacer.TryAcquire(Action)) return StepResult.Wait;

        var locations = state.Pieces.Select(p => (p.Container, p.Slot)).ToList();
        state.StoreAttempts++;
        if (!game.StoreOutfit(set.SetItemId, set.OutfitSlot, locations))
        {
            // Nothing was sent, so the same outfit can be asked for again after the pace.
            if (state.StoreAttempts < maxAttempts) return StepResult.Wait;

            var asked = set.OutfitSlot == null
                ? $"a new outfit from {state.Pieces.Count} pieces"
                : $"{state.Pieces.Count} pieces into the outfit in dresser slot {set.OutfitSlot}";
            var pieces = string.Join(", ", state.Pieces.Select(p => game.ItemName(p.ItemId)));
            var times = state.StoreAttempts == 1 ? "1 time" : $"{state.StoreAttempts} times";
            if (state.TakenOut > 0)
                throw new InvalidOperationException(
                    $"The game refused to store {set.Name} as an outfit, {times} ({asked}: {pieces}). {InBags(state)}");

            log.Record(Action, "Skipped",
                $"The game refused to store it as an outfit, {times} ({asked}: {pieces}), and does not say why. " +
                "Nothing was sent. The pieces stay where they are in your inventory.",
                set.Name);
            state.Skip = true;
            setsSkipped++;
            return StepResult.Done;
        }

        var attempt = state.StoreAttempts == 1 ? "" : $" On attempt {state.StoreAttempts}.";
        log.Record(Action, "Sent",
            (set.OutfitSlot == null
                ? $"New outfit from {state.Pieces.Count} pieces."
                : $"{state.Pieces.Count} pieces into the outfit in dresser slot {set.OutfitSlot}.") + attempt,
            set.Name);
        return StepResult.Done;
    }

    // Done only once the game shows both halves: the outfit holds the pieces, and the
    // bags no longer do.
    private StepResult Confirm(SetCandidate set, SetState state)
    {
        if (state.Skip) return StepResult.Done;

        if (!game.OutfitHolds(set.SetItemId, state.Pieces.Select(p => p.ItemId).ToList())) return StepResult.Wait;
        foreach (var piece in state.Pieces)
        {
            if (!game.CanReadBag(piece.Container) || game.BagSlotHolds(piece.Container, piece.Slot, piece.ItemId)) return StepResult.Wait;
        }

        outfits++;
        piecesStored += state.Pieces.Count;
        log.Record(Action, "Done", $"{state.Pieces.Count} pieces stored, {state.Pieces.Count} glamour prisms used.", set.Name);
        return StepResult.Done;
    }

    private StepResult Finish(int picked)
    {
        var left = picked - outfits - setsSkipped;
        var summary = $"{outfits} {(outfits == 1 ? "outfit" : "outfits")}, {piecesStored} pieces and glamour prisms, " +
                      $"{setsSkipped} sets skipped, {left} not started.";
        log.Record(Action, endedEarly != null ? "Ended early" : "Batch done",
            endedEarly != null ? $"{endedEarly} {summary}" : summary);
        return StepResult.Done;
    }

    private void RequireDresser(SetState? state = null)
    {
        if (!game.IsDresserOpen)
            throw new InvalidOperationException(
                $"The Glamour Dresser was closed. {(state == null ? "" : InBags(state))}Open it before you resume.");
    }

    // What a halt has to say when it strands pieces outside the dresser.
    private static string InBags(SetState state) =>
        state.TakenOut == 0 ? "" : $"{state.TakenOut} of its pieces are in your inventory, not lost. ";

    private sealed class SetState
    {
        public readonly List<BagPiece> Pieces = [];
        public int TakenOut;
        public int StoreAttempts;
        public bool Skip;
    }

    private sealed class PieceState
    {
        public HashSet<(int Container, int Slot)> Before = [];
        public bool Skip;
        public int Attempts;
    }
}
