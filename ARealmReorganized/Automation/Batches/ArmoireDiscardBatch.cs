using System;
using System.Collections.Generic;
using ARealmReorganized.Automation.Engine;

namespace ARealmReorganized.Automation.Batches;

// Whether the open item menu offers Discard.
public enum DiscardEntry { MenuNotOpen, NotOffered, Disabled, Available }

// The tick box the game adds to its confirmation for a unique or untradable item:
// "Discard unique/untradable item." Yes stays disabled until the box has a tick.
// None: the dialog has no such box. Unticked: it has one, and Yes is disabled.
// Ticked: it has one, and Yes can be pressed.
public enum ConfirmTick { None, Unticked, Ticked }

// What the batch needs from the game. Kept behind an interface so the order of checks,
// waits and presses can be tested without the game.
public interface IDiscardActions : IItemMenuHost
{
    // A window that keeps the character busy, such as the dresser or the armoire.
    bool IsBusyWindowOpen { get; }

    // True while the bag slot holds the very copy the scan saw: the same item, with the
    // same dye, materia and glamour.
    bool SameCopy(CarriedItem item);

    // True while the bag slot still holds this item.
    bool SlotHolds(CarriedItem item);

    // True while the bag the item is in can be read. An unread bag shows no items at all,
    // which must never pass for a copy that is gone.
    bool CanRead(CarriedItem item) => true;

    // True for an item on the player's keep list.
    bool IsKept(uint itemId) => false;

    // True only when the game itself shows the item in the armoire right now.
    bool ArmoireHolds(uint cabinetId);

    // True when a gear set uses the item, and also when the gear sets cannot be read.
    bool InGearSet(uint itemId);

    // True for any gear the Grand Company might take in an Expert Delivery, and also for
    // an item the game's data says nothing about.
    bool GrandCompanyAccepts(uint itemId);

    // Opens the item's own menu, the one a right click opens.
    void OpenItemMenu(CarriedItem item);

    DiscardEntry DiscardEntry { get; }

    // True when the open menu is the one of this very bag slot.
    bool MenuIsFor(CarriedItem item);

    // Chooses Discard in the open menu. The game answers by asking for confirmation.
    void ChooseDiscard();

    void CloseItemMenu();

    // The text of the game's Yes/No dialog while one is open and ready, else null.
    string? ConfirmDialogText { get; }

    // True when that text asks to discard something. The English client says so with the
    // word "discard". Another client is asked through the game's own text table.
    bool AsksToDiscard(string dialogText) => dialogText.Contains("discard", StringComparison.OrdinalIgnoreCase);

    // The state of the dialog's extra tick box for a unique or untradable item.
    ConfirmTick ConfirmTick => ConfirmTick.None;

    // Sets that tick with the box's own click. The game then enables Yes itself; a dialog
    // that keeps Yes disabled is never forced.
    void SetConfirmTick() { }

    // Presses the dialog's own button. False when it could not be pressed, in which case
    // nothing was sent.
    bool PressYes();
    bool PressNo();

    string ItemName(uint itemId);

    // The item's name the way the game writes it inside a sentence.
    string ItemSingular(uint itemId);
}

// Discards the picked copies of items the armoire already holds, one at a time, the way
// the game does it by hand: the item's menu, Discard, then Yes on the game's confirmation.
//
// This is the one batch that destroys something, so every guard is looked at again while
// it runs, not only at the scan. A copy is discarded only when its bag slot still holds
// the copy the scan saw, the game shows the item in the armoire at that moment, the Grand
// Company would not take it, no gear set uses it, it is not on the keep list, the menu
// belongs to that bag slot, and the game's confirmation asks to discard that very item. A copy that fails a guard stays in the bags. A confirmation
// about anything else is answered No and the run halts.
public sealed class ArmoireDiscardBatch(IDiscardActions game, ActionPacer pacer, ActionLog log)
{
    public const string Action = "Discard";

    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan WindowTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan VerifyTimeout = TimeSpan.FromSeconds(10);

    private readonly InventoryDoor inventory = new(game, log, Action);
    private int discarded;
    private int kept;

    public IReadOnlyList<RunStep> Build(IReadOnlyList<DiscardCandidate> picks)
    {
        var steps = new List<RunStep>(picks.Count * 4 + 1);
        foreach (var pick in picks)
        {
            var item = pick.Item;
            var name = game.ItemName(item.ItemId);
            var state = new PickState();
            steps.Add(new RunStep($"Open the menu of {name}", () => OpenMenu(item, name, state), SendTimeout));
            steps.Add(new RunStep($"Choose Discard for {name}", () => Choose(item, name, state), WindowTimeout));
            steps.Add(new RunStep($"Confirm the discard of {name}", () => Answer(item, name, state), SendTimeout));
            steps.Add(new RunStep($"Check {name} is gone", () => Verify(item, name, state), VerifyTimeout, EndsItem: true));
        }
        steps.Add(new RunStep("Finish", () => Finish(picks.Count), SendTimeout));
        return steps;
    }

    private StepResult OpenMenu(CarriedItem item, string name, PickState state)
    {
        if (game.IsBusyWindowOpen)
            throw new InvalidOperationException("Close the Glamour Dresser and the armoire before you discard copies.");
        if (!game.SameCopy(item))
            throw new InvalidOperationException(
                $"{name} is no longer where the scan saw it, or the copy there changed. Scan again before the next batch.");

        var reason = KeepReason(item);
        if (reason != null)
        {
            Keep(name, reason, state);
            return StepResult.Done;
        }

        // A menu or dialog nobody asked for would get the choice meant for this item.
        if (game.ConfirmDialogText != null || game.DiscardEntry != DiscardEntry.MenuNotOpen)
            throw new InvalidOperationException("A menu or a confirmation dialog is already open. Close it, then resume.");

        // The game gives no menu for an item while the Inventory window is closed.
        if (!inventory.Ready()) return StepResult.Wait;
        if (!pacer.TryAcquire("Menu")) return StepResult.Wait;

        game.OpenItemMenu(item);
        return StepResult.Done;
    }

