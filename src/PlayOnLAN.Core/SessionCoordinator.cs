using PlayOnLAN.Poc;

namespace PlayOnLAN.Core;

public enum SessionState { Normal, Starting, WaitingForClient, ClientConnected, Stopping, RecoveryRequired, Preparing }
public enum PublisherStatus { Created, Started, Stopped, Aborted }
public enum SessionShutdown { Confirmed, NotStarted, RecoveryRequired }
public sealed record SessionClient(IDisposable Resource, IReadOnlyList<string> LocalEndpoints, IReadOnlyList<string>? RemoteEndpoints = null);

// A platform resource may report loss of the underlying connection.
public interface IClientConnection : IDisposable
{
    bool IsConnected { get; }
    event Action? Disconnected;
}

// Platform implementations report native events; this engine owns all lifecycle decisions.
public interface ISessionPlatform
{
    event Action<PublisherStatus, string>? PublisherChanged;
    event Action<Func<Task<SessionClient?>>, Action>? ClientRequested;
    void Start(string ssid, string password);
    void Stop();
    void DetachClientHandler();
    void DetachPublisherHandler();
}

public sealed class SessionEngine
{
    private readonly ISessionPlatform platform;
    private readonly ConnectionSlot clients = new();
    private readonly PublisherCoordinator lifecycle;
    private readonly object gate = new();
    private readonly TimeSpan timeout;
    private Task<SessionShutdown>? shutdown;
    private SessionState state = SessionState.Normal;
    private PublisherStatus publisherStatus = PublisherStatus.Created;
    private string publisherError = "";
    private IReadOnlyList<string> endpoints = Array.Empty<string>();
    private IReadOnlyList<string> remoteEndpoints = Array.Empty<string>();
    private IDisposable? activeClient;
    private string? password;
    private string ssid = "PlayOnLAN";
    private bool used;
    private IUpstreamControl? upstream;
    private CancellationTokenSource? preparationCancellation;
    private Task? preparation;
    private Task? transition;
    private bool upstreamOwned;
    private bool preparationUncertain;
    private string networkStatus = "Not changed";

    public SessionEngine(ISessionPlatform platform, TimeSpan? timeout = null)
    {
        this.platform = platform;
        this.timeout = timeout ?? TimeSpan.FromSeconds(10);
        lifecycle = new PublisherCoordinator(() => clients.Stop());
        clients.CleanupFailed += lifecycle.Fail;
    }
    public event Action? Changed;
    public SessionState State { get { lock (gate) return state; } }
    public PublisherStatus PublisherStatus { get { lock (gate) return publisherStatus; } }
    public string PublisherError { get { lock (gate) return publisherError; } }
    public string? Password { get { lock (gate) return password; } }
    public string Ssid { get { lock (gate) return ssid; } }
    public IReadOnlyList<string> LocalEndpoints { get { lock (gate) return endpoints; } }
    public IReadOnlyList<string> RemoteEndpoints { get { lock (gate) return remoteEndpoints; } }
    public string FailureReason => lifecycle.FailureReason;
    public Task StopRequested => lifecycle.StopRequested;
    public string NetworkStatus { get { lock (gate) return networkStatus; } }

    private void Notify() { try { Changed?.Invoke(); } catch { /* Frontends cannot interrupt cleanup. */ } }
    public void Start(bool testPassword = false) => Start("PlayOnLAN", Credentials.Generate(testPassword));

    public void Start(string networkName, string networkPassword)
    {
        string? error = NetworkSettings.Validate(networkName, networkPassword);
        if (error is not null) throw new ArgumentException(error);
        lock (gate)
        {
            if (used || shutdown is not null) throw new InvalidOperationException("A session engine can only be started once and cannot start after shutdown.");
            used = true;
            StartPublisher(networkName, networkPassword);
        }
        Notify();
        _ = StopOnRequestAsync();
    }

    // Caller holds gate and has already reserved this engine instance.
    private void StartPublisher(string networkName, string networkPassword)
    {
        ssid = networkName;
        password = networkPassword;
        state = SessionState.Starting;
        platform.PublisherChanged += OnPublisherChanged;
        platform.ClientRequested += OnClientRequested;
        if (!lifecycle.TryStart(() => { platform.Start(networkName, networkPassword); return Task.CompletedTask; }))
            throw new InvalidOperationException("Session cannot start.");
    }

