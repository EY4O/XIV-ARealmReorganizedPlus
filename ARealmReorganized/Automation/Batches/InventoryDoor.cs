using System;
using ARealmReorganized.Automation.Engine;

namespace ARealmReorganized.Automation.Batches;

// What a batch that works through an item's own menu needs from the game's Inventory
// window. The game opens that menu only while the Inventory window is on the screen; a
// saved log showed a menu that never came with the window closed.
public interface IItemMenuHost
{
    // True while the Inventory window is open and ready.
    bool IsInventoryOpen => true;

    // For the log: what the game shows about the Inventory window right now.
    string InventoryState => "";

    // Asks the game to open the Inventory window, the first way.
    void OpenInventory() { }

    // Asks again a second way, for a game that did not open it the first way. False when
    // there is no second way.
    bool OpenInventoryAnotherWay() => false;

    void CloseInventory() { }
}

// Opens the Inventory window for a batch when it is closed, and closes it again at the
// end when the batch was the one that opened it.
public sealed class InventoryDoor(IItemMenuHost game, ActionLog log, string action)
{
    // How many frames the window gets to open the first way before the second way is
    // tried, and how many in all before the run halts.
    private const int SecondWayPolls = 180;
    private const int MaxPolls = 720;

    private bool asked;
    private bool askedSecondWay;
    private bool openedHere;
    private int polls;

    // True when the Inventory window is open. Else it is asked for, one time, and the
    // caller waits. A window that does not come halts the run with the reason.
    public bool Ready()
    {
        if (game.IsInventoryOpen)
        {
            if (asked)
                log.Record(action, "Inventory open",
                    $"The Inventory window opened {(askedSecondWay ? "the second way" : "the first way")}. {game.InventoryState}".TrimEnd());
            asked = false;
            askedSecondWay = false;
            polls = 0;
            return true;
        }

        if (!asked)
        {
            var before = game.InventoryState;
            asked = true;
            askedSecondWay = false;
            openedHere = true;
            polls = 0;
            game.OpenInventory();
            log.Record(action, "Inventory asked",
                $"An item's menu opens only from the Inventory window, so the plugin asked the game to open it. {before}".TrimEnd());
            return false;
        }

        polls++;
        if (!askedSecondWay && polls >= SecondWayPolls)
        {
            askedSecondWay = true;
            var before = game.InventoryState;
            var sent = game.OpenInventoryAnotherWay();
            log.Record(action, "Inventory asked",
                (sent
                    ? "The window did not open, so the plugin asked a second way."
                    : "The window did not open, and there is no second way to ask for it.") + $" {before}".TrimEnd());
            return false;
        }

        if (polls > MaxPolls)
            throw new InvalidOperationException(
                $"The Inventory window did not open. Open it yourself, then start the batch again. {game.InventoryState}".TrimEnd());
        return false;
    }

    // Closes the window when this batch opened it. A window the player opened stays.
    public void CloseIfOpenedHere()
    {
        if (!openedHere) return;
        openedHere = false;
        if (!game.IsInventoryOpen) return;
        game.CloseInventory();
        log.Record(action, "Inventory closed", "Closed the Inventory window again.");
    }
}
