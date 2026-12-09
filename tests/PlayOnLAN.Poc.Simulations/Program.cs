using PlayOnLAN.Poc;

int passed = 0;
int failed = 0;
await Run("successful connection and cleanup", async () =>
{
    var slot = new ConnectionSlot();
    var resource = new Resource();
    Check(slot.TryBegin(() => Task.FromResult<IDisposable?>(resource), out Task operation));
    await operation;
    slot.Stop();
    await resource.Released.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Check(resource.Disposals == 1);
});
await Run("connection failure is observed and redacted", async () =>
{
    var previous = Console.Error;
    using var capture = new StringWriter();
    Console.SetError(capture);
    try
    {
        var slot = new ConnectionSlot();
        Check(slot.TryBegin(() => Task.FromException<IDisposable?>(new Exception("secret-password")), out Task task));
        await task;
        Check(!capture.ToString().Contains("secret-password", StringComparison.Ordinal));
        Check(!slot.Stop().Pending);
    }
    finally { Console.SetError(previous); }
});
await Run("stop without client and repeated stop", () =>
{
    var slot = new ConnectionSlot();
    Check(!slot.Stop().Pending && !slot.Stop().Pending);
    Check(!slot.TryBegin(() => Task.FromResult<IDisposable?>(null), out _));
    return Task.CompletedTask;
});
await Run("pending operation never completes and stop returns", () =>
{
    var slot = new ConnectionSlot();
    var pending = new TaskCompletionSource<IDisposable?>(TaskCreationOptions.RunContinuationsAsynchronously);
    Check(slot.TryBegin(() => pending.Task, out _));
    Check(slot.Stop().Pending);
    Check(slot.Stop().Pending);
    return Task.CompletedTask;
});
await Run("late result disposed after stop", async () =>
{
    var slot = new ConnectionSlot();
    var pending = new TaskCompletionSource<IDisposable?>(TaskCreationOptions.RunContinuationsAsynchronously);
    var resource = new Resource();
    Check(slot.TryBegin(() => pending.Task, out Task operation));
    Check(slot.Stop().Pending);
    pending.SetResult(resource);
    await operation.WaitAsync(TimeSpan.FromSeconds(2));
    Check(resource.Disposals == 1);
    Check(!slot.Stop().Pending);
});
await Run("late fault observed after stop", async () =>
{
    var slot = new ConnectionSlot();
    var pending = new TaskCompletionSource<IDisposable?>(TaskCreationOptions.RunContinuationsAsynchronously);
    Check(slot.TryBegin(() => pending.Task, out Task operation));
    slot.Stop();
    pending.SetException(new InvalidOperationException("private-data"));
    await operation.WaitAsync(TimeSpan.FromSeconds(2));
    Check(!slot.Stop().Pending);
});
await Run("canceled operation after stop is observed", async () =>
{
    var slot = new ConnectionSlot();
    var pending = new TaskCompletionSource<IDisposable?>(TaskCreationOptions.RunContinuationsAsynchronously);
    Check(slot.TryBegin(() => pending.Task, out Task operation));
    Check(slot.Stop().Pending);
    pending.SetCanceled();
    await operation.WaitAsync(TimeSpan.FromSeconds(2));
    Check(!slot.Stop().Pending);
});
await Run("blocked resource disposal does not block stop", async () =>
{
    var slot = new ConnectionSlot();
    var resource = new BlockingResource();
    Check(slot.TryBegin(() => Task.FromResult<IDisposable?>(resource), out Task operation));
    await operation;
    Check(slot.Stop().Pending);
    await resource.Entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Check(slot.Stop().Pending);
    resource.Unblock.Set();
    await resource.Released.Task.WaitAsync(TimeSpan.FromSeconds(2));
});
await Run("concurrent admission and stop repeated 100 times", async () =>
{
    for (int i = 0; i < 100; i++)
    {
        var slot = new ConnectionSlot();
        var pending = new TaskCompletionSource<IDisposable?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var resource = new Resource();
        Task<(bool Accepted, Task Completion)>[] callers = Enumerable.Range(0, 32).Select(_ => Task.Run(() =>
        {
            bool accepted = slot.TryBegin(() => pending.Task, out Task completion);
            return (accepted, completion);
        })).ToArray();
        var outcomes = await Task.WhenAll(callers);
        Check(outcomes.Count(x => x.Accepted) == 1);
        Check(slot.Stop().Pending);
        Check(!slot.TryBegin(() => Task.FromResult<IDisposable?>(null), out _));
        pending.SetResult(resource);
        await Task.WhenAll(outcomes.Select(x => x.Completion)).WaitAsync(TimeSpan.FromSeconds(2));
        Check(resource.Disposals == 1);
    }
});
await Run("publisher startup and confirmed stop", async () =>
{
    var p = new PublisherCoordinator();
    Check(p.TryStart(() => Task.CompletedTask));
    p.Notice(PublisherNotice.Started);
    Check(p.Phase == PublisherPhase.Active);
    Check(await StopConfirmed(p) == ShutdownOutcome.Confirmed);
    Check(p.Phase == PublisherPhase.Completed);
});
await Run("cancel before startup never invokes publisher", async () =>
{
    var p = new PublisherCoordinator();
    bool invoked = false;
    p.RequestStop();
    Check(!p.TryStart(() => { invoked = true; return Task.CompletedTask; }));
    Check(await p.StopAsync(() => { invoked = true; return Task.CompletedTask; }, TimeSpan.FromSeconds(1), false) == ShutdownOutcome.NotStarted);
    Check(!invoked);
});
await Run("publisher startup failure requires recovery", async () =>
{
    var p = new PublisherCoordinator();
    Check(p.TryStart(() => Task.FromException(new InvalidOperationException("sensitive"))));
    await p.StopRequested.WaitAsync(TimeSpan.FromSeconds(2));
    Check(await StopConfirmed(p) == ShutdownOutcome.RecoveryRequired);
});
await Run("closed error stream does not prevent failure handling", async () =>
{
    var previous = Console.Error;
    using var broken = new BrokenWriter();
    Console.SetError(broken);
    try
    {
        var p = new PublisherCoordinator();
        Check(p.TryStart(() => Task.FromException(new IOException("private"))));
        await p.StopRequested.WaitAsync(TimeSpan.FromSeconds(2));
        Check(await StopConfirmed(p) == ShutdownOutcome.RecoveryRequired);
    }
    finally { Console.SetError(previous); }
});
await Run("cancel during startup ignores late Started", async () =>
{
    var p = new PublisherCoordinator();
    var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    Check(p.TryStart(() => start.Task));
    p.RequestStop();
    p.Notice(PublisherNotice.Started);
    Check(p.Phase == PublisherPhase.Stopping);
    start.SetResult();
    Check(await StopConfirmed(p) == ShutdownOutcome.Confirmed);
});
await Run("unexpected publisher abort requires recovery", async () =>
{
    var p = new PublisherCoordinator();
    Check(p.TryStart(() => Task.CompletedTask));
    p.Notice(PublisherNotice.Started);
    p.Notice(PublisherNotice.Aborted);
    Check(p.StopRequested.IsCompleted);
    p.Notice(PublisherNotice.Started);
    Check(p.Phase == PublisherPhase.Stopping);
    Check(await StopConfirmed(p) == ShutdownOutcome.RecoveryRequired);
});
await Run("aborted with success error and stop exception preserve recovery", async () =>
{
    // The coordinator consumes the Aborted notice; Success is an event error-field
    // value, not a successful start and not a managed shutdown confirmation.
    var p = new PublisherCoordinator();
    Check(p.TryStart(() => Task.CompletedTask));
    p.Notice(PublisherNotice.Aborted);
    Check(p.StopRequested.IsCompleted && p.Phase == PublisherPhase.Stopping);
    var outcome = await p.StopAsync(() => Task.FromException(new InvalidOperationException("private-value")), TimeSpan.FromSeconds(1), false);
    Check(outcome == ShutdownOutcome.RecoveryRequired);
    Check(p.FailureReason.Contains("InvalidOperationException", StringComparison.Ordinal));
    Check(p.FailureReason.Contains("0x80131509", StringComparison.Ordinal));
    Check(!p.FailureReason.Contains("private-value", StringComparison.Ordinal));
});
await Run("aborted followed by no-op stop stays unconfirmed", async () =>
{
    var p = new PublisherCoordinator();
    Check(p.TryStart(() => Task.CompletedTask));
    p.Notice(PublisherNotice.Aborted);
    var outcome = await p.StopAsync(() => Task.CompletedTask, TimeSpan.FromMilliseconds(30), false).WaitAsync(TimeSpan.FromSeconds(2));
    Check(outcome == ShutdownOutcome.RecoveryRequired);
    Check(p.FailureReason.Contains("confirmation timed out", StringComparison.Ordinal));
});
await Run("stop during stalled startup is bounded and late stop attempted", async () =>
{
    var p = new PublisherCoordinator();
    var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var lateStop = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    Check(p.TryStart(() => start.Task));
    p.RequestStop();
    var result = await p.StopAsync(() => { lateStop.TrySetResult(); return Task.CompletedTask; }, TimeSpan.FromMilliseconds(30), false).WaitAsync(TimeSpan.FromSeconds(2));
    Check(result == ShutdownOutcome.RecoveryRequired && p.Phase == PublisherPhase.Completed);
    Check(p.FailureReason.Contains("startup", StringComparison.Ordinal));
    p.Notice(PublisherNotice.Started);
    Check(p.Phase == PublisherPhase.Completed);
    start.SetResult();
    await lateStop.Task.WaitAsync(TimeSpan.FromSeconds(2));
});
await Run("stop confirmation timeout requires recovery", async () =>
{
    var p = new PublisherCoordinator();
    Check(p.TryStart(() => Task.CompletedTask));
    var result = await p.StopAsync(() => Task.CompletedTask, TimeSpan.FromMilliseconds(30), false).WaitAsync(TimeSpan.FromSeconds(2));
    Check(result == ShutdownOutcome.RecoveryRequired);
    Check(p.FailureReason.Contains("confirmation", StringComparison.Ordinal));
    p.Notice(PublisherNotice.Stopped);
    Check(p.Phase == PublisherPhase.Completed);
});
await Run("stalled publisher stop is bounded", async () =>
{
    var p = new PublisherCoordinator();
    var stalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    Check(p.TryStart(() => Task.CompletedTask));
    var result = await p.StopAsync(() => stalled.Task, TimeSpan.FromMilliseconds(30), false).WaitAsync(TimeSpan.FromSeconds(2));
    Check(result == ShutdownOutcome.RecoveryRequired);
    Check(p.FailureReason.Contains("request timed out", StringComparison.Ordinal));
    stalled.SetException(new InvalidOperationException("late fault"));
});
await Run("stop failure requires recovery", async () =>
{
    var p = new PublisherCoordinator();
    Check(p.TryStart(() => Task.CompletedTask));
    Check(await p.StopAsync(() => Task.FromException(new Exception("private")), TimeSpan.FromSeconds(1), false) == ShutdownOutcome.RecoveryRequired);
});
await Run("repeated stop shares operation", async () =>
{
    var p = new PublisherCoordinator();
    var invoked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var stop = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    Check(p.TryStart(() => Task.CompletedTask));
    Task<ShutdownOutcome> first = p.StopAsync(() => { invoked.TrySetResult(); return stop.Task; }, TimeSpan.FromSeconds(1), false);
    Task<ShutdownOutcome> second = p.StopAsync(() => throw new Exception(), TimeSpan.FromSeconds(1), false);
    Check(ReferenceEquals(first, second));
    await invoked.Task.WaitAsync(TimeSpan.FromSeconds(2));
    p.Notice(PublisherNotice.Stopped);
    stop.SetResult();
    Check(await first == ShutdownOutcome.Confirmed);
});
await Run("pending client cleanup prevents successful exit", async () =>
{
    var p = new PublisherCoordinator();
    Check(p.TryStart(() => Task.CompletedTask));
    Check(await p.StopAsync(() => { p.Notice(PublisherNotice.Stopped); return Task.CompletedTask; }, TimeSpan.FromSeconds(1), true) == ShutdownOutcome.RecoveryRequired);
});
await Run("unexpected stopped event is not stop confirmation", async () =>
{
    var p = new PublisherCoordinator();
    Check(p.TryStart(() => Task.CompletedTask));
    p.Notice(PublisherNotice.Started);
    p.Notice(PublisherNotice.Stopped);
    Check(p.StopRequested.IsCompleted);
    Check(await StopConfirmed(p) == ShutdownOutcome.RecoveryRequired);
});
await Run("late events cannot reactivate completed session", async () =>
{
    var p = new PublisherCoordinator();
    Check(p.TryStart(() => Task.CompletedTask));
    Check(await StopConfirmed(p) == ShutdownOutcome.Confirmed);
    p.Notice(PublisherNotice.Started);
    p.Notice(PublisherNotice.Aborted);
    p.Notice(PublisherNotice.Stopped);
    p.RequestStop();
    Check(p.Phase == PublisherPhase.Completed);
});
await Run("stalled event unsubscription is bounded", async () =>
{
    using var release = new ManualResetEventSlim(false);
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    Task<bool> detach = PublisherCoordinator.DetachAsync(() => { entered.TrySetResult(); release.Wait(TimeSpan.FromSeconds(2)); }, TimeSpan.FromMilliseconds(30));
    await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Check(!await detach.WaitAsync(TimeSpan.FromSeconds(2)));
    release.Set();
});
await Run("event unsubscription failure is reported", async () =>
{
    Check(!await PublisherCoordinator.DetachAsync(() => throw new IOException("private"), TimeSpan.FromSeconds(1)));
});
Console.WriteLine($"Simulation results: {passed} passed, {failed} failed. No real networking was used.");
return failed == 0 ? 0 : 1;

async Task Run(string name, Func<Task> test)
{
    try { await test(); passed++; Console.WriteLine($"PASS {name}"); }
    catch (Exception error) { failed++; Console.Error.WriteLine($"FAIL {name}: {error.GetType().Name}"); }
}
static void Check(bool condition) { if (!condition) throw new InvalidOperationException("Assertion failed"); }
static Task<ShutdownOutcome> StopConfirmed(PublisherCoordinator p) =>
    p.StopAsync(() => { p.Notice(PublisherNotice.Stopped); return Task.CompletedTask; }, TimeSpan.FromSeconds(1), false);

sealed class Resource : IDisposable
{
    private int disposals;
    public int Disposals => Volatile.Read(ref disposals);
    public TaskCompletionSource Released { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public void Dispose() { Interlocked.Increment(ref disposals); Released.TrySetResult(); }
}

sealed class BlockingResource : IDisposable
{
    public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Released { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public ManualResetEventSlim Unblock { get; } = new(false);
    public void Dispose()
    {
        Entered.TrySetResult();
        Unblock.Wait(TimeSpan.FromSeconds(2));
        Released.TrySetResult();
    }
}

sealed class BrokenWriter : StringWriter
{
    public override void WriteLine(string? value) => throw new IOException("closed");
}
