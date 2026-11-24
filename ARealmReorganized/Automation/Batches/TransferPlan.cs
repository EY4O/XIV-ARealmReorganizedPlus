using System;
using System.Collections.Generic;
using System.Linq;

namespace ARealmReorganized.Automation.Batches;

// One approved list of dresser copies on its way to the armoire, across as many cycles as
// the bags make necessary. A cycle is a run at the dresser that takes out what fits, then
// a run at the armoire that stores it. The plan remembers what is still in the dresser,
// so the next cycle carries on with that and nothing has to be picked again.
public sealed class TransferPlan
{
    private readonly List<RestoreCandidate> remaining;

    public TransferPlan(IReadOnlyList<RestoreCandidate> approved)
    {
        Total = approved.Count;
        remaining = [.. approved];
    }

    // How many copies the player approved at the start.
    public int Total { get; }

    public int Cycle { get; private set; } = 1;

    // Copies that have left the dresser so far, stored or still in the bags.
    public int TakenOut { get; private set; }

    // Copies the game would not give up, such as a unique item already carried. They stay
    // in the dresser and are not asked for again.
    public int LeftOut { get; private set; }

    // Copies still in the dresser and still wanted: not tried yet, or held back for room.
    public IReadOnlyList<RestoreCandidate> Remaining => remaining;

    // What has reached the armoire: everything taken out that is no longer waiting in the bags.
    public int Stored(int waitingInBags) => Math.Max(0, TakenOut - waitingInBags);

    public bool IsDone(int waitingInBags) => remaining.Count == 0 && waitingInBags == 0;

    // A dresser run ended, finished or not: what it took out and what the game kept are
    // off the list, and whatever it did not get to stays on it.
    public void DresserRunEnded(IEnumerable<RestoreCandidate> restored, IEnumerable<RestoreCandidate> leftOut)
    {
        var restoredSlots = restored.Select(r => r.SlotIndex).ToHashSet();
        var leftOutSlots = leftOut.Select(r => r.SlotIndex).ToHashSet();
        TakenOut += remaining.Count(r => restoredSlots.Contains(r.SlotIndex));
        LeftOut += remaining.Count(r => leftOutSlots.Contains(r.SlotIndex) && !restoredSlots.Contains(r.SlotIndex));
        remaining.RemoveAll(r => restoredSlots.Contains(r.SlotIndex) || leftOutSlots.Contains(r.SlotIndex));
    }

    public void NextCycleStarted() => Cycle++;
}
