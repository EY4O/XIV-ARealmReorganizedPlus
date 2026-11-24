using System;
using System.Collections.Generic;
using System.Linq;

namespace ARealmReorganized.Automation.Engine;

// One record of something the plugin did, or decided not to do, and why.
public sealed record LogEntry(DateTimeOffset Time, string Action, string Outcome, string Detail, string? Item = null);

// The record of every move, kept in memory only and bounded: the oldest entries are
// dropped first. Safe to write to from any thread.
public sealed class ActionLog
{
    private readonly object gate = new();
    private readonly LinkedList<LogEntry> entries = new();
    private readonly Func<DateTimeOffset> clock;

    public ActionLog(int capacity = 2000, Func<DateTimeOffset>? clock = null)
    {
        if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
        Capacity = capacity;
        this.clock = clock ?? (() => DateTimeOffset.Now);
    }

    public int Capacity { get; }

    public LogEntry Record(string action, string outcome, string detail, string? item = null)
    {
        var entry = new LogEntry(clock(), action, outcome, detail, item);
        lock (gate)
        {
            entries.AddLast(entry);
            while (entries.Count > Capacity) entries.RemoveFirst();
        }
        return entry;
    }

    // Oldest first.
    public IReadOnlyList<LogEntry> Snapshot()
    {
        lock (gate) return entries.ToList();
    }

    public int Count
    {
        get { lock (gate) return entries.Count; }
    }

    public void Clear()
    {
        lock (gate) entries.Clear();
    }
}
