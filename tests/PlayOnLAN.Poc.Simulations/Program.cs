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
Console.WriteLine($"Simulation results: {passed} passed, {failed} failed. No real networking was used.");
return failed == 0 ? 0 : 1;

async Task Run(string name, Func<Task> test)
{
    try { await test(); passed++; Console.WriteLine($"PASS {name}"); }
    catch (Exception error) { failed++; Console.Error.WriteLine($"FAIL {name}: {error.GetType().Name}"); }
}
static void Check(bool condition) { if (!condition) throw new InvalidOperationException("Assertion failed"); }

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
