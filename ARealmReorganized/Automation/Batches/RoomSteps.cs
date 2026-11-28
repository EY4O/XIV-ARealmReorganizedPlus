using System;
using System.Collections.Generic;
using ARealmReorganized.Automation.Engine;

namespace ARealmReorganized.Automation.Batches;

// The two objects of an inn room that the batches work at.
public enum RoomObject { Dresser, Armoire }

// What opening and closing the room's objects needs from the game. Kept behind an
// interface so the order of checks, waits and presses can be tested without the game.
public interface IRoomActions
{
    bool IsDresserOpen { get; }

    // The dresser is open and the game has loaded what it holds, so a batch can work in it.
    bool IsDresserReady { get; }

    // The armoire's "Store an item" window.
    bool IsArmoireStoreOpen { get; }

    // The armoire's first menu, the one that offers "Store an item."
    bool IsArmoireMenuOpen { get; }

    // The game has told us in this session what the dresser, or the armoire, holds. It
    // does so the first time the object is opened, and keeps that up to date after.
    bool IsDresserLoaded { get; }
    bool IsArmoireLoaded { get; }

    // The game holds the character in an event, which is the case while a window of one
    // of the room's objects is open.
    bool IsOccupied { get; }

    // How far the character stands from the nearest object of this kind, or null when the
    // room has none.
    float? DistanceTo(RoomObject target);

    // What a click on the object does.
    void Interact(RoomObject target);

    // Chooses "Store an item." in the armoire's menu.
    void ChooseStore();

    // Closes the window the way its own close button does. False when it could not.
    bool CloseDresser();
    bool CloseArmoireStore();
}

// The steps that open the Glamour Dresser or the armoire before a batch and close it
// again after, so the player does not have to. The character does not move: it must
// stand where the object is in reach, and a step halts the run when it is not.
//
// Read off a recording made in an inn room: a click on the dresser opens it directly; a
// click on the armoire opens a menu whose first entry, "Store an item.", opens the store
// window; closing either window frees the character at once.
//
// Only one of the two can be open, so opening one closes the other first. At the end,
// Close closes only what these steps opened; a window the player opened is left alone.
public sealed class RoomSteps(IRoomActions room, ActionPacer pacer, ActionLog log)
{
    public const string Action = "Room";

    // How near the character must stand, in yalms. The recording worked from 1.9.
    public const float Reach = 3.0f;

    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan WindowTimeout = TimeSpan.FromSeconds(15);

    private bool openedDresser;
    private bool openedArmoire;
    private bool closedSomething;

    // Why the object cannot be opened from where the character stands, or null when it can.
    public static string? ReachBlocker(IRoomActions room, RoomObject target)
    {
        var name = Name(target);
        var distance = room.DistanceTo(target);
        if (distance == null)
            return $"There is no {name} near your character. The plugin opens it only in an inn room.";
        if (distance > Reach)
            return $"Stand nearer to the {name}: it is {distance:F1} yalms away, and the plugin needs {Reach:F0} or less.";
        return null;
    }

    public IReadOnlyList<RunStep> OpenDresser() =>
    [
        new RunStep("Close the armoire", () => CloseOther(RoomObject.Armoire), SendTimeout),
        new RunStep("Wait for the armoire to close", WaitFreeAfterClose, WindowTimeout),
        new RunStep("Open the Glamour Dresser", () => Open(RoomObject.Dresser), SendTimeout),
        new RunStep("Wait for the Glamour Dresser", () => room.IsDresserReady ? StepResult.Done : StepResult.Wait, WindowTimeout),
    ];

    public IReadOnlyList<RunStep> OpenArmoireStore() =>
    [
        new RunStep("Close the Glamour Dresser", () => CloseOther(RoomObject.Dresser), SendTimeout),
        new RunStep("Wait for the Glamour Dresser to close", WaitFreeAfterClose, WindowTimeout),
        new RunStep("Open the armoire", () => Open(RoomObject.Armoire), SendTimeout),
        new RunStep("Choose \"Store an item.\"", ChooseStore, WindowTimeout),
        new RunStep("Wait for the armoire's store window", () => room.IsArmoireStoreOpen ? StepResult.Done : StepResult.Wait, WindowTimeout),
    ];

