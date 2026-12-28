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

    // Copies that came out but stay in the bags for good, since storing them could cost the
    // player something. They are not waiting for the armoire any more.
    public int KeptInBags { get; private set; }

    // Copies still in the dresser and still wanted: not tried yet, or held back for room.
    public IReadOnlyList<RestoreCandidate> Remaining => remaining;

    // What has reached the armoire: everything taken out that is not in the bags, waiting or
    // kept there.
    public int Stored(int waitingInBags) => Math.Max(0, TakenOut - KeptInBags - waitingInBags);

    public bool IsDone(int waitingInBags) => remaining.Count == 0 && waitingInBags == 0;

    // A dresser run ended, finished or not: what it took out and what the game kept are
    // off the list, and whatever it did not get to stays on it.
    public void DresserRunEnded(IEnumerable<RestoreCandidate> restored, IEnumerable<RestoreCandidate> leftOut)
    {
        // By key, not by slot alone: the pieces of an outfit share its slot.
        var restoredKeys = restored.Select(r => r.Key).ToHashSet();
        var leftOutKeys = leftOut.Select(r => r.Key).ToHashSet();
        TakenOut += remaining.Count(r => restoredKeys.Contains(r.Key));
        LeftOut += remaining.Count(r => leftOutKeys.Contains(r.Key) && !restoredKeys.Contains(r.Key));
        remaining.RemoveAll(r => restoredKeys.Contains(r.Key) || leftOutKeys.Contains(r.Key));
    }

    public void KeepInBags(int count) => KeptInBags += count;

    public void NextCycleStarted() => Cycle++;
}
