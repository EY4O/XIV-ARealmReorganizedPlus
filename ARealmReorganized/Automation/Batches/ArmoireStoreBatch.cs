using System;
using System.Collections.Generic;
using ARealmReorganized.Automation.Engine;

namespace ARealmReorganized.Automation.Batches;

// What the batch needs from the game. Kept behind an interface so the order of checks,
// waits and presses can be tested without the game.
public interface IArmoireActions
{
    // The armoire's "Store an item" window is open and usable.
    bool IsStoreWindowOpen { get; }

    // True while the bag slot still holds this item.
    bool SlotHolds(CarriedItem item);

    bool IsStored(uint cabinetId);

    // Chooses an entry of the window's location list.
    void SelectLocation(StoreLocation location);

    // What a click on the item's row sends. The game answers by asking for confirmation.
    void RequestStore(uint storeKey);

    // The text of the game's Yes/No dialog while one is open and ready, else null.
    string? ConfirmDialogText { get; }

    // Presses the dialog's own button. False when it could not be pressed, in which case
    // nothing was sent.
    bool PressYes();
    bool PressNo();

    string ItemName(uint itemId);

    // The item's name the way the game writes it inside a sentence, such as "pair of
    // archmage's thighboots". Empty when the game has none.
    string ItemSingular(uint itemId);
}

// Stores the picked items in the armoire, one at a time, through the armoire's own window.
// For each item: check it is still in its bag slot, show the right location, ask the
// window to store it, read the game's confirmation, and press Yes only when that
// confirmation names the item that was asked for. Then wait until the game shows the item
// in the armoire and gone from the bag.
public sealed class ArmoireStoreBatch(IArmoireActions game, ActionPacer pacer, ActionLog log)
{
    public const string Action = "Store";

    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan DialogTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan VerifyTimeout = TimeSpan.FromSeconds(10);

    private StoreLocation? shownLocation;
    private int stored;
    private int skipped;

    public IReadOnlyList<RunStep> Build(IReadOnlyList<StoreCandidate> picks)
    {
        var steps = new List<RunStep>(picks.Count * 4 + 1);
        foreach (var pick in picks)
        {
            var item = pick.Item;
            var name = game.ItemName(item.ItemId);
            var state = new PickState();
            steps.Add(new RunStep($"Find {name}", () => ShowLocation(item, name, state), SendTimeout));
            steps.Add(new RunStep($"Store {name}", () => Request(item, name, state), SendTimeout));
            steps.Add(new RunStep($"Confirm {name}", () => Answer(item, name, state), DialogTimeout));
            steps.Add(new RunStep($"Check {name}", () => Verify(item, name, state), VerifyTimeout, EndsItem: true));
        }
        steps.Add(new RunStep("Finish", () => Finish(picks.Count), SendTimeout));
        return steps;
    }

    // Makes the window list the bags this item is in. The window shows one location at a
    // time, and only asks about items in the one it is showing.
    private StepResult ShowLocation(CarriedItem item, string name, PickState state)
    {
        RequireWindow();
        if (!game.SlotHolds(item))
            throw new InvalidOperationException($"{name} is no longer where the scan saw it. Scan again before the next batch.");

        if (game.IsStored(item.CabinetId))
        {
            log.Record(Action, "Skipped", "The armoire already holds this item.", name);
            state.Skip = true;
            skipped++;
            return StepResult.Done;
        }

        if (shownLocation == item.Location) return StepResult.Done;
        if (!pacer.TryAcquire("Location")) return StepResult.Wait;

        game.SelectLocation(item.Location);
        shownLocation = item.Location;
        return StepResult.Done;
    }

    private StepResult Request(CarriedItem item, string name, PickState state)
    {
        if (state.Skip) return StepResult.Done;
        RequireWindow();
        if (!game.SlotHolds(item))
            throw new InvalidOperationException($"{name} is no longer where the scan saw it. Scan again before the next batch.");

        // A dialog nobody asked for would get the answer meant for this item.
        if (game.ConfirmDialogText != null)
            throw new InvalidOperationException("A confirmation dialog is already open. Answer it yourself, then resume.");

        if (!pacer.TryAcquire(Action)) return StepResult.Wait;

        game.RequestStore(item.StoreKey);
        log.Record(Action, "Asked", $"Asked the armoire window to store it (key {item.StoreKey}).", name);
        return StepResult.Done;
    }

    // Yes is pressed only for a dialog that names this item. Anything else is answered No
    // and the run halts: the window did not understand the request the way we meant it.
    private StepResult Answer(CarriedItem item, string name, PickState state)
    {
        if (state.Skip) return StepResult.Done;

        var text = game.ConfirmDialogText;
        if (text == null) return StepResult.Wait;

        if (!Mentions(text, name) && !Mentions(text, game.ItemSingular(item.ItemId)))
        {
            var answeredNo = game.PressNo();
            throw new InvalidOperationException(
                $"The game asked about something other than {name}: \"{Shorten(text)}\". " +
                (answeredNo ? "It was answered No, and nothing was stored." : "Answer it No yourself; nothing was stored."));
        }

        if (!pacer.TryAcquire("Confirm")) return StepResult.Wait;
        if (!game.PressYes()) return StepResult.Wait;

        log.Record(Action, "Confirmed", "Pressed Yes on the game's confirmation.", name);
        return StepResult.Done;
    }

    // Done only once the game shows both halves: in the armoire, and out of the bag.
    private StepResult Verify(CarriedItem item, string name, PickState state)
    {
        if (state.Skip) return StepResult.Done;
        if (!game.IsStored(item.CabinetId) || game.SlotHolds(item)) return StepResult.Wait;

        stored++;
        log.Record(Action, "Done", "In the armoire.", name);
        return StepResult.Done;
    }

    private StepResult Finish(int picked)
    {
        var left = picked - stored - skipped;
        log.Record(Action, "Batch done", $"{stored} stored in the armoire, {skipped} skipped, {left} not started.");
        return StepResult.Done;
    }

    private void RequireWindow()
    {
        if (!game.IsStoreWindowOpen)
            throw new InvalidOperationException(
                "The armoire's store window was closed. Open the armoire and choose \"Store an item.\" before you resume.");
    }

    // The dialog writes most items as common nouns, lower case and with an article ("the
    // pair of archmage's thighboots"), and only proper names as they are listed ("Gae
    // Assail"). So the name is looked for without regard to case, in either form.
    internal static bool Mentions(string text, string name) =>
        name.Length > 0 && text.Contains(name, StringComparison.OrdinalIgnoreCase);

    internal static string Shorten(string text) => text.Length <= 90 ? text : text[..90] + "...";

    private sealed class PickState
    {
        public bool Skip;
    }
}
