namespace PlayOnLAN.Poc;

// One pending or active client. No lock is held while external code runs.
internal sealed class ConnectionSlot
{
    private readonly object sync = new();
    private bool stopping;
    private bool pending;
    private IDisposable? active;
    private bool cleanupFailed;
    public event Action? CleanupFailed;
    private bool cleanupInProgress;
    private readonly TaskCompletionSource drained = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private void SignalIfDrained()
    {
        if (stopping && !pending && !cleanupInProgress) drained.TrySetResult();
    }

    public bool TryBegin(Func<Task<IDisposable?>> open, out Task completion, Action<IDisposable>? accepted = null)
    {
        lock (sync)
        {
            if (stopping || pending || active is not null || cleanupInProgress || cleanupFailed)
            {
                completion = Task.CompletedTask;
                return false;
            }
            pending = true;
        }
        completion = Task.Run(() => ObserveAsync(open, accepted));
        return true;
    }

    private async Task ObserveAsync(Func<Task<IDisposable?>> open, Action<IDisposable>? accepted)
    {
        IDisposable? resource = null;
        try
        {
            resource = await open().ConfigureAwait(false);
            IDisposable? admitted = null;
            lock (sync)
            {
                if (!stopping && resource is not null)
                {
                    active = admitted = resource;
                    resource = null;
                }
            }
            if (admitted is not null)
            {
                try { accepted?.Invoke(admitted); }
                catch { ReleaseActive(admitted); throw; }
            }
        }
        catch (Exception error)
        {
            // Exception messages can contain credentials or device identifiers.
            SafeLog.Error($"Connection operation failed: {error.GetType().Name} (0x{error.HResult:X8}).");
        }
        finally
        {
            if (resource is not null) Release(resource);
            lock (sync) { pending = false; SignalIfDrained(); }
        }
    }

    public (bool Pending, bool CleanupFailed) Stop()
    {
        IDisposable? resource;
        lock (sync)
        {
            stopping = true;
            resource = active;
            active = null;
            if (resource is not null) cleanupInProgress = true;
        }
        if (resource is not null) ReleaseAsync(resource);
        lock (sync) { SignalIfDrained(); return (pending || cleanupInProgress, cleanupFailed); }
    }

    public void ReleaseActive(IDisposable resource)
    {
        lock (sync)
        {
            if (!ReferenceEquals(active, resource)) return;
            active = null;
            cleanupInProgress = true;
        }
        ReleaseAsync(resource);
    }

    private void ReleaseAsync(IDisposable resource) => _ = Task.Run(() =>
    {
        try { Release(resource); }
        finally { lock (sync) { cleanupInProgress = false; SignalIfDrained(); } }
    });

    public async Task<bool> WaitForCleanupAsync(TimeSpan timeout)
    {
        Stop();
        if (!await PublisherCoordinator.CompletesWithinAsync(drained.Task, timeout).ConfigureAwait(false)) return false;
        lock (sync) return !cleanupFailed;
    }

    private void Release(IDisposable resource)
    {
        try { resource.Dispose(); }
        catch (Exception error)
        {
            lock (sync) cleanupFailed = true;
            try { CleanupFailed?.Invoke(); } catch { /* Cleanup uncertainty is already recorded. */ }
            SafeLog.Error($"Connection cleanup failed: {error.GetType().Name} (0x{error.HResult:X8}).");
        }
    }
}

internal static class SafeLog
{
    // A closed diagnostic stream must not prevent cleanup or fault an event task.
    public static void Error(string message)
    {
        try { Console.Error.WriteLine(message); }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
    }
    public static void Info(string message)
    {
        try { Console.WriteLine(message); }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
    }
}
