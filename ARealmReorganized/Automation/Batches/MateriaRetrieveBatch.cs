using System;
using System.Collections.Generic;
using ARealmReorganized.Automation.Engine;

namespace ARealmReorganized.Automation.Batches;

// What the game's Materia Retrieval window shows while it is open and ready: which bag
// slot it is about, and what it says about the materia it would take out.
public sealed record RetrieveDialog(int Container, int Slot, string ItemText, string MateriaName, string SuccessRate);

// Whether the open item menu offers Retrieve Materia.
public enum RetrieveEntry { MenuNotOpen, NotOffered, Disabled, Available }

// What the batch needs from the game. Kept behind an interface so the order of checks,
// waits and presses can be tested without the game.
public interface IMateriaActions : IItemMenuHost
{
    // A window that keeps the character busy, such as the dresser or the armoire.
    bool IsBusyWindowOpen { get; }

    // How many materia the item in this bag slot holds, or -1 when it is no longer there.
    int MateriaCount(CarriedItem item);

    int FreeInventorySlots();

    // The item id of the materia a retrieval would take out next, 0 when unknown.
    uint NextMateriaItemId(CarriedItem item);

    int CountCarried(uint itemId);

    // Opens the item's own menu, the one a right click opens.
    void OpenItemMenu(CarriedItem item);

    RetrieveEntry RetrieveEntry { get; }

    // True when the open menu is the one of this very bag slot.
    bool MenuIsFor(CarriedItem item) => true;

    // Chooses Retrieve Materia in the open menu.
    void ChooseRetrieve();

    void CloseItemMenu();

    RetrieveDialog? Dialog { get; }

    // Presses the window's own button. False when it could not be pressed, in which case
    // nothing was sent.
    bool PressBegin();
    bool PressReturn();

    string ItemName(uint itemId);
}

// Tries to retrieve the materia from the picked items, one materia at a time, the way
// the game does it by hand: the item's menu, Retrieve Materia, then Begin in the game's
// own window, and a wait until the item shows one materia fewer.
//
// The game decides the outcome. A retrieval that fails destroys that materia, which is
// also what storing the item in the armoire would have done to it; one that succeeds puts
// it in the bags. Either way the item ends up without it. Begin is pressed only when the
// window is about the bag slot that was asked for.
public sealed class MateriaRetrieveBatch(IMateriaActions game, ActionPacer pacer, ActionLog log, int freeSlotReserve)
{
    public const string Action = "Materia";

    // How many frames to give the bags to show a retrieved materia before calling it lost.
    private const int SettlePolls = 120;

    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan WindowTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan RetrievalTimeout = TimeSpan.FromSeconds(30);

    private readonly InventoryDoor inventory = new(game, log, Action);
    private int retrieved;
    private int lost;
    private int unknown;
    private int itemsLeftOut;
    private string? endedEarly;

    public IReadOnlyList<RunStep> Build(IReadOnlyList<StoreCandidate> picks)
    {
        var steps = new List<RunStep>();
        foreach (var pick in picks)
        {
            var item = pick.Item;
            var name = game.ItemName(item.ItemId);
            var itemState = new ItemState();
            for (var round = 1; round <= item.MateriaCount; round++)
            {
                var state = new RoundState();
                steps.Add(new RunStep($"Open the menu of {name}", () => OpenMenu(item, name, itemState, state), SendTimeout));
                steps.Add(new RunStep($"Choose retrieval for {name}", () => Choose(item, name, itemState, state), WindowTimeout));
                steps.Add(new RunStep($"Begin retrieval from {name}", () => Begin(item, name, state), WindowTimeout));
                steps.Add(new RunStep($"Retrieve from {name}", () => AwaitRetrieval(item, name, state), RetrievalTimeout));
                steps.Add(new RunStep($"Result for {name}", () => Result(name, state), SendTimeout, EndsItem: true));
            }
        }
        steps.Add(new RunStep("Finish", Finish, SendTimeout));
        return steps;
    }

    private StepResult OpenMenu(CarriedItem item, string name, ItemState itemState, RoundState state)
    {
        if (endedEarly != null || itemState.Done)
        {
            state.Skip = true;
            return StepResult.Done;
        }

        if (game.IsBusyWindowOpen)
            throw new InvalidOperationException("Close the Glamour Dresser and the armoire before you retrieve materia.");

        var count = game.MateriaCount(item);
        if (count < 0)
            throw new InvalidOperationException($"{name} is no longer where the scan saw it. Scan again before the next batch.");
        if (count == 0)
        {
            itemState.Done = true;
            state.Skip = true;
            return StepResult.Done;
        }

        var free = game.FreeInventorySlots();
        if (free <= freeSlotReserve)
        {
            endedEarly = $"{free} free inventory slots left; the batch keeps {freeSlotReserve}.";
            state.Skip = true;
            return StepResult.Done;
        }

        // A menu or window nobody asked for would get the choice meant for this item.
        if (game.Dialog != null || game.RetrieveEntry != RetrieveEntry.MenuNotOpen)
            throw new InvalidOperationException("A menu or the Materia Retrieval window is already open. Close it, then resume.");

        // The game gives no menu for an item while the Inventory window is closed.
        if (!inventory.Ready()) return StepResult.Wait;
        if (!pacer.TryAcquire("Menu")) return StepResult.Wait;

        state.CountBefore = count;
        game.OpenItemMenu(item);
        return StepResult.Done;
    }

