using System;

namespace ARealmReorganized.Automation.Engine;

// How a run's remaining time is said. It is an estimate from the speed so far, so it is
// rounded to what an estimate can honestly claim.
public static class RunProgress
{
    public static string TimeLeft(TimeSpan time)
    {
        if (time < TimeSpan.FromSeconds(10)) return "a few seconds left";
        if (time < TimeSpan.FromSeconds(55))
        {
            var seconds = (int)Math.Round(time.TotalSeconds / 10) * 10;
            return $"about {seconds} s left";
        }
        if (time < TimeSpan.FromMinutes(59.5))
        {
            var minutes = Math.Max(1, (int)Math.Round(time.TotalMinutes));
            return $"about {minutes} min left";
        }

        var hours = (int)time.TotalHours;
        var rest = (int)Math.Round((time - TimeSpan.FromHours(hours)).TotalMinutes / 5) * 5;
        if (rest == 60)
        {
            hours++;
            rest = 0;
        }
        return rest == 0 ? $"about {hours} h left" : $"about {hours} h {rest} min left";
    }
}
