using System;
using System.Collections.Generic;
using System.Linq;

namespace ARealmReorganized.Logic;

// The candidates a scan found for one batch, and which of them are ticked.
//
// Every tab with a batch keeps the same things: the list, the ticks, and the three ways
// to set all ticks at once. A fresh list starts with the ticks the scan itself gave it.
//
// A candidate can be locked, which is how the keep list reaches every batch: a locked
// candidate stays in the list, but it has no tick and cannot get one, so nothing that
// works from the ticks, or from the open candidates, ever takes it.
public sealed class PickList<TCandidate, TKey>(
    Func<TCandidate, TKey> keyOf, Func<TCandidate, bool> tickedByDefault, Func<TCandidate, bool>? isLocked = null)
    where TKey : notnull
{
    private readonly HashSet<TKey> ticked = new();
    private readonly Dictionary<TKey, TCandidate> byKey = new();

    public IReadOnlyList<TCandidate> Candidates { get; private set; } = Array.Empty<TCandidate>();

    // The candidates a batch may take: every one that is not locked.
    public IReadOnlyList<TCandidate> Open { get; private set; } = Array.Empty<TCandidate>();

    // How many candidates are ticked.
    public int Count => ticked.Count;

    // The ticked candidates, in the list's own order.
    public List<TCandidate> Picked => Open.Where(c => ticked.Contains(keyOf(c))).ToList();

    public void Load(IReadOnlyList<TCandidate> candidates)
    {
        Candidates = candidates;
        byKey.Clear();
        foreach (var candidate in candidates) byKey[keyOf(candidate)] = candidate;
        Open = candidates.Where(c => !IsLocked(c)).ToList();
        Defaults();
    }

    public bool IsLocked(TCandidate candidate) => isLocked != null && isLocked(candidate);

    public bool IsPicked(TKey key) => ticked.Contains(key);

    public void Set(TKey key, bool picked)
    {
        if (!picked)
        {
            ticked.Remove(key);
            return;
        }
        if (byKey.TryGetValue(key, out var candidate) && IsLocked(candidate)) return;
        ticked.Add(key);
    }

    public void All() => Tick(_ => true);

    public void None() => ticked.Clear();

    // Back to the ticks the scan gave.
    public void Defaults() => Tick(tickedByDefault);

    // Call after the locks changed. A candidate that is now locked loses its tick. One
    // that is no longer locked gets back the tick the scan gave it. The other ticks stay.
    public void Relock()
    {
        var wasOpen = Open.Select(keyOf).ToHashSet();
        Open = Candidates.Where(c => !IsLocked(c)).ToList();
        foreach (var candidate in Candidates)
        {
            var key = keyOf(candidate);
            if (IsLocked(candidate)) ticked.Remove(key);
            else if (!wasOpen.Contains(key) && tickedByDefault(candidate)) ticked.Add(key);
        }
    }

    private void Tick(Func<TCandidate, bool> wanted)
    {
        ticked.Clear();
        foreach (var candidate in Open)
        {
            if (wanted(candidate)) ticked.Add(keyOf(candidate));
        }
    }
}
