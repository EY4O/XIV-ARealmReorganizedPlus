using ARealmReorganized.Automation.Engine;

namespace ARealmReorganized.Tests;

public class HaltSwitchTests
{
    [Fact]
    public void Halt_CancelsTokenAndKeepsFirstReason()
    {
        var halt = new HaltSwitch();
        var token = halt.Token;
        string? raised = null;
        halt.Halted += reason => raised = reason;

        Assert.True(halt.Halt("user"));
        Assert.False(halt.Halt("second"));

        Assert.True(halt.IsHalted);
        Assert.True(token.IsCancellationRequested);
        Assert.Equal("user", halt.Reason);
        Assert.Equal("user", raised);
    }

    [Fact]
    public void Reset_ClearsAndIssuesFreshToken()
    {
        var halt = new HaltSwitch();
        halt.Halt("x");
        halt.Reset();

        Assert.False(halt.IsHalted);
        Assert.Null(halt.Reason);
        Assert.False(halt.Token.IsCancellationRequested);
    }
}

public class ActionPacerTests
{
    [Fact]
    public void EveryMoveSharesTheGapAndNoneCatchUpInABurst()
    {
        var time = TimeSpan.Zero;
        var pacer = new ActionPacer(new HaltSwitch(), () => 2000, () => time);

        Assert.True(pacer.TryAcquire("restore"));
        Assert.False(pacer.TryAcquire("store"));
        time = TimeSpan.FromMilliseconds(1999);
        Assert.False(pacer.TryAcquire("store"));
        time = TimeSpan.FromSeconds(2);
        Assert.True(pacer.TryAcquire("store"));

        // A long idle stretch earns one move, not a backlog of them.
        time = TimeSpan.FromMinutes(1);
        Assert.True(pacer.TryAcquire("restore"));
        Assert.False(pacer.TryAcquire("restore again"));
    }

    [Fact]
    public void EachMoveDrawsItsOwnGap()
    {
        var gaps = new Queue<int>([1000, 2000, 1500]);
        var time = TimeSpan.Zero;
        var pacer = new ActionPacer(new HaltSwitch(), gaps.Dequeue, () => time);

        Assert.True(pacer.TryAcquire("first"));
        time = TimeSpan.FromMilliseconds(1000);
        Assert.True(pacer.TryAcquire("second"));
        time = TimeSpan.FromMilliseconds(2999);
        Assert.False(pacer.TryAcquire("third, too soon"));
        time = TimeSpan.FromMilliseconds(3000);
        Assert.True(pacer.TryAcquire("third"));
    }

    [Theory]
    [InlineData(0, 1000)]
    [InlineData(-100, 1000)]
    [InlineData(999999, 5000)]
    public void GapsOutsideTheLimitsAreBounded(int drawn, int effective)
    {
        var time = TimeSpan.Zero;
        var pacer = new ActionPacer(new HaltSwitch(), () => drawn, () => time);

        pacer.TryAcquire("first");
        time = TimeSpan.FromMilliseconds(effective - 1);
        Assert.False(pacer.TryAcquire("early"));
        time += TimeSpan.FromMilliseconds(1);
        Assert.True(pacer.TryAcquire("ready"));
    }

    [Fact]
    public void HumanSpeedStaysBetweenOneAndTwoSeconds()
    {
        var draw = ActionPacer.HumanSpeed(new Random(12345));
        var seen = new HashSet<int>();
        for (var i = 0; i < 5000; i++)
        {
            var gap = draw();
            Assert.InRange(gap, 1000, 2000);
            seen.Add(gap);
        }

        // Uneven, not one fixed value.
        Assert.True(seen.Count > 100);
    }

    [Fact]
    public void HaltBlocksAndResumeDoesNotSkipTheWait()
    {
        var halt = new HaltSwitch();
        var time = TimeSpan.Zero;
        var pacer = new ActionPacer(halt, () => 2000, () => time);

        pacer.TryAcquire("first");
        halt.Halt("STOP");
        time = TimeSpan.FromSeconds(10);
        Assert.False(pacer.TryAcquire("blocked"));

        halt.Reset();
        time = TimeSpan.FromSeconds(1);
        Assert.False(pacer.TryAcquire("too soon"));
        time = TimeSpan.FromSeconds(2);
        Assert.True(pacer.TryAcquire("fresh run"));
    }

    [Fact]
    public void DeferStartsTheWaitOverAndOnlyRealMovesAreReported()
    {
        var time = TimeSpan.Zero;
        var allowed = new List<string>();
        var pacer = new ActionPacer(new HaltSwitch(), () => 2000, () => time);
        pacer.Allowed += allowed.Add;

        pacer.Defer();
        Assert.False(pacer.TryAcquire("store"));
        Assert.Empty(allowed);

        time = TimeSpan.FromSeconds(2);
        Assert.True(pacer.TryAcquire("store"));
        Assert.Equal(["store"], allowed);
    }
}

