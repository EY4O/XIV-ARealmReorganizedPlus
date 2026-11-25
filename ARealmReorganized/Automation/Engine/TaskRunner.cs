using System;
using System.Collections.Generic;
using System.Threading;

namespace ARealmReorganized.Automation.Engine;

public enum StepResult { Wait, Done, Retry }

// One unit of a run. Poll is called once per game frame until it reports Done. A step
// that sends something to the game must keep Retries at zero: a move is never sent twice.
// EndsItem marks the last step of one item, set or materia, so progress can be counted in
// the things the player ticked rather than in steps.
public sealed record RunStep(string Name, Func<StepResult> Poll, TimeSpan Timeout, int Retries = 0, bool EndsItem = false);

// Works through a queue of steps, one poll per tick on the game thread. A step that
// throws, times out or runs out of retries ends the run and trips the halt switch, so
// nothing else moves until the player has looked at the game and resumed.
public sealed class TaskRunner(HaltSwitch halt, Func<DateTimeOffset>? clock = null)
{
    private readonly Func<DateTimeOffset> now = clock ?? (() => DateTimeOffset.UtcNow);
    private readonly Queue<RunStep> steps = new();
    private RunStep? current;
    private DateTimeOffset deadline;
    private DateTimeOffset startedAt;
    private int attempts;
    private CancellationToken token;

    public bool Running { get; private set; }
    public string Status { get; private set; } = "Idle";
    public int TotalSteps { get; private set; }
    public int CompletedSteps { get; private set; }

    // The items of the run and how many are behind it, moved or passed over.
    public int TotalItems { get; private set; }
    public int CompletedItems { get; private set; }

    // How long the rest should take at the speed so far, once there is a speed to go by.
    public TimeSpan? TimeLeft
    {
        get
        {
            if (!Running || CompletedItems == 0 || CompletedItems >= TotalItems) return null;
            var perItem = (now() - startedAt) / CompletedItems;
            return perItem * (TotalItems - CompletedItems);
        }
    }

    public event Action<string>? Changed;

    public void Start(IEnumerable<RunStep> work)
    {
        if (Running || halt.IsHalted) throw new InvalidOperationException("Runner busy or halted.");
        steps.Clear();
        TotalItems = 0;
        foreach (var step in work)
        {
            steps.Enqueue(step);
            if (step.EndsItem) TotalItems++;
        }
        TotalSteps = steps.Count;
        CompletedSteps = 0;
        CompletedItems = 0;
        startedAt = now();
        token = halt.Token;
        current = null;
        Running = true;
        SetStatus("Starting");
    }

    public void Tick()
    {
        if (!Running) return;
        if (token.IsCancellationRequested || halt.IsHalted)
        {
            Stop("Stopped");
            return;
        }

        try
        {
            if (current == null)
            {
                if (!steps.TryDequeue(out current))
                {
                    Stop("Complete");
                    return;
                }
                attempts = 0;
                deadline = now() + current.Timeout;
                SetStatus(current.Name);
            }

            if (now() >= deadline)
                throw new TimeoutException($"Timed out: {current.Name}. Check the game before you resume.");

            var result = current.Poll();
            if (result == StepResult.Done)
            {
                if (current.EndsItem) CompletedItems++;
                current = null;
                CompletedSteps++;
            }
            else if (result == StepResult.Retry)
            {
                if (attempts++ >= current.Retries) throw new InvalidOperationException("Retry limit: " + current.Name);
                deadline = now() + current.Timeout;
            }
        }
        catch (Exception ex)
        {
            Stop("Failed: " + ex.Message);
            halt.Halt(Status);
        }
    }

    // Stops and records the reason; only raises Changed when a run was actually active.
    public void Stop(string reason)
    {
        var wasRunning = Running;
        Running = false;
        steps.Clear();
        current = null;
        Status = reason;
        if (wasRunning) Changed?.Invoke(reason);
    }

    private void SetStatus(string value)
    {
        Status = value;
        Changed?.Invoke(value);
    }
}