    private StepResult Choose(CarriedItem item, string name, ItemState itemState, RoundState state)
    {
        if (state.Skip) return StepResult.Done;

        var entry = game.RetrieveEntry;
        if (entry == RetrieveEntry.MenuNotOpen) return StepResult.Wait;

        // A menu opened by hand in the meantime belongs to another item.
        if (!game.MenuIsFor(item))
            throw new InvalidOperationException(
                $"The open menu is not the one of {name}. Nothing was chosen in it. Close it, then scan again.");

        if (entry != RetrieveEntry.Available)
        {
            game.CloseItemMenu();
            log.Record(Action, "Left out",
                entry == RetrieveEntry.Disabled
                    ? "The game does not allow Retrieve Materia for this item right now. It keeps its materia."
                    : "The item's menu has no Retrieve Materia. It keeps its materia.",
                name);
            itemState.Done = true;
            state.Skip = true;
            itemsLeftOut++;
            return StepResult.Done;
        }

        if (!pacer.TryAcquire("Choose")) return StepResult.Wait;
        game.ChooseRetrieve();
        return StepResult.Done;
    }

    // Begin is pressed only for a window about this very bag slot. Anything else is
    // answered Return and the run halts.
    private StepResult Begin(CarriedItem item, string name, RoundState state)
    {
        if (state.Skip) return StepResult.Done;

        var dialog = game.Dialog;
        if (dialog == null) return StepResult.Wait;

        if (dialog.Container != item.Container || dialog.Slot != item.Slot
            || !dialog.ItemText.Contains(name, StringComparison.OrdinalIgnoreCase))
        {
            var cancelled = game.PressReturn();
            throw new InvalidOperationException(
                $"The Materia Retrieval window is about \"{dialog.ItemText.Trim()}\", not {name}. " +
                (cancelled ? "It was cancelled, and nothing was retrieved." : "Cancel it yourself; nothing was retrieved."));
        }

        if (!pacer.TryAcquire("Begin")) return StepResult.Wait;

        state.MateriaItemId = game.NextMateriaItemId(item);
        state.CarriedBefore = state.MateriaItemId == 0 ? 0 : game.CountCarried(state.MateriaItemId);
        state.MateriaName = dialog.MateriaName;
        if (!game.PressBegin()) return StepResult.Wait;

        log.Record(Action, "Begun", $"{dialog.MateriaName}, success rate {dialog.SuccessRate}.", name);
        return StepResult.Done;
    }

    // The retrieval is over, one way or the other, once the item holds one materia fewer.
    private StepResult AwaitRetrieval(CarriedItem item, string name, RoundState state)
    {
        if (state.Skip) return StepResult.Done;

        var count = game.MateriaCount(item);
        if (count < 0)
            throw new InvalidOperationException($"{name} left its bag slot during the retrieval. Look at your inventory before you resume.");
        return count < state.CountBefore ? StepResult.Done : StepResult.Wait;
    }

    // Success shows as one more of that materia in the bags. If none turns up, the game
    // destroyed it.
    private StepResult Result(string name, RoundState state)
    {
        if (state.Skip) return StepResult.Done;

        // Without knowing which item the materia is, the bags cannot say what became of it.
        if (state.MateriaItemId == 0)
        {
            unknown++;
            log.Record(Action, "Finished",
                $"The item holds one materia fewer. The plugin could not tell whether {state.MateriaName} was retrieved or lost.",
                name);
            return StepResult.Done;
        }

        var gained = game.CountCarried(state.MateriaItemId) > state.CarriedBefore;
        if (!gained && ++state.Polls < SettlePolls) return StepResult.Wait;

        if (gained)
        {
            retrieved++;
            log.Record(Action, "Retrieved", $"{state.MateriaName} is in your inventory.", name);
        }
        else
        {
            lost++;
            log.Record(Action, "Lost", $"The retrieval of {state.MateriaName} failed, and the game destroyed it.", name);
        }
        return StepResult.Done;
    }

    private StepResult Finish()
    {
        inventory.CloseIfOpenedHere();
        var summary = $"{retrieved} materia retrieved, {lost} lost, {itemsLeftOut} items left out." +
                      (unknown == 0 ? "" : $" {unknown} with an unknown result.");
        log.Record(Action, endedEarly != null ? "Ended early" : "Batch done",
            endedEarly != null ? $"{endedEarly} {summary}" : summary);
        return StepResult.Done;
    }

    private sealed class ItemState
    {
        public bool Done;
    }

    private sealed class RoundState
    {
        public bool Skip;
        public int CountBefore;
        public uint MateriaItemId;
        public int CarriedBefore;
        public string MateriaName = "";
        public int Polls;
    }
}