public class TaskRunnerTests
{
    private static RunStep Step(string name, Func<StepResult> poll, int retries = 0) =>
        new(name, poll, TimeSpan.FromSeconds(10), retries);

    [Fact]
    public void RunsStepsInOrderOnePollPerTick()
    {
        var order = new List<string>();
        var statuses = new List<string>();
        var runner = new TaskRunner(new HaltSwitch());
        runner.Changed += statuses.Add;

        runner.Start([
            Step("a", () => { order.Add("a"); return StepResult.Done; }),
            Step("b", () => { order.Add("b"); return StepResult.Done; }),
        ]);
        Assert.True(runner.Running);
        Assert.Equal(2, runner.TotalSteps);

        runner.Tick();
        Assert.Equal(["a"], order);
        Assert.Equal(1, runner.CompletedSteps);
        runner.Tick();
        Assert.Equal(["a", "b"], order);
        runner.Tick();

        Assert.False(runner.Running);
        Assert.Equal("Complete", runner.Status);
        Assert.Equal(2, runner.CompletedSteps);
        Assert.Equal(["Starting", "a", "b", "Complete"], statuses);
    }

    [Fact]
    public void AWaitingStepIsPolledAgainUntilItIsDone()
    {
        var polls = 0;
        var runner = new TaskRunner(new HaltSwitch());
        runner.Start([Step("wait", () => ++polls < 3 ? StepResult.Wait : StepResult.Done)]);

        runner.Tick();
        runner.Tick();
        Assert.True(runner.Running);
        Assert.Equal(0, runner.CompletedSteps);
        runner.Tick();
        runner.Tick();

        Assert.Equal(3, polls);
        Assert.Equal("Complete", runner.Status);
    }

    [Fact]
    public void ATimeoutEndsTheRunAndHalts()
    {
        var halt = new HaltSwitch();
        var time = DateTimeOffset.UnixEpoch;
        var later = false;
        var runner = new TaskRunner(halt, () => time);
        runner.Start([
            Step("never confirms", () => StepResult.Wait),
            Step("later", () => { later = true; return StepResult.Done; }),
        ]);

        runner.Tick();
        time += TimeSpan.FromSeconds(10);
        runner.Tick();

        Assert.False(runner.Running);
        Assert.True(halt.IsHalted);
        Assert.StartsWith("Failed: Timed out: never confirms", runner.Status);
        Assert.Equal(runner.Status, halt.Reason);

        runner.Tick();
        Assert.False(later);
    }

    [Fact]
    public void AThrowingStepEndsTheRunAndHaltsWithTheReason()
    {
        var halt = new HaltSwitch();
        var runner = new TaskRunner(halt);
        runner.Start([Step("check", () => throw new InvalidOperationException("The dresser is closed."))]);

        runner.Tick();

        Assert.False(runner.Running);
        Assert.True(halt.IsHalted);
        Assert.Equal("Failed: The dresser is closed.", halt.Reason);
    }

    [Fact]
    public void ASendingStepIsNeverRetried()
    {
        var halt = new HaltSwitch();
        var sent = 0;
        var runner = new TaskRunner(halt);
        runner.Start([Step("send", () => { sent++; return StepResult.Retry; })]);

        runner.Tick();
        runner.Tick();

        Assert.Equal(1, sent);
        Assert.True(halt.IsHalted);
        Assert.Equal("Failed: Retry limit: send", halt.Reason);
    }

    [Fact]
    public void AReadingStepMayRetryUpToItsLimit()
    {
        var halt = new HaltSwitch();
        var polls = 0;
        var runner = new TaskRunner(halt);
        runner.Start([Step("read", () => ++polls <= 2 ? StepResult.Retry : StepResult.Done, retries: 2)]);

        runner.Tick();
        runner.Tick();
        runner.Tick();
        runner.Tick();

        Assert.Equal(3, polls);
        Assert.False(halt.IsHalted);
        Assert.Equal("Complete", runner.Status);
    }

    [Fact]
    public void AHaltStopsTheRunBeforeTheNextStepIsPolled()
    {
        var halt = new HaltSwitch();
        var polled = new List<string>();
        var runner = new TaskRunner(halt);
        runner.Start([
            Step("a", () => { polled.Add("a"); return StepResult.Done; }),
            Step("b", () => { polled.Add("b"); return StepResult.Done; }),
        ]);

        runner.Tick();
        halt.Halt("STOP");
        runner.Tick();
        runner.Tick();

        Assert.Equal(["a"], polled);
        Assert.False(runner.Running);
        Assert.Equal("Stopped", runner.Status);
    }

