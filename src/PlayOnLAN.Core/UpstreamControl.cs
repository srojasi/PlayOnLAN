namespace PlayOnLAN.Core;

public enum UpstreamPreparation { AlreadyOffline, Disconnected, Failed, Uncertain }
public enum UpstreamRestoration { Restored, UserChangedNetwork, Failed, ManualReconnectionRequired }

// An observational handle could not be closed; no network state is implied.
public sealed class UpstreamCleanupException : Exception
{
    public UpstreamCleanupException() : base("WLAN observation cleanup could not be confirmed.") { }
}

// Implementations own a single verified association and must never infer ownership
// from an accepted native call. Failed means no transition was initiated; Uncertain
// means one may still be in flight and must be treated as requiring manual recovery.
public interface IUpstreamControl
{
    bool ManualReconnection => false;
    Task<UpstreamPreparation> DisconnectAsync(CancellationToken cancellationToken);
    Task<UpstreamRestoration> RestoreAsync(CancellationToken cancellationToken);
    Task CloseAsync() => Task.CompletedTask;
}

public enum WlanEventKind { Other, ConnectionStarted, ConnectionCompleted, ConnectionAttemptFailed, ConnectionFailed, Disconnected, InterfaceRemoved, ProfileChanged }
public sealed record WlanSnapshot(Guid InterfaceId, UpstreamAvailability Availability, string? Profile);

// The native transport is replaceable so the real transition logic is exercised in simulation.
public interface IWlanTransitionTransport
{
    // Profile is provided only for notifications that can confirm a transition.
    event Action<Guid, WlanEventKind, string?>? Changed;
    WlanSnapshot? Capture();
    // A selected destination is meaningful only while it remains a saved profile
    // on the explicitly selected physical interface. Never inspect its XML.
    bool HasProfile(Guid interfaceId, string profile) => false;
    bool Disconnect(Guid interfaceId);
    bool Connect(Guid interfaceId, string profile);
    Task CloseAsync();
}

// Simulation never opens a WLAN handle or changes network state.
public sealed class SimulatedUpstreamControl : IUpstreamControl
{
    public Task<UpstreamPreparation> DisconnectAsync(CancellationToken cancellationToken) => Task.FromResult(UpstreamPreparation.AlreadyOffline);
    public Task<UpstreamRestoration> RestoreAsync(CancellationToken cancellationToken) => Task.FromResult(UpstreamRestoration.Failed);
}

// Creating a native control can itself block. The session engine owns the
// enclosing operation and waits for late creation before closing its handle.
public sealed class DeferredUpstreamControl : IUpstreamControl
{
    private readonly Lazy<Task<IUpstreamControl>> creation;
    public bool ManualReconnection { get; }
    public DeferredUpstreamControl(Func<IUpstreamControl> factory, bool manualReconnection = false)
    {
        ManualReconnection = manualReconnection;
        creation = new Lazy<Task<IUpstreamControl>>(() => Task.Run(factory), LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public async Task<UpstreamPreparation> DisconnectAsync(CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested) return UpstreamPreparation.Failed;
        var control = await creation.Value.ConfigureAwait(false);
        if (cancellationToken.IsCancellationRequested) return UpstreamPreparation.Failed;
        return await control.DisconnectAsync(cancellationToken).ConfigureAwait(false);
    }
    public async Task<UpstreamRestoration> RestoreAsync(CancellationToken cancellationToken)
    {
        if (!creation.IsValueCreated) return UpstreamRestoration.Failed;
        var control = await creation.Value.ConfigureAwait(false);
        return await control.RestoreAsync(cancellationToken).ConfigureAwait(false);
    }
    public async Task CloseAsync()
    {
        if (!creation.IsValueCreated) return;
        IUpstreamControl control;
        try { control = await creation.Value.ConfigureAwait(false); }
        catch { return; } // No control was returned; construction owns its cleanup.
        await control.CloseAsync().ConfigureAwait(false);
    }
}