    public Task StartDedicatedAsync(string networkName, string networkPassword, IUpstreamControl control, CancellationToken cancellationToken = default)
    {
        string? error = NetworkSettings.Validate(networkName, networkPassword);
        if (error is not null) throw new ArgumentException(error);
        ArgumentNullException.ThrowIfNull(control);
        lock (gate)
        {
            if (used || shutdown is not null) throw new InvalidOperationException("A session engine can only be started once and cannot start after shutdown.");
            used = true;
            state = SessionState.Preparing;
            upstream = control;
            networkStatus = "Preparing upstream Wi-Fi";
            preparationCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            preparation = Task.Run(() => PrepareAsync(networkName, networkPassword, preparationCancellation.Token));
        }
        Notify();
        return preparation;
    }

    private async Task PrepareAsync(string networkName, string networkPassword, CancellationToken cancellationToken)
    {
        bool started = false;
        try
        {
            if (cancellationToken.IsCancellationRequested)
            {
                lock (gate) networkStatus = "Preparation cancelled before network changes";
                return;
            }
            Task<UpstreamPreparation> operation = Task.Run(() => upstream!.DisconnectAsync(cancellationToken));
            lock (gate) transition = operation;
            UpstreamPreparation result = await operation.WaitAsync(timeout).ConfigureAwait(false);
            lock (gate)
            {
                upstreamOwned = result == UpstreamPreparation.Disconnected;
                preparationUncertain = result == UpstreamPreparation.Uncertain;
                networkStatus = result switch
                {
                    UpstreamPreparation.AlreadyOffline => "Already offline",
                    UpstreamPreparation.Disconnected => "Upstream disconnected by PlayOnLAN",
                    UpstreamPreparation.Failed => "Upstream Wi-Fi requires manual preparation",
                    _ => "Upstream transition uncertain; manual recovery required"
                };
                if (result is UpstreamPreparation.AlreadyOffline or UpstreamPreparation.Disconnected && shutdown is null && !cancellationToken.IsCancellationRequested)
                {
                    StartPublisher(networkName, networkPassword);
                    started = true;
                }
            }
        }
        catch
        {
            // Mark cancellation synchronously even if the queued transition has not begun.
            if (preparationCancellation is not null) _ = ObserveAsync(preparationCancellation.CancelAsync());
            lock (gate) { preparationUncertain = true; networkStatus = "Upstream transition uncertain; manual recovery required"; }
        }
        finally
        {
            Notify();
            if (started) _ = StopOnRequestAsync();
            else _ = Task.Run(StopAsync);
        }
    }
    private async Task StopOnRequestAsync()
    {
        await lifecycle.StopRequested.ConfigureAwait(false);
        await StopAsync().ConfigureAwait(false);
    }
    public Task<SessionShutdown> StopAsync()
    {
        lock (gate)
        {
            if (shutdown is not null) return shutdown;
            state = SessionState.Stopping;
            var cancellation = preparationCancellation;
            clients.Stop();
            lifecycle.RequestStop();
            // CancelAsync marks the token immediately; registered callbacks run off-thread.
            Task cancellationFinished = cancellation is null ? Task.CompletedTask : cancellation.CancelAsync();
            shutdown = Task.Run(() => StopCoreAsync(cancellationFinished));
        }
        Notify();
        return shutdown;
    }
    private async Task<SessionShutdown> StopCoreAsync(Task cancellationFinished)
    {
        bool cancellationCompleted = await PublisherCoordinator.CompletesWithinAsync(cancellationFinished, timeout).ConfigureAwait(false);
        if (cancellationCompleted)
        {
            try { await cancellationFinished.ConfigureAwait(false); }
            catch { lock (gate) preparationUncertain = true; }
        }
        else { lock (gate) preparationUncertain = true; }
        bool preparationCompleted = preparation is null || await PublisherCoordinator.CompletesWithinAsync(preparation, timeout).ConfigureAwait(false);
        if (!preparationCompleted) { lock (gate) preparationUncertain = true; }
        bool detached = await PublisherCoordinator.DetachAsync(platform.DetachClientHandler, timeout).ConfigureAwait(false);
        bool cleaned = await clients.WaitForCleanupAsync(timeout).ConfigureAwait(false);
        ShutdownOutcome outcome = await lifecycle.StopAsync(() => { platform.Stop(); return Task.CompletedTask; }, timeout, !detached || !cleaned).ConfigureAwait(false);
        bool publisherDetached = await PublisherCoordinator.DetachAsync(platform.DetachPublisherHandler, timeout).ConfigureAwait(false);
        if (!publisherDetached) outcome = ShutdownOutcome.RecoveryRequired;
        bool restore;
        Task? restoration = null;
        Task? restorationCancellation = null;
        lock (gate) restore = upstreamOwned && preparationCompleted && !preparationUncertain && detached && cleaned && publisherDetached && (outcome == ShutdownOutcome.NotStarted || lifecycle.StopConfirmed);
        if (restore)
        {
            lock (gate) networkStatus = upstream!.ManualReconnection ? "Checking upstream Wi-Fi" : "Restoring upstream Wi-Fi";
            Notify();
            var restoreDeadline = new CancellationTokenSource(timeout);
            try
            {
                CancellationToken restoreToken = restoreDeadline.Token;
                Task<UpstreamRestoration> operation = Task.Run(() => upstream!.RestoreAsync(restoreToken));
                restoration = operation;
                var result = await operation.WaitAsync(timeout).ConfigureAwait(false);
                lock (gate) networkStatus = result switch
                {
                    UpstreamRestoration.Restored => "Upstream Wi-Fi restored",
                    UpstreamRestoration.UserChangedNetwork => "A network or profile change was left unchanged",
                    UpstreamRestoration.ManualReconnectionRequired => "Upstream Wi-Fi disconnected; reconnect manually",
                    _ => "Upstream restoration failed; reconnect manually"
                };
                if (result == UpstreamRestoration.Failed) outcome = ShutdownOutcome.RecoveryRequired;
            }
            catch
            {
                restorationCancellation = restoreDeadline.CancelAsync();
                lock (gate) networkStatus = "Upstream restoration uncertain; reconnect manually";
                outcome = ShutdownOutcome.RecoveryRequired;
            }
            finally
            {
                if ((restoration is null || restoration.IsCompleted) && (restorationCancellation is null || restorationCancellation.IsCompleted)) restoreDeadline.Dispose();
                else _ = DisposeAfterAsync(restoreDeadline, restoration, restorationCancellation);
            }
        }
        lock (gate) if (preparationUncertain || (upstreamOwned && !restore)) outcome = ShutdownOutcome.RecoveryRequired;
        bool deferredCleanup = false;
        if (upstream is not null)
        {
            Task? pendingTransition;
            lock (gate) pendingTransition = transition;
            if (!cancellationCompleted || !preparationCompleted || (pendingTransition is not null && !pendingTransition.IsCompleted) || (restoration is not null && !restoration.IsCompleted) || (restorationCancellation is not null && !restorationCancellation.IsCompleted))
            {
                outcome = ShutdownOutcome.RecoveryRequired;
                deferredCleanup = true;
                _ = CloseAfterAsync(upstream, preparation, restoration, cancellationFinished, restorationCancellation);
            }
            else
            {
                Task close = Task.Run(upstream.CloseAsync);
                if (!await PublisherCoordinator.CompletesWithinAsync(close, timeout).ConfigureAwait(false))
                {
                    outcome = ShutdownOutcome.RecoveryRequired;
                    _ = ObserveAsync(close);
                }
                else
                {
                    try { await close.ConfigureAwait(false); }
                    catch { outcome = ShutdownOutcome.RecoveryRequired; }
                }
            }
        }
        lock (gate)
        {
            password = null;
            endpoints = Array.Empty<string>();
            remoteEndpoints = Array.Empty<string>();
            activeClient = null;
            state = outcome == ShutdownOutcome.RecoveryRequired ? SessionState.RecoveryRequired : SessionState.Normal;
        }
        if (!deferredCleanup && cancellationCompleted && preparationCompleted && (transition is null || transition.IsCompleted)) preparationCancellation?.Dispose();
        Notify();
        return (SessionShutdown)outcome;
    }
    private static async Task ObserveAsync(Task task) { try { await task.ConfigureAwait(false); } catch { } }
    private static async Task DisposeAfterAsync(CancellationTokenSource source, Task? operation, Task? cancellation)
    {
        if (operation is not null) await ObserveAsync(operation).ConfigureAwait(false);
        if (cancellation is not null) await ObserveAsync(cancellation).ConfigureAwait(false);
        source.Dispose();
    }
    private async Task CloseAfterAsync(IUpstreamControl control, Task? pendingPreparation, Task? pendingRestoration, Task cancellationFinished, Task? restorationCancellation)
    {
        if (pendingPreparation is not null) await ObserveAsync(pendingPreparation).ConfigureAwait(false);
        Task? pendingTransition;
        lock (gate) pendingTransition = transition;
        if (pendingTransition is not null) await ObserveAsync(pendingTransition).ConfigureAwait(false);
        if (pendingRestoration is not null) await ObserveAsync(pendingRestoration).ConfigureAwait(false);
        if (restorationCancellation is not null) await ObserveAsync(restorationCancellation).ConfigureAwait(false);
        await ObserveAsync(cancellationFinished).ConfigureAwait(false);
        preparationCancellation?.Dispose();
        try { await control.CloseAsync().ConfigureAwait(false); } catch { }
    }
    private void OnPublisherChanged(PublisherStatus status, string error)
    {
        lock (gate)
        {
            if (state is SessionState.Normal or SessionState.RecoveryRequired) return;
            publisherStatus = status;
            publisherError = error;
            if (status == PublisherStatus.Started && state == SessionState.Starting) state = SessionState.WaitingForClient;
            else if (status is PublisherStatus.Aborted or PublisherStatus.Stopped) state = SessionState.Stopping;
        }
        if (status == PublisherStatus.Started) lifecycle.Notice(PublisherNotice.Started);
        if (status == PublisherStatus.Stopped) { clients.Stop(); lifecycle.Notice(PublisherNotice.Stopped); }
        if (status == PublisherStatus.Aborted) { clients.Stop(); lifecycle.Notice(PublisherNotice.Aborted); }
        Notify();
    }
    private void OnClientRequested(Func<Task<SessionClient?>> open, Action reject)
    {
        SessionClient? opened = null;
        if (!clients.TryBegin(async () =>
        {
            opened = await open().ConfigureAwait(false);
            return opened?.Resource;
        }, out _, resource => OnClientAccepted(opened!, resource))) reject();
    }

