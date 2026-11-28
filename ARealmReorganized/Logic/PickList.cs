using System;
using System.Collections.Generic;
using System.Linq;

namespace ARealmReorganized.Logic;

// The candidates a scan found for one batch, and which of them are ticked.
//
// Every tab with a batch keeps the same things: the list, the ticks, and the three ways
// to set all ticks at once. A fresh list starts with the ticks the scan itself gave it.
public sealed class PickList<TCandidate, TKey>(Func<TCandidate, TKey> keyOf, Func<TCandidate, bool> tickedByDefault)
    where TKey : notnull
{
    private readonly HashSet<TKey> ticked = new();

    public IReadOnlyList<TCandidate> Candidates { get; private set; } = Array.Empty<TCandidate>();

    // How many candidates are ticked.
    public int Count => ticked.Count;

    // The ticked candidates, in the list's own order.
    public List<TCandidate> Picked => Candidates.Where(c => ticked.Contains(keyOf(c))).ToList();

    public void Load(IReadOnlyList<TCandidate> candidates)
    {
        Candidates = candidates;
        Defaults();
    }

    public bool IsPicked(TKey key) => ticked.Contains(key);

    public void Set(TKey key, bool picked)
    {
        if (picked) ticked.Add(key);
        else ticked.Remove(key);
    }

    public void All() => Tick(_ => true);

    public void None() => ticked.Clear();

    // Back to the ticks the scan gave.
    public void Defaults() => Tick(tickedByDefault);

    private void Tick(Func<TCandidate, bool> wanted)
    {
        ticked.Clear();
        foreach (var candidate in Candidates)
        {
            if (wanted(candidate)) ticked.Add(keyOf(candidate));
        }
    }
}
