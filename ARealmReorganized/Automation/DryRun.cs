using System;
using System.Collections.Generic;
using ARealmReorganized.Automation.Engine;

namespace ARealmReorganized.Automation;

// A run that touches nothing in the game: each step only waits its turn at the pacer and
// writes a log line. It is there to watch the pacing, the status and STOP work before any
// real move depends on them.
public static class DryRun
{
    public const int DefaultSteps = 8;

    public static IReadOnlyList<RunStep> Build(ActionPacer pacer, ActionLog log, int count = DefaultSteps)
    {
        var steps = new List<RunStep>(count);
        for (var i = 1; i <= count; i++)
        {
            var name = $"Test step {i} of {count}";
            steps.Add(new RunStep(name, () =>
            {
                if (!pacer.TryAcquire(name)) return StepResult.Wait;
                log.Record("Test run", "Step done", "No item was moved.", name);
                return StepResult.Done;
            }, TimeSpan.FromSeconds(30), EndsItem: true));
        }
        return steps;
    }
}