    private void OnClientAccepted(SessionClient client, IDisposable resource)
    {
        lock (gate)
        {
            if (state is not (SessionState.Starting or SessionState.WaitingForClient or SessionState.ClientConnected)) return;
            activeClient = resource;
            endpoints = client.LocalEndpoints.ToArray();
            remoteEndpoints = client.RemoteEndpoints?.ToArray() ?? Array.Empty<string>();
            state = SessionState.ClientConnected;
        }
        if (resource is IClientConnection connection)
        {
            try
            {
                connection.Disconnected += () => OnClientDisconnected(resource);
                if (!connection.IsConnected) OnClientDisconnected(resource);
            }
            catch
            {
                OnClientDisconnected(resource);
                throw;
            }
        }
        Notify();
    }

    private void OnClientDisconnected(IDisposable resource)
    {
        bool changed = false;
        lock (gate)
        {
            if (ReferenceEquals(activeClient, resource))
            {
                activeClient = null;
                endpoints = Array.Empty<string>();
                remoteEndpoints = Array.Empty<string>();
                if (state == SessionState.ClientConnected) state = publisherStatus == PublisherStatus.Started ? SessionState.WaitingForClient : SessionState.Starting;
                changed = true;
            }
        }
        clients.ReleaseActive(resource);
        if (changed) Notify();
    }
}

public sealed class SimulatedSessionPlatform : ISessionPlatform
{
    public event Action<PublisherStatus, string>? PublisherChanged;
    public event Action<Func<Task<SessionClient?>>, Action>? ClientRequested { add { } remove { } }
    public void Start(string ssid, string password) => PublisherChanged?.Invoke(PublisherStatus.Started, "Success");
    public void Stop() => PublisherChanged?.Invoke(PublisherStatus.Stopped, "Success");
    public void DetachClientHandler() { }
    public void DetachPublisherHandler() => PublisherChanged = null;
}
