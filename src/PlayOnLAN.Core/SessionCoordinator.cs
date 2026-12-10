using PlayOnLAN.Poc;

namespace PlayOnLAN.Core;

public enum SessionState { Normal, Starting, WaitingForClient, ClientConnected, Stopping, RecoveryRequired }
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

    private void Notify() { try { Changed?.Invoke(); } catch { /* Frontends cannot interrupt cleanup. */ } }
    public void Start(bool testPassword = false) => Start("PlayOnLAN", Credentials.Generate(testPassword));

    public void Start(string networkName, string networkPassword)
    {
        string? error = NetworkSettings.Validate(networkName, networkPassword);
        if (error is not null) throw new ArgumentException(error);
        lock (gate)
        {
            if (used) throw new InvalidOperationException("A session engine can only be started once.");
            used = true;
            ssid = networkName;
            password = networkPassword;
            state = SessionState.Starting;
            platform.PublisherChanged += OnPublisherChanged;
            platform.ClientRequested += OnClientRequested;
            if (!lifecycle.TryStart(() => { platform.Start(networkName, networkPassword); return Task.CompletedTask; }))
                throw new InvalidOperationException("Session cannot start.");
        }
        Notify();
        _ = StopOnRequestAsync();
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
            clients.Stop();
            lifecycle.RequestStop();
            shutdown = Task.Run(StopCoreAsync);
        }
        Notify();
        return shutdown;
    }
    private async Task<SessionShutdown> StopCoreAsync()
    {
        bool detached = await PublisherCoordinator.DetachAsync(platform.DetachClientHandler, timeout).ConfigureAwait(false);
        bool cleaned = await clients.WaitForCleanupAsync(timeout).ConfigureAwait(false);
        ShutdownOutcome outcome = await lifecycle.StopAsync(() => { platform.Stop(); return Task.CompletedTask; }, timeout, !detached || !cleaned).ConfigureAwait(false);
        if (!await PublisherCoordinator.DetachAsync(platform.DetachPublisherHandler, timeout).ConfigureAwait(false)) outcome = ShutdownOutcome.RecoveryRequired;
        lock (gate)
        {
            password = null;
            endpoints = Array.Empty<string>();
            remoteEndpoints = Array.Empty<string>();
            activeClient = null;
            state = outcome == ShutdownOutcome.RecoveryRequired ? SessionState.RecoveryRequired : SessionState.Normal;
        }
        Notify();
        return (SessionShutdown)outcome;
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
