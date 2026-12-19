namespace PlayOnLAN.Core;

// A single owned transition. The transport reports native notifications, while
// every successful transition also requires a fresh state observation.
public sealed class VerifiedUpstreamControl : IUpstreamControl
{
    private readonly IWlanTransitionTransport transport;
    private readonly TimeSpan deadline;
    private readonly object gate = new();
    private TaskCompletionSource changed = NewSignal();
    private long version, starts, completions, failures, disconnects, removals, profileChanges, unmatchedTransitions;
    private long lastStartVersion, lastCompletionVersion;
    private Guid tracked;
    private string? originalProfile;
    private readonly Guid selectedInterface;
    private readonly string? selectedDestination;
    private readonly bool manualReconnection;
    public bool ManualReconnection => manualReconnection;
    private bool waitingForOwnedDisconnect;
    private long ownedStarts, ownedCompletions, ownedRemovals, ownedProfileChanges, ownedUnmatchedTransitions;
    private bool owned;

    private readonly record struct Marks(long Version, long Starts, long Completions, long Failures, long Disconnects, long Removals, long ProfileChanges, long UnmatchedTransitions, long LastStartVersion, long LastCompletionVersion, Task Signal);
    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    public VerifiedUpstreamControl(IWlanTransitionTransport transport, TimeSpan? deadline = null, Guid selectedInterface = default, string? selectedDestination = null, bool manualReconnection = false)
    {
        if (manualReconnection && (selectedInterface != Guid.Empty || selectedDestination is not null)) throw new ArgumentException("Manual reconnection cannot specify a destination or adapter.");
        this.transport = transport;
        this.deadline = deadline ?? TimeSpan.FromSeconds(8);
        this.selectedInterface = selectedInterface;
        this.selectedDestination = selectedDestination;
        this.manualReconnection = manualReconnection;
        transport.Changed += OnChanged;
    }
    private void OnChanged(Guid id, WlanEventKind kind, string? profile)
    {
        lock (gate)
        {
            version++;
            if (id == tracked)
            {
                if (kind == WlanEventKind.ConnectionStarted) { starts++; lastStartVersion = version; }
                if (kind is WlanEventKind.ConnectionCompleted or WlanEventKind.Disconnected)
                {
                    if ((selectedDestination is not null || manualReconnection) && kind == WlanEventKind.Disconnected && waitingForOwnedDisconnect && !string.IsNullOrEmpty(profile))
                    {
                        waitingForOwnedDisconnect = false;
                        disconnects++;
                    }
                    else if (originalProfile is null || !string.Equals(profile, originalProfile, StringComparison.Ordinal)) unmatchedTransitions++;
                    else if (kind == WlanEventKind.ConnectionCompleted) { completions++; lastCompletionVersion = version; }
                    else disconnects++;
                }
                if (kind == WlanEventKind.ConnectionFailed) failures++;
                if (kind == WlanEventKind.InterfaceRemoved) removals++;
            }
            if (kind == WlanEventKind.ProfileChanged && (id == tracked || id == Guid.Empty)) profileChanges++;
            var signal = changed;
            changed = NewSignal();
            signal.TrySetResult();
        }
    }
    private Marks ReadMarks() { lock (gate) return new(version, starts, completions, failures, disconnects, removals, profileChanges, unmatchedTransitions, lastStartVersion, lastCompletionVersion, changed.Task); }