    // Opens an object only so that the game loads what it holds, then closes it again.
    // For a scan: nothing is moved.
    public IReadOnlyList<RunStep> LoadData(bool dresser, bool armoire)
    {
        var steps = new List<RunStep>();
        if (dresser) steps.AddRange(OpenDresser());
        if (armoire)
        {
            steps.AddRange(OpenArmoireStore());
            steps.Add(new RunStep(
                "Wait for the armoire's list", () => room.IsArmoireLoaded ? StepResult.Done : StepResult.Wait, WindowTimeout));
        }
        steps.AddRange(Close());
        return steps;
    }

    // Closes the dresser and the armoire, whoever opened them, for a batch that needs
    // the character free.
    public IReadOnlyList<RunStep> CloseAll() =>
    [
        new RunStep("Close the Glamour Dresser", () => CloseOther(RoomObject.Dresser), SendTimeout),
        new RunStep("Wait for the Glamour Dresser to close", WaitFreeAfterClose, WindowTimeout),
        new RunStep("Close the armoire", () => CloseOther(RoomObject.Armoire), SendTimeout),
        new RunStep("Wait for the armoire to close", WaitFreeAfterClose, WindowTimeout),
    ];

    // Closes what these steps opened, and waits until the character is free again.
    public IReadOnlyList<RunStep> Close() =>
    [
        new RunStep("Close the window", CloseOpened, SendTimeout),
        new RunStep("Wait for the window to close", WaitFreeAfterClose, WindowTimeout),
    ];

    // The two windows cannot be open together, so the other one goes first, whoever opened it.
    private StepResult CloseOther(RoomObject other)
    {
        closedSomething = false;
        if (!IsOpen(other)) return StepResult.Done;
        if (!pacer.TryAcquire("Close")) return StepResult.Wait;
        CloseWindow(other);
        return StepResult.Done;
    }

    private StepResult Open(RoomObject target)
    {
        if (IsOpen(target)) return StepResult.Done;

        // The armoire's menu is half of the way there; the next step takes it from here.
        if (target == RoomObject.Armoire && room.IsArmoireMenuOpen) return StepResult.Done;

        if (room.IsOccupied)
            throw new InvalidOperationException(
                $"Your character is busy with another window. Close it before the plugin opens the {Name(target)}.");

        var blocker = ReachBlocker(room, target);
        if (blocker != null) throw new InvalidOperationException(blocker);

        if (!pacer.TryAcquire("Open")) return StepResult.Wait;

        room.Interact(target);
        if (target == RoomObject.Dresser) openedDresser = true;
        else openedArmoire = true;
        log.Record(Action, "Opened", $"Interacted with the {Name(target)}.");
        return StepResult.Done;
    }

    private StepResult ChooseStore()
    {
        if (room.IsArmoireStoreOpen) return StepResult.Done;
        if (!room.IsArmoireMenuOpen) return StepResult.Wait;
        if (!pacer.TryAcquire("Choose")) return StepResult.Wait;

        room.ChooseStore();
        // Whoever opened the menu, the store window is now this run's to close.
        openedArmoire = true;
        return StepResult.Done;
    }

    private StepResult CloseOpened()
    {
        closedSomething = false;
        var target = openedDresser && room.IsDresserOpen ? RoomObject.Dresser
            : openedArmoire && room.IsArmoireStoreOpen ? RoomObject.Armoire
            : (RoomObject?)null;
        if (target == null) return StepResult.Done;
        if (!pacer.TryAcquire("Close")) return StepResult.Wait;
        CloseWindow(target.Value);
        return StepResult.Done;
    }

    private void CloseWindow(RoomObject target)
    {
        var closed = target == RoomObject.Dresser ? room.CloseDresser() : room.CloseArmoireStore();
        if (!closed)
            throw new InvalidOperationException($"The {Name(target)} window could not be closed. Close it yourself, then resume.");
        closedSomething = true;
        log.Record(Action, "Closed", $"Closed the {Name(target)} window.");
    }

    // After a close, the character is free only once the window is gone and the game has
    // let go of it. When nothing was closed there is nothing to wait for.
    private StepResult WaitFreeAfterClose()
    {
        if (!closedSomething) return StepResult.Done;
        return room.IsDresserOpen || room.IsArmoireStoreOpen || room.IsOccupied ? StepResult.Wait : StepResult.Done;
    }

    private bool IsOpen(RoomObject target) =>
        target == RoomObject.Dresser ? room.IsDresserOpen : room.IsArmoireStoreOpen;

    private static string Name(RoomObject target) => target == RoomObject.Dresser ? "Glamour Dresser" : "armoire";
}
