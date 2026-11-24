using System;
using System.Diagnostics;

namespace ARealmReorganized.Automation.Engine;

// Spaces out everything the plugin sends to the game. Every move shares the one pacer,
// and the wait after each move is drawn fresh, so the rhythm is uneven the way a person's
// is. It only says when a move may be sent; whether the game is ready for it, and whether
// the move then went through, are the caller's to check.
public sealed class ActionPacer(HaltSwitch halt, Func<int> nextGapMilliseconds, Func<TimeSpan>? clock = null)
{
    // Whatever the source of the gap hands back, a move never follows another faster or
    // slower than this.
    public const int MinGapMilliseconds = 1000;
    public const int MaxGapMilliseconds = 5000;

    private readonly Func<TimeSpan> now = clock ?? (() => Stopwatch.GetElapsedTime(0));
    private TimeSpan? last;
    private TimeSpan gap;

    public event Action<string>? Allowed;

    // The gaps a person leaves between one item and the next: one to two seconds.
    public static Func<int> HumanSpeed(Random? random = null)
    {
        var source = random ?? Random.Shared;
        return () => source.Next(1000, 2001);
    }

    public bool TryAcquire(string action)
    {
        if (halt.IsHalted) return false;
        var time = now();
        if (last is { } submitted && time - submitted < gap) return false;
        last = time;
        gap = NextGap();
        Allowed?.Invoke(action);
        return true;
    }

    // Start the wait over without sending anything, for when the game has just changed
    // under us and the next move should not land straight away.
    public void Defer()
    {
        last = now();
        gap = NextGap();
    }

    private TimeSpan NextGap() =>
        TimeSpan.FromMilliseconds(Math.Clamp(nextGapMilliseconds(), MinGapMilliseconds, MaxGapMilliseconds));
}
