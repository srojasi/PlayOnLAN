namespace PlayOnLAN.Poc;

internal enum PublisherPhase { Created, Starting, Active, Stopping, Completed }
internal enum PublisherNotice { Started, Stopped, Aborted }
internal enum ShutdownOutcome { Confirmed, NotStarted, RecoveryRequired }

// Owns managed state only. WinRT cancellation and radio cleanup are not assumed.
internal sealed class PublisherCoordinator
{
    private readonly object sync = new();
    private readonly TaskCompletionSource stopRequested = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task? startTask;
    private Task<ShutdownOutcome>? stopTask;
    private PublisherPhase phase;
    private bool failed;
    private bool stopInvoked;
    private bool stopConfirmed;
    private string failureReason = "Publisher failed or cleanup could not be confirmed.";
    private readonly Action? beforeFailure;

    public PublisherCoordinator(Action? beforeFailure = null) => this.beforeFailure = beforeFailure;

    public PublisherPhase Phase { get { lock (sync) return phase; } }
    public string FailureReason { get { lock (sync) return failureReason; } }
    public Task StopRequested => stopRequested.Task;
    public bool StopConfirmed { get { lock (sync) return stopConfirmed; } }

    public bool TryStart(Func<Task> start)
    {
        Task operation;
        lock (sync)
        {
            if (phase != PublisherPhase.Created) return false;
            phase = PublisherPhase.Starting;
            // The delegate runs outside the lock even if it performs synchronous WinRT work.
            operation = Task.Run(start);
            startTask = operation;
        }
        _ = ObserveStartAsync(operation);
        return true;
    }

    private async Task ObserveStartAsync(Task task)
    {
        try { await task.ConfigureAwait(false); }
        catch (Exception error)
        {
            SafeLog.Error($"Publisher start failed: {error.GetType().Name} (0x{error.HResult:X8}).");
            Fail();
        }
    }

    public void Notice(PublisherNotice notice)
    {
        lock (sync)
        {
            if (phase == PublisherPhase.Completed) return;
            if (notice == PublisherNotice.Started && phase == PublisherPhase.Starting)
                phase = PublisherPhase.Active;
            else if (notice == PublisherNotice.Aborted)
            {
                failed = true;
                phase = PublisherPhase.Stopping;
                stopRequested.TrySetResult();
            }
            else if (notice == PublisherNotice.Stopped)
            {
                if (phase == PublisherPhase.Stopping && stopInvoked) stopped.TrySetResult();
                else { failed = true; phase = PublisherPhase.Stopping; stopRequested.TrySetResult(); }
            }
        }
    }

    public void Fail()
    {
        try { beforeFailure?.Invoke(); }
        catch { /* Still transition to recovery if admission cannot be closed. */ }
        lock (sync)
        {
            if (phase == PublisherPhase.Completed) return;
            failed = true;
            phase = PublisherPhase.Stopping;
            stopRequested.TrySetResult();
        }
    }

    public void RequestStop()
    {
        lock (sync)
        {
            if (phase == PublisherPhase.Completed) return;
            phase = PublisherPhase.Stopping;
            stopRequested.TrySetResult();
        }
    }

    public Task<ShutdownOutcome> StopAsync(Func<Task> stop, TimeSpan timeout, bool clientCleanupUncertain)
    {
        lock (sync)
        {
            if (stopTask is not null) return stopTask;
            phase = PublisherPhase.Stopping;
            stopRequested.TrySetResult();
            stopTask = Task.Run(() => StopCoreAsync(stop, timeout, clientCleanupUncertain));
            return stopTask;
        }
    }

    private async Task<ShutdownOutcome> StopCoreAsync(Func<Task> stop, TimeSpan timeout, bool uncertain)
    {
        try
        {
            Task? start;
            lock (sync) start = startTask;
            if (start is null) return Finish(uncertain ? ShutdownOutcome.RecoveryRequired : ShutdownOutcome.NotStarted);
            if (start is not null)
            {
                if (!await CompletesWithinAsync(start, timeout).ConfigureAwait(false))
                {
                    _ = StopAfterLateStartAsync(start, stop);
                    return Finish(ShutdownOutcome.RecoveryRequired, "Publisher startup did not finish before the shutdown deadline.");
                }
                try { await start.ConfigureAwait(false); }
                catch { uncertain = true; }
            }
            Task operation = Task.Run(async () =>
            {
                lock (sync) stopInvoked = true;
                await stop().ConfigureAwait(false);
            });
            if (!await CompletesWithinAsync(operation, timeout).ConfigureAwait(false))
            {
                _ = ObserveLateAsync(operation);
                return Finish(ShutdownOutcome.RecoveryRequired, "Publisher stop request timed out.");
            }
            await operation.ConfigureAwait(false);
            if (!await CompletesWithinAsync(stopped.Task, timeout).ConfigureAwait(false))
                return Finish(ShutdownOutcome.RecoveryRequired, "Publisher stop confirmation timed out.");
            lock (sync) stopConfirmed = true;
            return Finish(uncertain ? ShutdownOutcome.RecoveryRequired : ShutdownOutcome.Confirmed,
                uncertain ? "Client cleanup or publisher startup remains uncertain." : null);
        }
        catch (Exception error)
        {
            SafeLog.Error($"Publisher shutdown exception: {error.GetType().Name} (0x{error.HResult:X8}).");
            return Finish(ShutdownOutcome.RecoveryRequired, $"Publisher stop failed: {error.GetType().Name} (0x{error.HResult:X8}).");
        }
    }

    private ShutdownOutcome Finish(ShutdownOutcome outcome, string? reason = null)
    {
        lock (sync)
        {
            phase = PublisherPhase.Completed;
            if (reason is not null) failureReason = reason;
            return failed ? ShutdownOutcome.RecoveryRequired : outcome;
        }
    }

    private static async Task StopAfterLateStartAsync(Task start, Func<Task> stop)
    {
        try { await start.ConfigureAwait(false); await stop().ConfigureAwait(false); }
        catch { /* Result is already recovery-required; observe the late failure. */ }
    }

    private static async Task ObserveLateAsync(Task operation)
    {
        try { await operation.ConfigureAwait(false); }
        catch { /* Result is already recovery-required; observe the late failure. */ }
    }

    // Dispose timeout timers immediately after a successful operation; never cancel the operation itself.
    public static async Task<bool> CompletesWithinAsync(Task operation, TimeSpan timeout)
    {
        if (operation.IsCompleted) return true;
        using var timerCancellation = new CancellationTokenSource();
        Task timer = Task.Delay(timeout, timerCancellation.Token);
        try { return await Task.WhenAny(operation, timer).ConfigureAwait(false) == operation; }
        finally { timerCancellation.Cancel(); }
    }

    public static async Task<bool> DetachAsync(Action detach, TimeSpan timeout)
    {
        Task operation = Task.Run(detach);
        if (!await CompletesWithinAsync(operation, timeout).ConfigureAwait(false))
        {
            _ = ObserveLateAsync(operation);
            return false;
        }
        try { await operation.ConfigureAwait(false); return true; }
        catch { return false; }
    }
}