    [Fact]
    public void ARunHaltedThenResumedDoesNotCarryOn()
    {
        var halt = new HaltSwitch();
        var polled = 0;
        var runner = new TaskRunner(halt);
        runner.Start([
            Step("a", () => { polled++; return StepResult.Done; }),
            Step("b", () => { polled++; return StepResult.Done; }),
        ]);

        runner.Tick();
        halt.Halt("STOP");
        halt.Reset();
        runner.Tick();

        Assert.Equal(1, polled);
        Assert.False(runner.Running);
    }

    [Fact]
    public void CannotStartWhileHaltedOrAlreadyRunning()
    {
        var halt = new HaltSwitch();
        var runner = new TaskRunner(halt);
        runner.Start([Step("a", () => StepResult.Wait)]);
        Assert.Throws<InvalidOperationException>(() => runner.Start([Step("b", () => StepResult.Done)]));

        runner.Stop("Stopped");
        halt.Halt("STOP");
        Assert.Throws<InvalidOperationException>(() => runner.Start([Step("c", () => StepResult.Done)]));
    }

    [Fact]
    public void TimeAloneNeverStandsInForConfirmation()
    {
        var halt = new HaltSwitch();
        var time = TimeSpan.Zero;
        var confirmed = false;
        var sent = 0;
        var pacer = new ActionPacer(halt, () => 2000, () => time);
        var runner = new TaskRunner(halt);
        runner.Start([
            new("send", () => { if (!pacer.TryAcquire("move")) return StepResult.Wait; sent++; return StepResult.Done; }, TimeSpan.FromMinutes(1)),
            new("confirm", () => confirmed ? StepResult.Done : StepResult.Wait, TimeSpan.FromMinutes(1)),
            new("send next", () => { if (!pacer.TryAcquire("next move")) return StepResult.Wait; sent++; return StepResult.Done; }, TimeSpan.FromMinutes(1)),
        ]);

        runner.Tick();
        time = TimeSpan.FromSeconds(20);
        runner.Tick();
        runner.Tick();
        Assert.Equal(1, sent);

        confirmed = true;
        runner.Tick();
        runner.Tick();
        Assert.Equal(2, sent);
    }
}

public class ActionLogTests
{
    [Fact]
    public void Record_StoresTheEntryWithTheClockTime()
    {
        var time = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        var log = new ActionLog(clock: () => time);

        var entry = log.Record("Restore", "Done", "Moved to the inventory.", "Some Robe");

        Assert.Equal(time, entry.Time);
        Assert.Equal("Some Robe", entry.Item);
        Assert.Equal([entry], log.Snapshot());
    }

    [Fact]
    public void Capacity_DropsOldestFirst()
    {
        var log = new ActionLog(capacity: 2);
        log.Record("a", "", "");
        log.Record("b", "", "");
        log.Record("c", "", "");

        Assert.Equal(2, log.Count);
        Assert.Equal(["b", "c"], log.Snapshot().Select(e => e.Action));
    }

    [Fact]
    public void Clear_Empties()
    {
        var log = new ActionLog();
        log.Record("a", "", "");
        log.Clear();

        Assert.Equal(0, log.Count);
    }
}

// A run of several paced steps, the shape every batch has.
public class PacedRunTests
{
    [Fact]
    public void EveryStepWaitsForThePacerAndLogsOnce()
    {
        var halt = new HaltSwitch();
        var time = TimeSpan.Zero;
        var pacer = new ActionPacer(halt, () => 1000, () => time);
        var log = new ActionLog();
        var runner = new TaskRunner(halt);
        runner.Start(Enumerable.Range(1, 3).Select(number => new RunStep($"Step {number}", () =>
        {
            if (!pacer.TryAcquire("Step")) return StepResult.Wait;
            log.Record("Run", "Step done", "", $"Step {number} of 3");
            return StepResult.Done;
        }, TimeSpan.FromSeconds(30))));

        // Many frames pass inside one gap; only one step may go through in each.
        for (var frame = 0; frame < 50; frame++) runner.Tick();
        Assert.Equal(1, log.Count);

        time = TimeSpan.FromSeconds(1);
        for (var frame = 0; frame < 50; frame++) runner.Tick();
        Assert.Equal(2, log.Count);

        time = TimeSpan.FromSeconds(2);
        for (var frame = 0; frame < 50; frame++) runner.Tick();

        Assert.Equal(3, log.Count);
        Assert.False(runner.Running);
        Assert.Equal("Complete", runner.Status);
        Assert.Equal("Step 3 of 3", log.Snapshot()[^1].Item);
    }
}