    public async Task<UpstreamPreparation> DisconnectAsync(CancellationToken cancellationToken)
    {
        bool requested = false;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var before = ReadMarks();
            var snapshot = transport.Capture();
            if (snapshot is null || snapshot.Availability == UpstreamAvailability.Unavailable) return UpstreamPreparation.Failed;
            lock (gate) tracked = snapshot.InterfaceId;
            var verify = transport.Capture();
            var marks = ReadMarks();
            if (before.Version != marks.Version || verify != snapshot) return UpstreamPreparation.Failed;
            if (selectedDestination is not null && snapshot.InterfaceId != selectedInterface) return UpstreamPreparation.Failed;
            if (snapshot.Availability == UpstreamAvailability.Offline) return UpstreamPreparation.AlreadyOffline;
            if (snapshot.InterfaceId == Guid.Empty) return UpstreamPreparation.Failed;
            if (selectedDestination is not null)
            {
                if (selectedInterface == Guid.Empty || snapshot.InterfaceId != selectedInterface || selectedDestination.Length == 0 || !transport.HasProfile(selectedInterface, selectedDestination)) return UpstreamPreparation.Failed;
                var final = transport.Capture();
                var finalMarks = ReadMarks();
                if (final != snapshot || finalMarks.Version != marks.Version) return UpstreamPreparation.Failed;
            }
            else if (!manualReconnection && string.IsNullOrEmpty(snapshot.Profile)) return UpstreamPreparation.Failed;
            cancellationToken.ThrowIfCancellationRequested();
            lock (gate)
            {
                if (version != marks.Version) return UpstreamPreparation.Failed;
                originalProfile = selectedDestination ?? snapshot.Profile;
                waitingForOwnedDisconnect = selectedDestination is not null || manualReconnection;
            }
            requested = true;
            if (!transport.Disconnect(snapshot.InterfaceId))
            {
                // A rejected call does not establish that the association is still
                // unchanged. Verify it before allowing a normal-mode result.
                var rejected = ReadMarks();
                var current = transport.Capture();
                var verified = ReadMarks();
                return rejected.Version == marks.Version && verified.Version == rejected.Version && current == snapshot
                    ? UpstreamPreparation.Failed : UpstreamPreparation.Uncertain;
            }
            // Once Windows accepts a disconnect it cannot be cancelled. Continue
            // observing it after Stop so the engine can restore an owned change.
            using var timer = new CancellationTokenSource(deadline);
            while (true)
            {
                timer.Token.ThrowIfCancellationRequested();
                var current = ReadMarks();
                var observed = transport.Capture();
                var after = ReadMarks();
                if (current.Version != after.Version) continue;
                if (observed is null || observed.InterfaceId != tracked || after.Removals != marks.Removals || after.Starts != marks.Starts || after.ProfileChanges != marks.ProfileChanges || after.UnmatchedTransitions != marks.UnmatchedTransitions) return UpstreamPreparation.Uncertain;
                if (observed.Availability == UpstreamAvailability.Offline && after.Disconnects > marks.Disconnects)
                {
                    ownedStarts = after.Starts;
                    ownedCompletions = after.Completions;
                    ownedRemovals = after.Removals;
                    ownedProfileChanges = after.ProfileChanges;
                    ownedUnmatchedTransitions = after.UnmatchedTransitions;
                    owned = true;
                    return UpstreamPreparation.Disconnected;
                }
                // Windows can report a transitional interface state before its
                // disconnection notification. Wait for the event or deadline.
                await current.Signal.WaitAsync(timer.Token).ConfigureAwait(false);
            }
        }
        catch (UpstreamCleanupException) { return UpstreamPreparation.Uncertain; }
        catch (OperationCanceledException) { return requested ? UpstreamPreparation.Uncertain : UpstreamPreparation.Failed; }
        catch { return requested ? UpstreamPreparation.Uncertain : UpstreamPreparation.Failed; }
    }

    public async Task<UpstreamRestoration> RestoreAsync(CancellationToken cancellationToken)
    {
        if (!owned || (!manualReconnection && originalProfile is null)) return UpstreamRestoration.Failed;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var before = ReadMarks();
            var snapshot = transport.Capture();
            var after = ReadMarks();
            if (before.Version != after.Version || snapshot is null || snapshot.InterfaceId != tracked || after.Removals != ownedRemovals) return UpstreamRestoration.Failed;
            if (after.UnmatchedTransitions != ownedUnmatchedTransitions) return UpstreamRestoration.UserChangedNetwork;
            if (after.ProfileChanges != ownedProfileChanges) return UpstreamRestoration.UserChangedNetwork;
            if (manualReconnection)
            {
                if (after.Starts != ownedStarts || snapshot.Availability == UpstreamAvailability.Connected) return UpstreamRestoration.UserChangedNetwork;
                return snapshot.Availability == UpstreamAvailability.Offline ? UpstreamRestoration.ManualReconnectionRequired : UpstreamRestoration.Failed;
            }
            if (after.Starts != ownedStarts)
            {
                if (selectedDestination is not null) return UpstreamRestoration.UserChangedNetwork;
                bool originalConnected = snapshot.Availability == UpstreamAvailability.Connected && string.Equals(snapshot.Profile, originalProfile, StringComparison.Ordinal);
                bool startsCompleted = after.Completions - ownedCompletions >= after.Starts - ownedStarts && after.LastCompletionVersion > after.LastStartVersion;
                return originalConnected && startsCompleted ? UpstreamRestoration.Restored : UpstreamRestoration.UserChangedNetwork;
            }
            if (snapshot.Availability == UpstreamAvailability.Connected)
                return selectedDestination is null && string.Equals(snapshot.Profile, originalProfile, StringComparison.Ordinal) ? UpstreamRestoration.Restored : UpstreamRestoration.UserChangedNetwork;
            if (snapshot.Availability != UpstreamAvailability.Offline) return UpstreamRestoration.Failed;
            if (selectedDestination is not null)
            {
                if (!transport.HasProfile(tracked, selectedDestination)) return UpstreamRestoration.Failed;
                var verify = transport.Capture();
                var verified = ReadMarks();
                if (verify != snapshot || verified.Version != after.Version) return UpstreamRestoration.UserChangedNetwork;
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (!transport.Connect(tracked, originalProfile!)) return UpstreamRestoration.Failed;
            using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timer.CancelAfter(deadline);
            while (true)
            {
                timer.Token.ThrowIfCancellationRequested();
                var current = ReadMarks();
                var observed = transport.Capture();
                var next = ReadMarks();
                if (current.Version != next.Version) continue;
                if (observed is null || observed.InterfaceId != tracked || next.Removals != ownedRemovals || next.ProfileChanges != ownedProfileChanges || next.UnmatchedTransitions != ownedUnmatchedTransitions) return UpstreamRestoration.Failed;
                // A different connection after our request does not prove Windows
                // has finished that request. Do not report confirmed restoration.
                if (selectedDestination is null && observed.Availability == UpstreamAvailability.Connected && !string.Equals(observed.Profile, originalProfile, StringComparison.Ordinal)) return UpstreamRestoration.Failed;
                if (next.Failures > after.Failures) return UpstreamRestoration.Failed;
                bool completedAfterLastStart = next.Completions > after.Completions && next.LastCompletionVersion > next.LastStartVersion && next.Completions - after.Completions >= next.Starts - after.Starts;
                if (observed.Availability == UpstreamAvailability.Connected && completedAfterLastStart) return UpstreamRestoration.Restored;
                await current.Signal.WaitAsync(timer.Token).ConfigureAwait(false);
            }
        }
        catch { return UpstreamRestoration.Failed; }
    }

    public async Task CloseAsync()
    {
        transport.Changed -= OnChanged;
        await transport.CloseAsync().ConfigureAwait(false);
    }
}