    private StepResult Choose(CarriedItem item, string name, PickState state)
    {
        if (state.Skip) return StepResult.Done;

        var entry = game.DiscardEntry;
        if (entry == DiscardEntry.MenuNotOpen) return StepResult.Wait;

        // A menu opened by hand in the meantime belongs to another item, and Discard in
        // it would ask about that one. It is left open for the player.
        if (!game.MenuIsFor(item))
            throw new InvalidOperationException(
                $"The open menu is not the one of {name}. Nothing was chosen in it. Close it, then scan again.");

        if (entry != DiscardEntry.Available)
        {
            game.CloseItemMenu();
            Keep(name,
                entry == DiscardEntry.Disabled
                    ? "The game does not allow Discard for this item right now."
                    : "The item's menu has no Discard.",
                state);
            return StepResult.Done;
        }

        if (!pacer.TryAcquire("Choose")) return StepResult.Wait;
        if (!game.SameCopy(item))
            throw new InvalidOperationException(
                $"The copy of {name} in that bag slot changed while its menu was open. Close the menu, then scan again.");

        game.ChooseDiscard();
        log.Record(Action, "Asked", "Chose Discard in the item's menu.", name);
        return StepResult.Done;
    }

    // Yes is pressed only for a dialog that asks to discard this item, and only while the
    // guards still hold. Anything else is answered No and the run halts.
    private StepResult Answer(CarriedItem item, string name, PickState state)
    {
        if (state.Skip) return StepResult.Done;

        var text = game.ConfirmDialogText;
        if (text == null) return StepResult.Wait;

        var asksToDiscard = game.AsksToDiscard(text);
        var namesItem = ArmoireStoreBatch.Mentions(text, name) || ArmoireStoreBatch.Mentions(text, game.ItemSingular(item.ItemId));
        if (!asksToDiscard || !namesItem)
            throw Refused(
                $"The game asked something other than to discard {name}: \"{ArmoireStoreBatch.Shorten(text)}\".");

        // The last look before the one step that cannot be undone.
        if (!game.SameCopy(item))
            throw Refused($"The copy of {name} in that bag slot changed while the game asked.");
        if (!game.ArmoireHolds(item.CabinetId))
            throw Refused($"The game no longer shows {name} in the armoire.");
        if (KeepReason(item) is { } reason)
            throw Refused($"{name} must stay: {reason}");

        // For a unique or untradable item the game wants a tick before it lets Yes be
        // pressed. The player approved that tick with the batch; the guards above hold.
        if (game.ConfirmTick == ConfirmTick.Unticked)
        {
            // The game enables Yes in the moment of the click. The next free turn comes a
            // second later at the earliest; a Yes that is still disabled then stays so.
            if (!pacer.TryAcquire("Tick")) return StepResult.Wait;
            if (state.TickSet)
                throw Refused(
                    $"The game kept Yes disabled for the discard of {name} after the plugin set the tick for a unique or untradable item.");

            state.TickSet = true;
            game.SetConfirmTick();
            log.Record(Action, "Ticked",
                "The game asks for a tick to discard a unique or untradable item. The plugin set it.", name);
            return StepResult.Wait;
        }

        if (!pacer.TryAcquire("Confirm")) return StepResult.Wait;
        if (!game.PressYes()) return StepResult.Wait;

        log.Record(Action, "Confirmed", "Pressed Yes on the game's confirmation.", name);
        return StepResult.Done;
    }

    private StepResult Verify(CarriedItem item, string name, PickState state)
    {
        if (state.Skip) return StepResult.Done;
        if (!game.CanRead(item) || game.SlotHolds(item)) return StepResult.Wait;

        discarded++;
        log.Record(Action, "Discarded", "The armoire keeps its copy.", name);
        return StepResult.Done;
    }

    private StepResult Finish(int picked)
    {
        var left = picked - discarded - kept;
        inventory.CloseIfOpenedHere();
        log.Record(Action, "Batch done", $"{discarded} discarded, {kept} kept, {left} not started.");
        return StepResult.Done;
    }

    // Why this copy must stay, or null when it may go.
    private string? KeepReason(CarriedItem item) =>
        game.IsKept(item.ItemId) ? "This item is on your keep list."
        : !game.ArmoireHolds(item.CabinetId) ? "The game does not show this item in the armoire right now."
        : game.GrandCompanyAccepts(item.ItemId) ? "This item has a sell value, so the Grand Company may take it in an Expert Delivery."
        : game.InGearSet(item.ItemId) ? "A gear set uses this item."
        : null;

    private void Keep(string name, string reason, PickState state)
    {
        log.Record(Action, "Kept", $"{reason} It stays in your inventory.", name);
        state.Skip = true;
        kept++;
    }

    private InvalidOperationException Refused(string what)
    {
        var answeredNo = game.PressNo();
        return new InvalidOperationException(
            $"{what} " + (answeredNo ? "It was answered No, and nothing was discarded." : "Answer it No yourself; nothing was discarded."));
    }

    private sealed class PickState
    {
        public bool Skip;
        public bool TickSet;
    }
}
