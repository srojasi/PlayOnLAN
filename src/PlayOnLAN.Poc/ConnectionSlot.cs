namespace PlayOnLAN.Poc;

// One pending or active client. No lock is held while external code runs.
internal sealed class ConnectionSlot
{
    private readonly object sync = new();
    private bool stopping;
    private bool pending;
    private IDisposable? active;
    private bool cleanupFailed;
    private bool cleanupInProgress;

    public bool TryBegin(Func<Task<IDisposable?>> open, out Task completion)
    {
        lock (sync)
        {
            if (stopping || pending || active is not null)
            {
                completion = Task.CompletedTask;
                return false;
            }
            pending = true;
        }
        completion = Task.Run(() => ObserveAsync(open));
        return true;
    }

    private async Task ObserveAsync(Func<Task<IDisposable?>> open)
    {
        IDisposable? resource = null;
        try
        {
            resource = await open().ConfigureAwait(false);
            lock (sync)
            {
                if (!stopping && resource is not null)
                {
                    active = resource;
                    resource = null;
                }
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
            lock (sync) pending = false;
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
        if (resource is not null)
            _ = Task.Run(() =>
            {
                try { Release(resource); }
                finally { lock (sync) cleanupInProgress = false; }
            });
        lock (sync) return (pending || cleanupInProgress, cleanupFailed);
    }

    private void Release(IDisposable resource)
    {
        try { resource.Dispose(); }
        catch (Exception error)
        {
            lock (sync) cleanupFailed = true;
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
