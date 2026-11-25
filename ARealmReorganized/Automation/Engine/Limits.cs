using System;

namespace ARealmReorganized.Automation.Engine;

// The limits the player can set, each kept inside a range that is safe whatever a saved
// config file holds. The pace in particular can be made slower but never faster than one
// move a second.
public static class Limits
{
    public const int DefaultFreeBagSlots = 5;
    public const int MaxFreeBagSlots = 100;

    public const int DefaultFreeArmourySlots = 2;
    public const int MaxFreeArmourySlots = 20;

    public const int MaxPrismReserve = 9999;

    public const int DefaultPaceMinMilliseconds = 1000;
    public const int DefaultPaceMaxMilliseconds = 2000;
    public const int FastestPaceMilliseconds = ActionPacer.MinGapMilliseconds;
    public const int SlowestPaceMilliseconds = ActionPacer.MaxGapMilliseconds;

    public static int FreeBagSlots(int saved) => Math.Clamp(saved, 0, MaxFreeBagSlots);

    public static int FreeArmourySlots(int saved) => Math.Clamp(saved, 0, MaxFreeArmourySlots);

    public static int PrismReserve(int saved) => Math.Clamp(saved, 0, MaxPrismReserve);

    // The shortest and longest wait between two moves. The longest is never under the shortest.
    public static (int Min, int Max) Pace(int savedMin, int savedMax)
    {
        var min = Math.Clamp(savedMin, FastestPaceMilliseconds, SlowestPaceMilliseconds);
        var max = Math.Clamp(savedMax, min, SlowestPaceMilliseconds);
        return (min, max);
    }

    // A fresh wait for the pacer each time, drawn from whatever the range is at that moment.
    public static Func<int> PaceSource(Func<(int Min, int Max)> range, Random? random = null)
    {
        var source = random ?? Random.Shared;
        return () =>
        {
            var (min, max) = range();
            return source.Next(min, max + 1);
        };
    }
}
