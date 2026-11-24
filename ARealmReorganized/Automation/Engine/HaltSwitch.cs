using System;
using System.Threading;

namespace ARealmReorganized.Automation.Engine;

// The emergency stop. Once halted, nothing may act until the player clears it with
// Reset. The task runner checks it before every step, and the pacer before every move.
public sealed class HaltSwitch
{
    private readonly object gate = new();
    private CancellationTokenSource cts = new();

    public bool IsHalted { get; private set; }

    public string? Reason { get; private set; }

    // Cancelled when a halt is triggered. Get a fresh token after each reset.
    public CancellationToken Token
    {
        get { lock (gate) return cts.Token; }
    }

    public event Action<string>? Halted;

    // Returns false if already halted, so the first reason is the one that is kept.
    public bool Halt(string reason)
    {
        lock (gate)
        {
            if (IsHalted) return false;
            IsHalted = true;
            Reason = reason;
            cts.Cancel();
        }
        Halted?.Invoke(reason);
        return true;
    }

    public void Reset()
    {
        lock (gate)
        {
            if (!IsHalted) return;
            cts.Dispose();
            cts = new CancellationTokenSource();
            IsHalted = false;
            Reason = null;
        }
    }
}
