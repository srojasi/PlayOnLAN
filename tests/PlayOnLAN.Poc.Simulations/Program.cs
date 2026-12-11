using PlayOnLAN.Poc;

int passed = 0;
int failed = 0;
await Run("manual reconnection disconnects one observed adapter and never connects", async () =>
{
    var native = new FakeWlanTransport();
    Guid id = native.Snapshot!.InterfaceId;
    native.Snapshot = native.Snapshot with { Profile = null };
    native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected, profile: "synthetic current"); };
    var platform = new TestPlatform();
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
    await engine.StartDedicatedAsync("Test", "12345678", new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1), manualReconnection: true));
    await platform.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Check(await engine.StopAsync() == PlayOnLAN.Core.SessionShutdown.Confirmed);
    Check(native.DisconnectCalls == 1 && native.DisconnectedInterface == id && native.ConnectCalls == 0 && native.Closed);
    Check(engine.NetworkStatus == "Upstream Wi-Fi disconnected; reconnect manually");
});
await Run("manual reconnection does nothing when already offline", async () =>
{
    var native = new FakeWlanTransport();
    native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline, Profile = null };
    var platform = new TestPlatform();
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
    await engine.StartDedicatedAsync("Test", "12345678", new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1), manualReconnection: true));
    await platform.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Check(await engine.StopAsync() == PlayOnLAN.Core.SessionShutdown.Confirmed);
    Check(native.DisconnectCalls == 0 && native.ConnectCalls == 0 && native.Closed);
    Check(engine.NetworkStatus == "Already offline");
});
await Run("manual reconnection fails safely if disconnect is denied", async () =>
{
    var native = new FakeWlanTransport { RejectDisconnect = true }; native.Snapshot = native.Snapshot! with { Profile = null };
    var platform = new TestPlatform();
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
    await engine.StartDedicatedAsync("Test", "12345678", new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1), manualReconnection: true));
    await WaitUntil(() => engine.State == PlayOnLAN.Core.SessionState.Normal);
    Check(native.DisconnectCalls == 1 && native.ConnectCalls == 0 && !platform.Started.Task.IsCompleted && native.Closed);
});
await Run("manual reconnection cleans up an active client over repeated sessions", async () =>
{
    for (int i = 0; i < 2; i++)
    {
        var native = new FakeWlanTransport(); native.Snapshot = native.Snapshot! with { Profile = null };
        native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected, profile: "synthetic current"); };
        var platform = new TestPlatform(); var client = new Resource();
        var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
        await engine.StartDedicatedAsync("Test", "12345678", new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1), manualReconnection: true));
        await platform.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        platform.Connect(() => Task.FromResult<PlayOnLAN.Core.SessionClient?>(new(client, new[] { "192.0.2.1" })));
        await WaitUntil(() => engine.State == PlayOnLAN.Core.SessionState.ClientConnected);
        Check(await engine.StopAsync() == PlayOnLAN.Core.SessionShutdown.Confirmed && client.Disposals == 1 && platform.Stops == 1 && native.ConnectCalls == 0);
    }
});
await Run("manual reconnection rejects ambiguous or missing physical interfaces", async () =>
{
    var first = PlayOnLAN.Core.UpstreamInterpretation.FromInterfaceState(Guid.NewGuid(), 1);
    var second = PlayOnLAN.Core.UpstreamInterpretation.FromInterfaceState(Guid.NewGuid(), 4);
    foreach (var snapshot in new PlayOnLAN.Core.WlanSnapshot?[] { null, PlayOnLAN.Core.UpstreamInterpretation.SelectPhysical(new[] { first, second }), first with { InterfaceId = Guid.Empty }, first with { Availability = PlayOnLAN.Core.UpstreamAvailability.Unavailable } })
    {
        var native = new FakeWlanTransport { Snapshot = snapshot };
        var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1), manualReconnection: true);
        Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Failed);
        Check(native.DisconnectCalls == 0 && native.ConnectCalls == 0);
        await control.CloseAsync();
    }
});
await Run("manual reconnection requires a confirmed owned disconnect", async () =>
{
    var native = new FakeWlanTransport(); native.Snapshot = native.Snapshot! with { Profile = null };
    native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected, profile: null); };
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromMilliseconds(80), manualReconnection: true);
    Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Uncertain);
    Check(await control.RestoreAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamRestoration.Failed && native.ConnectCalls == 0);
    await control.CloseAsync();
});
await Run("manual reconnection leaves intervening user changes untouched", async () =>
{
    var native = new FakeWlanTransport(); native.Snapshot = native.Snapshot! with { Profile = null };
    native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected, profile: "synthetic current"); };
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1), manualReconnection: true);
    Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Disconnected);
    native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionStarted);
    native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Connected };
    native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionCompleted, profile: "other");
    Check(await control.RestoreAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamRestoration.UserChangedNetwork && native.ConnectCalls == 0);
    await control.CloseAsync();
});
await Run("manual reconnection reports missing adapter without connecting elsewhere", async () =>
{
    var native = new FakeWlanTransport(); native.Snapshot = native.Snapshot! with { Profile = null };
    native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected, profile: "synthetic current"); };
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1), manualReconnection: true);
    Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Disconnected);
    native.Emit(PlayOnLAN.Core.WlanEventKind.InterfaceRemoved);
    native.Snapshot = null;
    Check(await control.RestoreAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamRestoration.Failed && native.ConnectCalls == 0);
    await control.CloseAsync();
});
await Run("manual reconnection after cancelled startup never reconnects", async () =>
{
    var native = new FakeWlanTransport(); native.Snapshot = native.Snapshot! with { Profile = null };
    var platform = new TestPlatform();
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(2));
    Task preparing = engine.StartDedicatedAsync("Test", "12345678", new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1), manualReconnection: true));
    await WaitUntil(() => native.DisconnectCalls == 1);
    Task<PlayOnLAN.Core.SessionShutdown> stopping = engine.StopAsync();
    native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline };
    native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected, profile: "synthetic current");
    await preparing;
    Check(await stopping == PlayOnLAN.Core.SessionShutdown.NotStarted);
    Check(!platform.Started.Task.IsCompleted && native.ConnectCalls == 0 && native.Closed);
    Check(engine.NetworkStatus == "Upstream Wi-Fi disconnected; reconnect manually");
});
await Run("manual reconnection after AP startup failure requires no automatic connect", async () =>
{
    var native = new FakeWlanTransport(); native.Snapshot = native.Snapshot! with { Profile = null };
    native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected, profile: "synthetic current"); };
    var engine = new PlayOnLAN.Core.SessionEngine(new TestPlatform { FailStart = true }, TimeSpan.FromSeconds(1));
    await engine.StartDedicatedAsync("Test", "12345678", new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1), manualReconnection: true));
    await WaitUntil(() => engine.State == PlayOnLAN.Core.SessionState.RecoveryRequired);
    Check(native.DisconnectCalls == 1 && native.ConnectCalls == 0 && native.Closed);
    Check(engine.NetworkStatus == "Upstream Wi-Fi disconnected; reconnect manually");
});
await Run("explicit adapter selection is exact and rejects ambiguous identities", () =>
{
    var first = PlayOnLAN.Core.UpstreamInterpretation.FromInterfaceState(Guid.NewGuid(), 1);
    var second = PlayOnLAN.Core.UpstreamInterpretation.FromInterfaceState(Guid.NewGuid(), 4);
    Check(PlayOnLAN.Core.UpstreamInterpretation.SelectPhysical(new[] { first, second }, second.InterfaceId) == second);
    Check(PlayOnLAN.Core.UpstreamInterpretation.SelectPhysical(new[] { first, second }, Guid.NewGuid()) is null);
    Check(PlayOnLAN.Core.UpstreamInterpretation.SelectPhysical(new[] { first, first }, first.InterfaceId) is null);
    Check(PlayOnLAN.Core.UpstreamInterpretation.SelectPhysical(new[] { first }, Guid.Empty) is null);
    return Task.CompletedTask;
});
await Run("selected destination restores without inferring the current profile", async () =>
{
    var native = new FakeWlanTransport();
    Guid id = native.Snapshot!.InterfaceId;
    native.Snapshot = native.Snapshot with { Profile = null };
    native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected, profile: "different current profile"); };
    native.AfterConnect = () => { native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionStarted); native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Connected }; native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionCompleted, profile: "chosen destination"); };
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1), id, "chosen destination");
    Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Disconnected);
    Check(await control.RestoreAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamRestoration.Restored);
    Check(native.DisconnectedInterface == id && native.ConnectedInterface == id && native.ConnectedProfile == "chosen destination");
    await control.CloseAsync();
});
await Run("selected destination must exist on the selected adapter before disconnection", async () =>
{
    foreach (bool wrongAdapter in new[] { false, true })
    {
        var native = new FakeWlanTransport { ProfileAvailable = wrongAdapter };
        Guid selected = wrongAdapter ? Guid.NewGuid() : native.Snapshot!.InterfaceId;
        native.Snapshot = native.Snapshot! with { Profile = null };
        var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1), selected, "chosen");
        Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Failed);
        Check(native.DisconnectCalls == 0);
        await control.CloseAsync();
    }
});
await Run("selected destination never overrides an intervening connection", async () =>
{
    var native = new FakeWlanTransport(); Guid id = native.Snapshot!.InterfaceId;
    native.Snapshot = native.Snapshot with { Profile = null };
    native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected, profile: "current"); };
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1), id, "chosen");
    Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Disconnected);
    native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionStarted);
    native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Connected };
    native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionCompleted, profile: "other");
    Check(await control.RestoreAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamRestoration.UserChangedNetwork);
    Check(native.ConnectCalls == 0);
    await control.CloseAsync();
});
await Run("removed selected profile prevents restoration", async () =>
{
    var native = new FakeWlanTransport(); Guid id = native.Snapshot!.InterfaceId;
    native.Snapshot = native.Snapshot with { Profile = null };
    native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected, profile: "current"); };
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1), id, "chosen");
    Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Disconnected);
    native.ProfileAvailable = false;
    Check(await control.RestoreAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamRestoration.Failed);
    Check(native.ConnectCalls == 0);
    await control.CloseAsync();
});
await Run("selected destination requires a definite disconnect notification", async () =>
{
    var native = new FakeWlanTransport(); Guid id = native.Snapshot!.InterfaceId;
    native.Snapshot = native.Snapshot with { Profile = null };
    native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected, profile: null); };
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromMilliseconds(80), id, "chosen");
    Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Uncertain);
    Check(native.ConnectCalls == 0);
    await control.CloseAsync();
});
await Run("selected destination refuses a different completion", async () =>
{
    var native = new FakeWlanTransport(); Guid id = native.Snapshot!.InterfaceId;
    native.Snapshot = native.Snapshot with { Profile = null };
    native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected, profile: "current"); };
    native.AfterConnect = () => { native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionStarted); native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Connected }; native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionCompleted, profile: "other"); };
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1), id, "chosen");
    Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Disconnected);
    Check(await control.RestoreAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamRestoration.Failed);
    await control.CloseAsync();
});
await Run("selected destination rolls back a failed AP startup", async () =>
{
    var native = new FakeWlanTransport(); Guid id = native.Snapshot!.InterfaceId;
    native.Snapshot = native.Snapshot with { Profile = null };
    native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected, profile: "current"); };
    native.AfterConnect = () => { native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionStarted); native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Connected }; native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionCompleted, profile: "chosen"); };
    var platform = new TestPlatform { FailStart = true };
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
    await engine.StartDedicatedAsync("Test", "12345678", new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1), id, "chosen"));
    await WaitUntil(() => engine.State == PlayOnLAN.Core.SessionState.RecoveryRequired);
    Check(native.DisconnectCalls == 1 && native.ConnectCalls == 1 && native.ConnectedProfile == "chosen");
});
await Run("selected destination respects automatic reconnect and profile change", async () =>
{
    foreach (bool profileChange in new[] { false, true })
    {
        var native = new FakeWlanTransport(); Guid id = native.Snapshot!.InterfaceId;
        native.Snapshot = native.Snapshot with { Profile = null };
        native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected, profile: "current"); };
        var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1), id, "chosen");
        Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Disconnected);
        native.Emit(profileChange ? PlayOnLAN.Core.WlanEventKind.ProfileChanged : PlayOnLAN.Core.WlanEventKind.ConnectionStarted);
        Check(await control.RestoreAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamRestoration.UserChangedNetwork);
        Check(native.ConnectCalls == 0);
        await control.CloseAsync();
    }
});
await Run("selected destination fails safely when inventory is denied or cancelled", async () =>
{
    foreach (bool denied in new[] { false, true })
    {
        var native = new FakeWlanTransport { ProfileDenied = denied }; Guid id = native.Snapshot!.InterfaceId;
        native.Snapshot = native.Snapshot with { Profile = null };
        var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1), id, "chosen");
        using var cancellation = new CancellationTokenSource();
        if (!denied) cancellation.Cancel();
        Check(await control.DisconnectAsync(cancellation.Token) == PlayOnLAN.Core.UpstreamPreparation.Failed);
        Check(native.DisconnectCalls == 0 && native.ConnectCalls == 0);
        await control.CloseAsync();
    }
});
await Run("selected destination rolls back cancellation after an accepted disconnect", async () =>
{
    var native = new FakeWlanTransport(); Guid id = native.Snapshot!.InterfaceId;
    native.Snapshot = native.Snapshot with { Profile = null };
    native.AfterConnect = () => { native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionStarted); native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Connected }; native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionCompleted, profile: "chosen"); };
    var platform = new TestPlatform();
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(2));
    Task preparing = engine.StartDedicatedAsync("Test", "12345678", new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1), id, "chosen"));
    await WaitUntil(() => native.DisconnectCalls == 1);
    Task<PlayOnLAN.Core.SessionShutdown> stop = engine.StopAsync();
    native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline };
    native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected, profile: "current");
    await preparing;
    Check(await stop == PlayOnLAN.Core.SessionShutdown.NotStarted);
    Check(!platform.Started.Task.IsCompleted && native.ConnectCalls == 1 && native.ConnectedProfile == "chosen" && native.Closed);
});
await Run("denied optional SSID observations remain unavailable", () =>
{
    Check(PlayOnLAN.Core.UpstreamInterpretation.ReadOptionalSsid(() => throw new UnauthorizedAccessException()) is null);
    Check(PlayOnLAN.Core.UpstreamInterpretation.ReadOptionalSsid(() => throw new System.Runtime.InteropServices.COMException("", unchecked((int)0x80070005))) is null);
    Check(PlayOnLAN.Core.UpstreamInterpretation.ReadOptionalSsid(() => "synthetic") == "synthetic");
    return Task.CompletedTask;
});
await Run("SSID display selection requires one connected WLAN on the same adapter", () =>
{
    Guid first = Guid.NewGuid(), second = Guid.NewGuid();
    var wifi = new PlayOnLAN.Core.ConnectionProfileCandidate(first, true, true);
    var other = new PlayOnLAN.Core.ConnectionProfileCandidate(second, true, true);
    var offline = new PlayOnLAN.Core.ConnectionProfileCandidate(first, true, false);
    var wired = new PlayOnLAN.Core.ConnectionProfileCandidate(first, false, true);
    Check(PlayOnLAN.Core.UpstreamInterpretation.SelectConnectedProfile(first, new[] { other, offline, wired, wifi }) == 3);
    Check(PlayOnLAN.Core.UpstreamInterpretation.SelectConnectedProfile(first, new[] { wifi, wifi }) is null);
    Check(PlayOnLAN.Core.UpstreamInterpretation.SelectConnectedProfile(first, new[] { other, offline, wired }) is null);
    Check(PlayOnLAN.Core.UpstreamInterpretation.SelectConnectedProfile(Guid.Empty, new[] { wifi }) is null);
    return Task.CompletedTask;
});
await Run("privacy-safe interface states never invent a restoration profile", async () =>
{
    Guid id = Guid.NewGuid();
    var connected = PlayOnLAN.Core.UpstreamInterpretation.FromInterfaceState(id, 1);
    var offline = PlayOnLAN.Core.UpstreamInterpretation.FromInterfaceState(id, 4);
    var unknown = PlayOnLAN.Core.UpstreamInterpretation.FromInterfaceState(id, 2);
    Check(connected.Availability == PlayOnLAN.Core.UpstreamAvailability.Connected && connected.Profile is null);
    Check(offline.Availability == PlayOnLAN.Core.UpstreamAvailability.Offline && offline.Profile is null);
    Check(unknown.Availability == PlayOnLAN.Core.UpstreamAvailability.Unavailable && unknown.Profile is null);
    var native = new FakeWlanTransport { Snapshot = connected };
    var platform = new TestPlatform();
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
    await engine.StartDedicatedAsync("Test", "12345678", new PlayOnLAN.Core.VerifiedUpstreamControl(native));
    await WaitUntil(() => engine.State == PlayOnLAN.Core.SessionState.Normal);
    Check(native.DisconnectCalls == 0 && native.ConnectCalls == 0 && !platform.Started.Task.IsCompleted);
    Check(engine.NetworkStatus == "Upstream Wi-Fi requires manual preparation");
});
await Run("privacy-safe unavailable and ambiguous WLAN states cannot disconnect", async () =>
{
    var first = PlayOnLAN.Core.UpstreamInterpretation.FromInterfaceState(Guid.NewGuid(), 1);
    var second = PlayOnLAN.Core.UpstreamInterpretation.FromInterfaceState(Guid.NewGuid(), 4);
    Check(PlayOnLAN.Core.UpstreamInterpretation.SelectPhysical(new[] { first, second }) is null);
    Check(PlayOnLAN.Core.UpstreamInterpretation.SelectPhysical(new[] { first, first }) is null);
    foreach (var snapshot in new PlayOnLAN.Core.WlanSnapshot?[] { null, first with { Availability = PlayOnLAN.Core.UpstreamAvailability.Unavailable }, first })
    {
        var native = new FakeWlanTransport { Snapshot = snapshot };
        var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native);
        Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Failed);
        Check(native.DisconnectCalls == 0 && native.ConnectCalls == 0);
        await control.CloseAsync();
    }
});
await Run("disconnect notifications must identify the original profile", async () =>
{
    foreach (string? profile in new string?[] { null, "different" })
    {
        var native = new FakeWlanTransport();
        var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1));
        native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline, Profile = null }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected, profile: profile); };
        Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Uncertain);
        Check(native.ConnectCalls == 0);
        await control.CloseAsync();
    }
});
await Run("restore completion must identify the original profile", async () =>
{
    foreach (string? profile in new string?[] { null, "different" })
    {
        var native = new FakeWlanTransport();
        var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1));
        native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline, Profile = null }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected); };
        native.AfterConnect = () => { native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionStarted); native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Connected, Profile = "original" }; native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionCompleted, profile: profile); };
        Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Disconnected);
        Check(await control.RestoreAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamRestoration.Failed);
        await control.CloseAsync();
    }
});
await Run("terminal WLAN failure is not masked by an earlier completion", async () =>
{
    var native = new FakeWlanTransport();
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1));
    native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline, Profile = null }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected); };
    native.AfterConnect = () =>
    {
        native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionStarted);
        native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Connected, Profile = "original" };
        native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionCompleted);
        native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionFailed);
    };
    Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Disconnected);
    Check(await control.RestoreAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamRestoration.Failed);
    await control.CloseAsync();
});
await Run("intermediate WLAN connection failure can be followed by success", async () =>
{
    var native = new FakeWlanTransport();
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1));
    native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline, Profile = null }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected); };
    native.AfterConnect = () => { native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionStarted); native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionAttemptFailed); };
    Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Disconnected);
    Task<PlayOnLAN.Core.UpstreamRestoration> restoration = control.RestoreAsync(CancellationToken.None);
    Check(!restoration.IsCompleted);
    native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Connected, Profile = "original" };
    native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionCompleted);
    Check(await restoration == PlayOnLAN.Core.UpstreamRestoration.Restored);
    await control.CloseAsync();
});
await Run("terminal WLAN connection failure requires recovery", async () =>
{
    var native = new FakeWlanTransport();
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1));
    native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline, Profile = null }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected); };
    native.AfterConnect = () => { native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionStarted); native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionFailed); };
    Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Disconnected);
    Check(await control.RestoreAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamRestoration.Failed);
    await control.CloseAsync();
});
await Run("host product metadata is treated as a declaration only", () =>
{
    Check(PlayOnLAN.Core.StreamingHostInterpretation.DeclaredProduct(" Apollo ") == PlayOnLAN.Core.HostKind.Apollo);
    Check(PlayOnLAN.Core.StreamingHostInterpretation.DeclaredProduct("SUNSHINE") == PlayOnLAN.Core.HostKind.Sunshine);
    Check(PlayOnLAN.Core.StreamingHostInterpretation.DeclaredProduct("Apollo-compatible") is null);
    Check(PlayOnLAN.Core.StreamingHostInterpretation.DeclaredProduct(null) is null);
    return Task.CompletedTask;
});
await Run("unfinished connection attempt is not reported as restored", async () =>
{
    var native = new FakeWlanTransport();
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1));
    native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline, Profile = null }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected); };
    Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Disconnected);
    native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Connected, Profile = "original" };
    native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionStarted);
    Check(await control.RestoreAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamRestoration.UserChangedNetwork);
    Check(native.ConnectCalls == 0);
    await control.CloseAsync();
});
await Run("older completion does not confirm a later connection attempt", async () =>
{
    var native = new FakeWlanTransport();
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1));
    native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline, Profile = null }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected); };
    Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Disconnected);
    native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Connected, Profile = "original" };
    native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionCompleted);
    native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionStarted);
    Check(await control.RestoreAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamRestoration.UserChangedNetwork && native.ConnectCalls == 0);
    await control.CloseAsync();
});
await Run("later connection attempt prevents premature restore confirmation", async () =>
{
    var native = new FakeWlanTransport();
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromMilliseconds(80));
    native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline, Profile = null }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected); };
    native.AfterConnect = () =>
    {
        native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionStarted);
        native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Connected, Profile = "original" };
        native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionCompleted);
        native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionStarted);
    };
    Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Disconnected);
    Check(await control.RestoreAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamRestoration.Failed);
    await control.CloseAsync();
});
await Run("WLAN observation cleanup failure requires recovery before a disconnect", async () =>
{
    var native = new FakeWlanTransport { CaptureCleanupFailure = true };
    var platform = new TestPlatform();
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
    await engine.StartDedicatedAsync("Test", "12345678", new PlayOnLAN.Core.VerifiedUpstreamControl(native));
    await WaitUntil(() => engine.State == PlayOnLAN.Core.SessionState.RecoveryRequired);
    Check(native.DisconnectCalls == 0 && native.ConnectCalls == 0 && !platform.Started.Task.IsCompleted);
});
await Run("WLAN observation cleanup failure after a disconnect is uncertain", async () =>
{
    var native = new FakeWlanTransport();
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native);
    native.AfterDisconnect = () => { native.CaptureCleanupFailure = true; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected); };
    Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Uncertain);
    await control.CloseAsync();
});
await Run("stop during native control creation waits for safe cleanup", async () =>
{
    using var release = new ManualResetEventSlim();
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var upstream = new LateUpstream();
    var deferred = new PlayOnLAN.Core.DeferredUpstreamControl(() => { entered.TrySetResult(); release.Wait(TimeSpan.FromSeconds(2)); return upstream; });
    var platform = new TestPlatform();
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
    Task preparation = engine.StartDedicatedAsync("Test", "12345678", deferred);
    await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Task<PlayOnLAN.Core.SessionShutdown> stop = engine.StopAsync();
    Check(!stop.IsCompleted);
    release.Set();
    await preparation;
    Check(await stop == PlayOnLAN.Core.SessionShutdown.NotStarted);
    Check(upstream.Closed && upstream.DisconnectCalls == 0 && !platform.Started.Task.IsCompleted);
});
await Run("timed out control creation is closed if it returns late", async () =>
{
    using var release = new ManualResetEventSlim();
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var upstream = new LateUpstream();
    var deferred = new PlayOnLAN.Core.DeferredUpstreamControl(() => { entered.TrySetResult(); release.Wait(TimeSpan.FromSeconds(2)); return upstream; });
    var platform = new TestPlatform();
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromMilliseconds(80));
    Task preparation = engine.StartDedicatedAsync("Test", "12345678", deferred);
    await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
    await preparation;
    await WaitUntil(() => engine.State == PlayOnLAN.Core.SessionState.RecoveryRequired);
    Check(!upstream.Closed && !platform.Started.Task.IsCompleted);
    release.Set();
    await WaitUntil(() => upstream.Closed);
    Check(upstream.DisconnectCalls == 0);
});
await Run("multiple offline WLAN adapters need no adapter selection or network changes", async () =>
{
    var first = new PlayOnLAN.Core.WlanSnapshot(Guid.NewGuid(), PlayOnLAN.Core.UpstreamAvailability.Offline, null);
    var second = new PlayOnLAN.Core.WlanSnapshot(Guid.NewGuid(), PlayOnLAN.Core.UpstreamAvailability.Offline, null);
    var allOffline = PlayOnLAN.Core.UpstreamInterpretation.SelectPhysical(new[] { first, second });
    Check(allOffline is not null && allOffline.InterfaceId == Guid.Empty && allOffline.Availability == PlayOnLAN.Core.UpstreamAvailability.Offline);
    Check(PlayOnLAN.Core.UpstreamInterpretation.SelectPhysical(new[] { first }) == first);
    Check(PlayOnLAN.Core.UpstreamInterpretation.SelectPhysical(Array.Empty<PlayOnLAN.Core.WlanSnapshot>()) is null);
    Check(PlayOnLAN.Core.UpstreamInterpretation.SelectPhysical(new[] { first, first }) is null);
    Check(PlayOnLAN.Core.UpstreamInterpretation.SelectPhysical(new[] { first with { InterfaceId = Guid.Empty } }) is null);
    Check(PlayOnLAN.Core.UpstreamInterpretation.SelectPhysical(new[] { first, second with { Availability = PlayOnLAN.Core.UpstreamAvailability.Connected, Profile = "original" } }) is null);
    Check(PlayOnLAN.Core.UpstreamInterpretation.SelectPhysical(new[] { first, second with { Availability = PlayOnLAN.Core.UpstreamAvailability.Unavailable } }) is null);
    var native = new FakeWlanTransport { Snapshot = allOffline };
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native);
    Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.AlreadyOffline);
    Check(native.DisconnectCalls == 0 && native.ConnectCalls == 0);
    await control.CloseAsync();
});
await Run("nonstandard host process location remains an unidentified observation", () =>
{
    var expected = new[] { @"C:\Program Files\Apollo\Sunshine.exe", @"C:\Program Files\Sunshine\Sunshine.exe" };
    Check(!PlayOnLAN.Core.StreamingHostInterpretation.HasUnmatchedProcess(new string?[] { expected[0].ToUpperInvariant(), null }, expected));
    Check(PlayOnLAN.Core.StreamingHostInterpretation.HasUnmatchedProcess(new string?[] { expected[0], @"D:\Portable\sunshine.exe" }, expected));
    return Task.CompletedTask;
});
await Run("rejected disconnect with changed association requires recovery", async () =>
{
    var native = new FakeWlanTransport { RejectDisconnect = true };
    native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline, Profile = null }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected); };
    var platform = new TestPlatform();
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
    await engine.StartDedicatedAsync("Test", "12345678", new PlayOnLAN.Core.VerifiedUpstreamControl(native));
    await WaitUntil(() => engine.State == PlayOnLAN.Core.SessionState.RecoveryRequired);
    Check(!platform.Started.Task.IsCompleted && native.ConnectCalls == 0);
});
await Run("different connection after accepted restore requires recovery", async () =>
{
    var native = new FakeWlanTransport();
    var platform = new TestPlatform();
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1));
    native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline, Profile = null }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected); };
    native.AfterConnect = () =>
    {
        native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionStarted);
        native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Connected, Profile = "different" };
        native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionCompleted);
    };
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
    await engine.StartDedicatedAsync("Test", "12345678", control);
    await platform.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Check(await engine.StopAsync() == PlayOnLAN.Core.SessionShutdown.RecoveryRequired);
    Check(engine.State == PlayOnLAN.Core.SessionState.RecoveryRequired && native.ConnectCalls == 1);
});
await Run("profile changes during a reconnect require recovery", async () =>
{
    var native = new FakeWlanTransport();
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1));
    native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline, Profile = null }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected); };
    native.AfterConnect = () => native.Emit(PlayOnLAN.Core.WlanEventKind.ProfileChanged);
    Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Disconnected);
    Check(await control.RestoreAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamRestoration.Failed);
    await control.CloseAsync();
});
await Run("changed WLAN profiles are not used for automatic restoration", async () =>
{
    foreach (bool global in new[] { false, true })
    {
        var native = new FakeWlanTransport();
        var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1));
        native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline, Profile = null }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected); };
        Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Disconnected);
        native.Emit(PlayOnLAN.Core.WlanEventKind.ProfileChanged, global ? Guid.Empty : native.Snapshot!.InterfaceId);
        Check(await control.RestoreAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamRestoration.UserChangedNetwork);
        Check(native.ConnectCalls == 0);
        await control.CloseAsync();
    }
});
await Run("profile changes during disconnection make ownership uncertain", async () =>
{
    var native = new FakeWlanTransport();
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1));
    native.AfterDisconnect = () =>
    {
        native.Emit(PlayOnLAN.Core.WlanEventKind.ProfileChanged);
        native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline, Profile = null };
        native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected);
    };
    Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Uncertain);
    Check(native.ConnectCalls == 0);
    await control.CloseAsync();
});
await Run("WLAN disconnection waits through a transitional interface state", async () =>
{
    var native = new FakeWlanTransport();
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1));
    native.AfterDisconnect = () =>
    {
        native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Unavailable, Profile = null };
        native.Emit(PlayOnLAN.Core.WlanEventKind.Other);
    };
    Task<PlayOnLAN.Core.UpstreamPreparation> pending = control.DisconnectAsync(CancellationToken.None);
    Check(!pending.IsCompleted);
    native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline, Profile = null };
    native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected);
    Check(await pending == PlayOnLAN.Core.UpstreamPreparation.Disconnected);
    await control.CloseAsync();
});
await Run("native disconnect rejection cannot start AP or trigger restoration", async () =>
{
    var native = new FakeWlanTransport { RejectDisconnect = true };
    var platform = new TestPlatform();
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
    await engine.StartDedicatedAsync("Test", "12345678", new PlayOnLAN.Core.VerifiedUpstreamControl(native));
    await WaitUntil(() => engine.State == PlayOnLAN.Core.SessionState.Normal);
    Check(!platform.Started.Task.IsCompleted && native.DisconnectCalls == 1 && native.ConnectCalls == 0 && native.Closed);
});
await Run("native connect rejection is reported as restoration failure", async () =>
{
    var native = new FakeWlanTransport { RejectConnect = true };
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native);
    native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline, Profile = null }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected); };
    Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Disconnected);
    Check(await control.RestoreAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamRestoration.Failed && native.ConnectCalls == 1);
    await control.CloseAsync();
});
await Run("cancelled startup observes accepted disconnect and rolls it back", async () =>
{
    var native = new FakeWlanTransport();
    var platform = new TestPlatform();
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1));
    native.AfterConnect = () =>
    {
        native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionStarted);
        native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Connected, Profile = "original" };
        native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionCompleted);
    };
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(2));
    Task preparation = engine.StartDedicatedAsync("Test", "12345678", control);
    await WaitUntil(() => native.DisconnectCalls == 1);
    Task<PlayOnLAN.Core.SessionShutdown> stop = engine.StopAsync();
    native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline, Profile = null };
    native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected);
    await preparation;
    Check(await stop == PlayOnLAN.Core.SessionShutdown.NotStarted);
    Check(!platform.Started.Task.IsCompleted && native.ConnectCalls == 1 && native.Closed);
});
await Run("dedicated active client is released before upstream restore", async () =>
{
    var native = new FakeWlanTransport();
    var platform = new TestPlatform();
    var client = new Resource();
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1));
    native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline, Profile = null }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected); };
    native.AfterConnect = () =>
    {
        Check(client.Disposals == 1 && platform.Stops == 1);
        native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionStarted);
        native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Connected, Profile = "original" };
        native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionCompleted);
    };
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
    await engine.StartDedicatedAsync("Test", "12345678", control);
    await platform.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
    platform.Connect(() => Task.FromResult<PlayOnLAN.Core.SessionClient?>(new(client, new[] { "192.0.2.1" })));
    await WaitUntil(() => engine.State == PlayOnLAN.Core.SessionState.ClientConnected);
    Check(await engine.StopAsync() == PlayOnLAN.Core.SessionShutdown.Confirmed && client.Disposals == 1);
});
await Run("timed out restoration cancels queued work before deferred close", async () =>
{
    var platform = new TestPlatform();
    var upstream = new LateUpstream { DelayRestore = true };
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromMilliseconds(80));
    await engine.StartDedicatedAsync("Test", "12345678", upstream);
    await platform.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Check(await engine.StopAsync() == PlayOnLAN.Core.SessionShutdown.RecoveryRequired);
    Check(!upstream.Closed);
    upstream.Release.TrySetResult();
    await WaitUntil(() => upstream.Closed);
    Check(upstream.LateChanges == 0);
});
await Run("timed out preparation cancels queued work before deferred close", async () =>
{
    var platform = new TestPlatform();
    var upstream = new LateUpstream { DelayPrepare = true };
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromMilliseconds(80));
    await engine.StartDedicatedAsync("Test", "12345678", upstream);
    await WaitUntil(() => engine.State == PlayOnLAN.Core.SessionState.RecoveryRequired);
    Check(!upstream.Closed && !platform.Started.Task.IsCompleted);
    upstream.Release.TrySetResult();
    await WaitUntil(() => upstream.Closed);
    Check(upstream.LateChanges == 0);
});
await Run("WLAN offline and pre-cancelled preparation issue no native requests", async () =>
{
    var native = new FakeWlanTransport();
    native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline, Profile = null };
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native);
    Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.AlreadyOffline);
    Check(native.DisconnectCalls == 0);
    await control.CloseAsync();
    native = new FakeWlanTransport();
    control = new PlayOnLAN.Core.VerifiedUpstreamControl(native);
    using var cancelled = new CancellationTokenSource();
    cancelled.Cancel();
    Check(await control.DisconnectAsync(cancelled.Token) == PlayOnLAN.Core.UpstreamPreparation.Failed && native.DisconnectCalls == 0);
    await control.CloseAsync();
});
await Run("WLAN restoration without completion notification fails safely", async () =>
{
    var native = new FakeWlanTransport();
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromMilliseconds(80));
    native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline, Profile = null }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected); };
    native.AfterConnect = () => native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Connected, Profile = "original" };
    Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Disconnected);
    Check(await control.RestoreAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamRestoration.Failed);
    await control.CloseAsync();
});
await Run("native notification cleanup failure is recovery required", async () =>
{
    var native = new FakeWlanTransport { CloseFault = true };
    native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline, Profile = null };
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native);
    var platform = new TestPlatform();
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
    await engine.StartDedicatedAsync("Test", "12345678", control);
    await platform.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Check(await engine.StopAsync() == PlayOnLAN.Core.SessionShutdown.RecoveryRequired);
});
await Run("shared lifecycle uses verified WLAN transitions and restores after AP stop", async () =>
{
    var native = new FakeWlanTransport();
    var platform = new TestPlatform();
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1));
    native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline, Profile = null }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected); };
    native.AfterConnect = () =>
    {
        Check(platform.Stops == 1);
        native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionStarted);
        native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Connected, Profile = "original" };
        native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionCompleted);
    };
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
    await engine.StartDedicatedAsync("Test", "12345678", control);
    await platform.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Check(native.DisconnectCalls == 1);
    Check(await engine.StopAsync() == PlayOnLAN.Core.SessionShutdown.Confirmed);
    Check(native.ConnectCalls == 1 && native.Closed);
});
await Run("WLAN original network auto-reconnection prevents another connect", async () =>
{
    var native = new FakeWlanTransport();
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1));
    native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline, Profile = null }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected); };
    Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Disconnected);
    native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionStarted);
    native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Connected, Profile = "original" };
    native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionCompleted);
    Check(await control.RestoreAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamRestoration.Restored && native.ConnectCalls == 0);
    await control.CloseAsync();
});
await Run("WLAN adapter loss prevents restore", async () =>
{
    var native = new FakeWlanTransport();
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1));
    native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline, Profile = null }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected); };
    Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Disconnected);
    native.Emit(PlayOnLAN.Core.WlanEventKind.InterfaceRemoved);
    native.Snapshot = null;
    Check(await control.RestoreAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamRestoration.Failed && native.ConnectCalls == 0);
    await control.CloseAsync();
});
await Run("WLAN transition requires notification and observed state", async () =>
{
    var native = new FakeWlanTransport();
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromMilliseconds(80));
    native.AfterDisconnect = () => native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline, Profile = null };
    Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Uncertain);
    Check(native.ConnectCalls == 0);
    await control.CloseAsync();
});
await Run("WLAN transition verifies disconnect and restoration notifications", async () =>
{
    var native = new FakeWlanTransport();
    Guid originalInterface = native.Snapshot!.InterfaceId;
    var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1));
    native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline, Profile = null }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected); };
    native.AfterConnect = () => { native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionStarted); native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Connected, Profile = "original" }; native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionCompleted); };
    Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Disconnected);
    Check(await control.RestoreAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamRestoration.Restored);
    Check(native.DisconnectCalls == 1 && native.ConnectCalls == 1 && native.DisconnectedInterface == originalInterface && native.ConnectedInterface == originalInterface && native.ConnectedProfile == "original");
    await control.CloseAsync();
    Check(native.Closed);
});
await Run("WLAN restoration leaves user connection and reconnection attempts alone", async () =>
{
    foreach (bool connected in new[] { false, true })
    {
        var native = new FakeWlanTransport();
        var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native, TimeSpan.FromSeconds(1));
        native.AfterDisconnect = () => { native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Offline, Profile = null }; native.Emit(PlayOnLAN.Core.WlanEventKind.Disconnected); };
        Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Disconnected);
        native.Emit(PlayOnLAN.Core.WlanEventKind.ConnectionStarted);
        if (connected) native.Snapshot = native.Snapshot! with { Availability = PlayOnLAN.Core.UpstreamAvailability.Connected, Profile = "different" };
        Check(await control.RestoreAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamRestoration.UserChangedNetwork);
        Check(native.ConnectCalls == 0);
        await control.CloseAsync();
    }
});
await Run("WLAN unavailable or missing adapter never disconnects", async () =>
{
    foreach (var snapshot in new PlayOnLAN.Core.WlanSnapshot?[] { null, new(Guid.NewGuid(), PlayOnLAN.Core.UpstreamAvailability.Unavailable, null) })
    {
        var native = new FakeWlanTransport { Snapshot = snapshot };
        var control = new PlayOnLAN.Core.VerifiedUpstreamControl(native);
        Check(await control.DisconnectAsync(CancellationToken.None) == PlayOnLAN.Core.UpstreamPreparation.Failed);
        Check(native.DisconnectCalls == 0);
        await control.CloseAsync();
    }
});
await Run("dedicated session cannot start after shutdown", async () =>
{
    var platform = new TestPlatform();
    var upstream = new TestUpstream();
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
    Check(await engine.StopAsync() == PlayOnLAN.Core.SessionShutdown.NotStarted);
    try { await engine.StartDedicatedAsync("Test", "12345678", upstream); throw new Exception("Start after shutdown succeeded"); }
    catch (InvalidOperationException) { }
    Check(upstream.Disconnects == 0 && !platform.Started.Task.IsCompleted);
});
await Run("dedicated session restores an owned upstream disconnection", async () =>
{
    var platform = new TestPlatform();
    var upstream = new TestUpstream();
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
    await engine.StartDedicatedAsync("Test", "12345678", upstream);
    await platform.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Check(await engine.StopAsync() == PlayOnLAN.Core.SessionShutdown.Confirmed);
    Check(upstream.Disconnects == 1 && upstream.Restores == 1 && engine.NetworkStatus == "Upstream Wi-Fi restored");
});
await Run("dedicated session already offline never restores", async () =>
{
    var platform = new TestPlatform();
    var upstream = new TestUpstream { Preparation = PlayOnLAN.Core.UpstreamPreparation.AlreadyOffline };
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
    await engine.StartDedicatedAsync("Test", "12345678", upstream);
    await platform.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Check(await engine.StopAsync() == PlayOnLAN.Core.SessionShutdown.Confirmed && upstream.Restores == 0);
});
await Run("dedicated failed disconnection never starts publisher", async () =>
{
    var platform = new TestPlatform();
    var upstream = new TestUpstream { Preparation = PlayOnLAN.Core.UpstreamPreparation.Failed };
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
    await engine.StartDedicatedAsync("Test", "12345678", upstream);
    await WaitUntil(() => engine.State == PlayOnLAN.Core.SessionState.Normal);
    Check(!platform.Started.Task.IsCompleted && upstream.Restores == 0);
});
await Run("dedicated stop during preparation rolls back before returning", async () =>
{
    var platform = new TestPlatform();
    var pending = new TaskCompletionSource<PlayOnLAN.Core.UpstreamPreparation>(TaskCreationOptions.RunContinuationsAsynchronously);
    var upstream = new TestUpstream { Pending = pending };
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
    Task start = engine.StartDedicatedAsync("Test", "12345678", upstream);
    await upstream.Entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Task<PlayOnLAN.Core.SessionShutdown> stop = engine.StopAsync();
    pending.SetResult(PlayOnLAN.Core.UpstreamPreparation.Disconnected);
    await start;
    Check(await stop == PlayOnLAN.Core.SessionShutdown.NotStarted && upstream.Restores == 1 && !platform.Started.Task.IsCompleted);
});
await Run("dedicated restoration failure requires recovery", async () =>
{
    var platform = new TestPlatform();
    var upstream = new TestUpstream { Restoration = PlayOnLAN.Core.UpstreamRestoration.Failed };
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
    await engine.StartDedicatedAsync("Test", "12345678", upstream);
    await platform.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Check(await engine.StopAsync() == PlayOnLAN.Core.SessionShutdown.RecoveryRequired && engine.State == PlayOnLAN.Core.SessionState.RecoveryRequired);
});
await Run("dedicated publisher startup failure restores after confirmed stop", async () =>
{
    var platform = new TestPlatform { FailStart = true };
    var upstream = new TestUpstream();
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
    await engine.StartDedicatedAsync("Test", "12345678", upstream);
    await WaitUntil(() => engine.State == PlayOnLAN.Core.SessionState.RecoveryRequired);
    Check(upstream.Restores == 1 && platform.Stops == 1);
});
await Run("dedicated restoration respects a different connection", async () =>
{
    var platform = new TestPlatform();
    var upstream = new TestUpstream { Restoration = PlayOnLAN.Core.UpstreamRestoration.UserChangedNetwork };
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
    await engine.StartDedicatedAsync("Test", "12345678", upstream);
    await platform.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Check(await engine.StopAsync() == PlayOnLAN.Core.SessionShutdown.Confirmed && engine.NetworkStatus == "A network or profile change was left unchanged");
});
await Run("simulated coordinator starts and stops", async () =>
{
    var coordinator = new PlayOnLAN.Core.SessionEngine(new PlayOnLAN.Core.SimulatedSessionPlatform());
    coordinator.Start();
    await WaitUntil(() => coordinator.State == PlayOnLAN.Core.SessionState.WaitingForClient);
    Check(await coordinator.StopAsync() == PlayOnLAN.Core.SessionShutdown.Confirmed);
    Check(coordinator.State == PlayOnLAN.Core.SessionState.Normal);
});
await Run("shared engine reports client endpoints and disposes on stop", async () =>
{
    var platform = new TestPlatform();
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
    engine.Start();
    await platform.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Check(engine.State == PlayOnLAN.Core.SessionState.WaitingForClient);
    Check(engine.Password?.Length == 32 && engine.Ssid == "PlayOnLAN");
    var resource = new Resource();
    platform.Connect(() => Task.FromResult<PlayOnLAN.Core.SessionClient?>(new(resource, new[] { "192.0.2.1" })));
    await WaitUntil(() => engine.State == PlayOnLAN.Core.SessionState.ClientConnected);
    Check(engine.LocalEndpoints.SequenceEqual(new[] { "192.0.2.1" }));
    Check(await engine.StopAsync() == PlayOnLAN.Core.SessionShutdown.Confirmed);
    Check(resource.Disposals == 1 && engine.Password is null && engine.LocalEndpoints.Count == 0);
});
await Run("shared engine automatically cleans up after publisher abort", async () =>
{
    var platform = new TestPlatform();
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromMilliseconds(100));
    engine.Start();
    await platform.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
    platform.Abort();
    await WaitUntil(() => engine.State == PlayOnLAN.Core.SessionState.RecoveryRequired);
    Check(await engine.StopAsync() == PlayOnLAN.Core.SessionShutdown.RecoveryRequired);
    Check(engine.PublisherError == "Success" && platform.Stops == 1);
});
await Run("shared engine stop disposes late client", async () =>
{
    var platform = new TestPlatform();
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
    engine.Start();
    await platform.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
    var pending = new TaskCompletionSource<PlayOnLAN.Core.SessionClient?>(TaskCreationOptions.RunContinuationsAsynchronously);
    platform.Connect(() => pending.Task);
    Task<PlayOnLAN.Core.SessionShutdown> stopped = engine.StopAsync();
    var resource = new Resource();
    pending.SetResult(new(resource, new[] { "192.0.2.1" }));
    Check(await stopped == PlayOnLAN.Core.SessionShutdown.Confirmed);
    Check(resource.Disposals == 1 && engine.LocalEndpoints.Count == 0);
});
await Run("shared engine shares concurrent stops", async () =>
{
    var platform = new TestPlatform();
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
    engine.Start();
    await platform.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
    var stops = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => engine.StopAsync())));
    Check(stops.All(outcome => outcome == PlayOnLAN.Core.SessionShutdown.Confirmed));
    Check(platform.Stops == 1);
});
await Run("shared engine startup failure triggers recovery", async () =>
{
    var platform = new TestPlatform { FailStart = true };
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromMilliseconds(100));
    engine.Start();
    await WaitUntil(() => engine.State == PlayOnLAN.Core.SessionState.RecoveryRequired);
    Check(await engine.StopAsync() == PlayOnLAN.Core.SessionShutdown.RecoveryRequired);
    Check(engine.Password is null && platform.Stops == 1);
});
await Run("shared session applies short and strong password policies", async () =>
{
    foreach (bool shortPassword in new[] { true, false })
    {
        var platform = new TestPlatform();
        var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
        engine.Start(shortPassword);
        await platform.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        string? password = engine.Password;
        Check(password is not null && password.Length == (shortPassword ? 8 : 32));
        Check(platform.PasswordMatches(password!));
        Check(await engine.StopAsync() == PlayOnLAN.Core.SessionShutdown.Confirmed);
        Check(engine.Password is null);
    }
});
await Run("network settings validate byte and character boundaries", () =>
{
    Check(PlayOnLAN.Core.NetworkSettings.Validate("A", "12345678") is null);
    Check(PlayOnLAN.Core.NetworkSettings.Validate(new string('a', 32), new string('~', 63)) is null);
    Check(PlayOnLAN.Core.NetworkSettings.Validate(new string('\u00e9', 16), "12345678") is null);
    Check(PlayOnLAN.Core.NetworkSettings.Validate("", "12345678") is not null);
    Check(PlayOnLAN.Core.NetworkSettings.Validate(new string('a', 33), "12345678") is not null);
    Check(PlayOnLAN.Core.NetworkSettings.Validate(new string('\u00e9', 17), "12345678") is not null);
    Check(PlayOnLAN.Core.NetworkSettings.Validate("\ud800", "12345678") is not null);
    Check(PlayOnLAN.Core.NetworkSettings.Validate("SSID", "1234567") is not null);
    Check(PlayOnLAN.Core.NetworkSettings.Validate("SSID", new string('x', 64)) is not null);
    Check(PlayOnLAN.Core.NetworkSettings.Validate("SSID", "1234567\n") is not null);
    Check(PlayOnLAN.Core.NetworkSettings.Validate("SSID", "1234567\u00e9") is not null);
    Check(PlayOnLAN.Core.NetworkSettings.Validate("SSID", "pass word") is null);
    return Task.CompletedTask;
});
await Run("configured credentials reach platform unchanged across sessions", async () =>
{
    const string ssid = "LAN test";
    const string password = "test password!";
    for (int i = 0; i < 2; i++)
    {
        var platform = new TestPlatform();
        var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
        engine.Start(ssid, password);
        await platform.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Check(engine.Ssid == ssid && engine.Password == password);
        Check(platform.NetworkName == ssid && platform.PasswordMatches(password));
        Check(await engine.StopAsync() == PlayOnLAN.Core.SessionShutdown.Confirmed);
        Check(engine.Password is null);
    }
});
await Run("invalid configured credentials never start platform", () =>
{
    var platform = new TestPlatform();
    var engine = new PlayOnLAN.Core.SessionEngine(platform);
    try { engine.Start("SSID", "short"); throw new InvalidOperationException("Accepted invalid password"); }
    catch (ArgumentException) { }
    Check(!platform.Started.Task.IsCompleted);
    return Task.CompletedTask;
});
await Run("client disconnect clears status and allows reconnection", async () =>
{
    var platform = new TestPlatform();
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
    engine.Start();
    await platform.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
    var first = new TestConnection();
    platform.Connect(() => Task.FromResult<PlayOnLAN.Core.SessionClient?>(new(first, new[] { "192.0.2.1" })));
    await WaitUntil(() => engine.State == PlayOnLAN.Core.SessionState.ClientConnected);
    first.Disconnect();
    await WaitUntil(() => engine.State == PlayOnLAN.Core.SessionState.WaitingForClient && first.Disposals == 1);
    Check(engine.LocalEndpoints.Count == 0);
    var second = new TestConnection();
    await WaitUntil(() => platform.Connect(() => Task.FromResult<PlayOnLAN.Core.SessionClient?>(new(second, new[] { "192.0.2.2" }))));
    await WaitUntil(() => engine.State == PlayOnLAN.Core.SessionState.ClientConnected);
    Check(engine.LocalEndpoints.SequenceEqual(new[] { "192.0.2.2" }));
    first.Disconnect();
    Check(engine.State == PlayOnLAN.Core.SessionState.ClientConnected);
    Check(await engine.StopAsync() == PlayOnLAN.Core.SessionShutdown.Confirmed);
    Check(second.Disposals == 1);
});
await Run("client disconnected before admission does not appear connected", async () =>
{
    var platform = new TestPlatform();
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
    engine.Start();
    await platform.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
    var client = new TestConnection();
    client.Disconnect();
    platform.Connect(() => Task.FromResult<PlayOnLAN.Core.SessionClient?>(new(client, new[] { "192.0.2.1" })));
    await WaitUntil(() => client.Disposals == 1);
    Check(engine.State == PlayOnLAN.Core.SessionState.WaitingForClient && engine.LocalEndpoints.Count == 0);
    Check(await engine.StopAsync() == PlayOnLAN.Core.SessionShutdown.Confirmed);
});
await Run("disconnect racing shutdown disposes client once", async () =>
{
    for (int i = 0; i < 30; i++)
    {
        var platform = new TestPlatform();
        var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
        engine.Start();
        await platform.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var client = new TestConnection();
        platform.Connect(() => Task.FromResult<PlayOnLAN.Core.SessionClient?>(new(client, new[] { "192.0.2.1" })));
        await WaitUntil(() => engine.State == PlayOnLAN.Core.SessionState.ClientConnected);
        Task disconnect = Task.Run(client.Disconnect);
        Task<PlayOnLAN.Core.SessionShutdown> stop = Task.Run(() => engine.StopAsync());
        await disconnect;
        Check(await stop == PlayOnLAN.Core.SessionShutdown.Confirmed);
        Check(client.Disposals == 1 && engine.LocalEndpoints.Count == 0);
    }
});
await Run("client cleanup failure triggers session recovery", async () =>
{
    var platform = new TestPlatform();
    var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromMilliseconds(100));
    engine.Start();
    await platform.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
    var client = new TestConnection { FailDispose = true };
    platform.Connect(() => Task.FromResult<PlayOnLAN.Core.SessionClient?>(new(client, new[] { "192.0.2.1" })));
    await WaitUntil(() => engine.State == PlayOnLAN.Core.SessionState.ClientConnected);
    client.Disconnect();
    await WaitUntil(() => engine.State == PlayOnLAN.Core.SessionState.RecoveryRequired);
    Check(await engine.StopAsync() == PlayOnLAN.Core.SessionShutdown.RecoveryRequired);
});
await Run("desktop presentation shows only observed session data", () =>
{
    var idle = PlayOnLAN.Desktop.SessionPresentation.From(PlayOnLAN.Core.SessionState.Normal, PlayOnLAN.Core.PublisherStatus.Created, "", Array.Empty<string>());
    Check(idle.Network == "Not running" && idle.HostIp == "Unknown" && idle.Clients == "Unknown");
    var waiting = PlayOnLAN.Desktop.SessionPresentation.From(PlayOnLAN.Core.SessionState.WaitingForClient, PlayOnLAN.Core.PublisherStatus.Started, "Success", Array.Empty<string>());
    Check(waiting.State == "Waiting for a client" && waiting.Network == "Active" && waiting.Clients == "None detected" && waiting.HostIp == "Unknown");
    var connected = PlayOnLAN.Desktop.SessionPresentation.From(PlayOnLAN.Core.SessionState.ClientConnected, PlayOnLAN.Core.PublisherStatus.Started, "Success", new[] { "unknown", "192.0.2.1" });
    Check(connected.State == "Client connected" && connected.HostIp == "192.0.2.1" && connected.Clients == "1 connected");
    var recovery = PlayOnLAN.Desktop.SessionPresentation.From(PlayOnLAN.Core.SessionState.RecoveryRequired, PlayOnLAN.Core.PublisherStatus.Aborted, "RadioNotAvailable", new[] { "192.0.2.1" });
    Check(recovery.Network == "Unknown" && recovery.Clients == "Unknown" && recovery.HostIp == "Unknown" && !recovery.Description.Contains("RadioNotAvailable", StringComparison.Ordinal));
    return Task.CompletedTask;
});
await Run("diagnostic interface selection uses unique session endpoint only", () =>
{
    var upstream = new PlayOnLAN.Core.InterfaceCandidate("physical", "Upstream", "Wi-Fi", new[] { System.Net.IPAddress.Parse("192.168.1.2") }, 1000000000);
    var go = new PlayOnLAN.Core.InterfaceCandidate("virtual", "Session", "Device", new[] { System.Net.IPAddress.Parse("192.168.137.1") }, 500000000);
    var other = new PlayOnLAN.Core.InterfaceCandidate("other", "Other", "Wi-Fi", new[] { System.Net.IPAddress.Parse("10.0.0.4") }, 100000000);
    Check(PlayOnLAN.Core.WirelessInterpretation.SelectSessionInterface(new[] { "192.168.137.1" }, new[] { upstream, other, go }) == go);
    Check(PlayOnLAN.Core.WirelessInterpretation.SelectSessionInterface(new[] { "unknown" }, new[] { upstream, go }) is null);
    Check(PlayOnLAN.Core.WirelessInterpretation.SelectSessionInterface(new[] { "192.168.137.1" }, new[] { go, go with { Id="duplicate" } }) is null);
    Check(PlayOnLAN.Core.WirelessInterpretation.SelectSessionInterface(new[] { "127.0.0.1" }, new[] { upstream, go }) is null);
    return Task.CompletedTask;
});
await Run("diagnostics preserve availability and capability semantics", () =>
{
    Check(PlayOnLAN.Core.WirelessInterpretation.FromWindowsError(0) == PlayOnLAN.Core.ObservationState.Observed);
    Check(PlayOnLAN.Core.WirelessInterpretation.FromWindowsError(5) == PlayOnLAN.Core.ObservationState.AccessDenied);
    Check(PlayOnLAN.Core.WirelessInterpretation.FromWindowsError(50) == PlayOnLAN.Core.ObservationState.Unsupported);
    Check(PlayOnLAN.Core.WirelessInterpretation.FromWindowsError(5023) == PlayOnLAN.Core.ObservationState.Unavailable);
    Check(PlayOnLAN.Core.WirelessInterpretation.FromWindowsError(9999) == PlayOnLAN.Core.ObservationState.Unknown);
    Check(PlayOnLAN.Core.WirelessInterpretation.DescribePhy(10) == "802.11ax");
    Check(PlayOnLAN.Core.WirelessInterpretation.DescribePhy(123).StartsWith("Unknown", StringComparison.Ordinal));
    Check(PlayOnLAN.Core.WirelessInterpretation.FormatLinkRate(1200000000).StartsWith("1200", StringComparison.Ordinal));
    Check(PlayOnLAN.Core.WirelessInterpretation.FormatLinkRate(0) == "Unknown");
    return Task.CompletedTask;
});
await Run("remote client endpoints are scoped to the current session", async () =>
{
    var platform = new TestPlatform(); var engine = new PlayOnLAN.Core.SessionEngine(platform, TimeSpan.FromSeconds(1));
    engine.Start(); await platform.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
    var client = new TestConnection();
    platform.Connect(() => Task.FromResult<PlayOnLAN.Core.SessionClient?>(new(client, new[] { "192.0.2.1" }, new[] { "192.0.2.2" })));
    await WaitUntil(() => engine.RemoteEndpoints.Count == 1);
    Check(engine.RemoteEndpoints[0] == "192.0.2.2");
    client.Disconnect(); await WaitUntil(() => engine.RemoteEndpoints.Count == 0);
    Check(await engine.StopAsync() == PlayOnLAN.Core.SessionShutdown.Confirmed);
});
await Run("completed bounded waits release their timeout timers", async () =>
{
    long before = System.Threading.Timer.ActiveCount;
    for (int i = 0; i < 100; i++)
    {
        var operation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<bool> waiting = PublisherCoordinator.CompletesWithinAsync(operation.Task, TimeSpan.FromSeconds(30));
        operation.SetResult();
        Check(await waiting);
    }
    Check(System.Threading.Timer.ActiveCount <= before + 2);
    var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    Check(!await PublisherCoordinator.CompletesWithinAsync(pending.Task, TimeSpan.FromMilliseconds(20)));
    Check(!pending.Task.IsCompleted);
    pending.SetResult();
});
await Run("host detection distinguishes installation, running and unknown identity", () =>
{
    const string apollo = @"C:\Program Files\Apollo\Sunshine.exe";
    var baseline = new PlayOnLAN.Core.HostEvidence(PlayOnLAN.Core.HostKind.Apollo, apollo, false, null, Array.Empty<string?>());
    Check(PlayOnLAN.Core.StreamingHostInterpretation.Interpret(baseline).Presence == PlayOnLAN.Core.HostPresence.NotDetected);
    Check(PlayOnLAN.Core.StreamingHostInterpretation.Interpret(baseline with { FileExists = true, Version = "1.2" }).Presence == PlayOnLAN.Core.HostPresence.Detected);
    Check(PlayOnLAN.Core.StreamingHostInterpretation.Interpret(baseline with { RunningPaths = new[] { apollo.ToLowerInvariant() } }).Presence == PlayOnLAN.Core.HostPresence.Running);
    Check(PlayOnLAN.Core.StreamingHostInterpretation.Interpret(baseline with { RunningPaths = new string?[] { null } }).Presence == PlayOnLAN.Core.HostPresence.IdentityUnavailable);
    Check(PlayOnLAN.Core.StreamingHostInterpretation.Interpret(baseline with { RunningPaths = new[] { @"C:\Other\Sunshine.exe" } }).Presence == PlayOnLAN.Core.HostPresence.NotDetected);
    return Task.CompletedTask;
});
await Run("upstream observation rejects ambiguous or incomplete physical candidates", () =>
{
    var physical = new PlayOnLAN.Core.UpstreamCandidate(true, true, true, "example");
    var offline = new PlayOnLAN.Core.UpstreamCandidate(true, false, true, null);
    var virtualConnected = new PlayOnLAN.Core.UpstreamCandidate(false, true, true, "virtual");
    var ambiguous = new PlayOnLAN.Core.UpstreamCandidate(true, false, false, null);
    var connectedResult = PlayOnLAN.Core.UpstreamInterpretation.Interpret(new[] { physical, virtualConnected }, true);
    Check(connectedResult.Availability == PlayOnLAN.Core.UpstreamAvailability.Connected && connectedResult.Profile == "example");
    Check(PlayOnLAN.Core.UpstreamInterpretation.Interpret(new[] { offline }, true).Availability == PlayOnLAN.Core.UpstreamAvailability.Offline);
    Check(PlayOnLAN.Core.UpstreamInterpretation.Interpret(new[] { physical, physical }, true).Availability == PlayOnLAN.Core.UpstreamAvailability.Unavailable);
    Check(PlayOnLAN.Core.UpstreamInterpretation.Interpret(new[] { physical, ambiguous }, true).Availability == PlayOnLAN.Core.UpstreamAvailability.Unavailable);
    Check(PlayOnLAN.Core.UpstreamInterpretation.Interpret(new[] { physical }, false).Availability == PlayOnLAN.Core.UpstreamAvailability.Unavailable);
    Check(PlayOnLAN.Core.UpstreamInterpretation.Interpret(new[] { virtualConnected }, true).Availability == PlayOnLAN.Core.UpstreamAvailability.Unavailable);
    return Task.CompletedTask;
});
await Run("credential policies produce permitted lengths", () =>
{
    string development = PlayOnLAN.Core.Credentials.Generate(true);
    string standard = PlayOnLAN.Core.Credentials.Generate(false);
    Check(development.Length == 8 && development.All(char.IsAsciiLetterOrDigit));
    Check(standard.Length == 32 && standard.All(char.IsAsciiHexDigit));
    return Task.CompletedTask;
});
await Run("active cleanup completion is awaited", async () =>
{
    var slot = new ConnectionSlot();
    var resource = new BlockingResource();
    Check(slot.TryBegin(() => Task.FromResult<IDisposable?>(resource), out Task opened));
    await opened;
    Task<bool> cleanup = slot.WaitForCleanupAsync(TimeSpan.FromSeconds(2));
    await resource.Entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Check(!cleanup.IsCompleted);
    resource.Unblock.Set();
    Check(await cleanup);
});
await Run("pending cleanup timeout remains uncertain", async () =>
{
    var slot = new ConnectionSlot();
    var pending = new TaskCompletionSource<IDisposable?>(TaskCreationOptions.RunContinuationsAsynchronously);
    Check(slot.TryBegin(() => pending.Task, out Task opened));
    Check(!await slot.WaitForCleanupAsync(TimeSpan.FromMilliseconds(20)));
    pending.SetResult(null);
    await opened;
    Check(await slot.WaitForCleanupAsync(TimeSpan.FromSeconds(1)));
});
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

static async Task WaitUntil(Func<bool> condition)
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
    while (!condition()) await Task.Delay(5, timeout.Token);
}

sealed class Resource : IDisposable
{
    private int disposals;
    public int Disposals => Volatile.Read(ref disposals);
    public TaskCompletionSource Released { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public void Dispose() { Interlocked.Increment(ref disposals); Released.TrySetResult(); }
}

sealed class TestUpstream : PlayOnLAN.Core.IUpstreamControl
{
    public PlayOnLAN.Core.UpstreamPreparation Preparation = PlayOnLAN.Core.UpstreamPreparation.Disconnected;
    public PlayOnLAN.Core.UpstreamRestoration Restoration = PlayOnLAN.Core.UpstreamRestoration.Restored;
    public TaskCompletionSource<PlayOnLAN.Core.UpstreamPreparation>? Pending;
    public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int Disconnects;
    public int Restores;
    public Task<PlayOnLAN.Core.UpstreamPreparation> DisconnectAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref Disconnects);
        Entered.TrySetResult();
        return Pending?.Task ?? Task.FromResult(Preparation);
    }
    public Task<PlayOnLAN.Core.UpstreamRestoration> RestoreAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref Restores);
        return Task.FromResult(Restoration);
    }
}

sealed class FakeWlanTransport : PlayOnLAN.Core.IWlanTransitionTransport
{
    public event Action<Guid, PlayOnLAN.Core.WlanEventKind, string?>? Changed;
    public PlayOnLAN.Core.WlanSnapshot? Snapshot = new(Guid.NewGuid(), PlayOnLAN.Core.UpstreamAvailability.Connected, "original");
    public Action? AfterDisconnect, AfterConnect;
    public int DisconnectCalls, ConnectCalls;
    public Guid DisconnectedInterface, ConnectedInterface;
    public string? ConnectedProfile;
    public bool Closed;
    public bool CloseFault;
    public bool CaptureCleanupFailure;
    public bool RejectDisconnect, RejectConnect;
    public bool ProfileAvailable = true;
    public bool ProfileDenied;
    public bool HasProfile(Guid interfaceId, string profile) => ProfileDenied ? throw new UnauthorizedAccessException() : ProfileAvailable && Snapshot?.InterfaceId == interfaceId;
    public PlayOnLAN.Core.WlanSnapshot? Capture() => CaptureCleanupFailure ? throw new PlayOnLAN.Core.UpstreamCleanupException() : Snapshot;
    public bool Disconnect(Guid interfaceId) { DisconnectCalls++; DisconnectedInterface = interfaceId; AfterDisconnect?.Invoke(); return !RejectDisconnect; }
    public bool Connect(Guid interfaceId, string profile) { ConnectCalls++; ConnectedInterface = interfaceId; ConnectedProfile = profile; if (RejectConnect) return false; AfterConnect?.Invoke(); return true; }
    public void Emit(PlayOnLAN.Core.WlanEventKind kind, Guid? id = null, string? profile = "original") => Changed?.Invoke(id ?? Snapshot!.InterfaceId, kind, profile);
    public Task CloseAsync() { Closed = true; return CloseFault ? Task.FromException(new InvalidOperationException()) : Task.CompletedTask; }
}

sealed class LateUpstream : PlayOnLAN.Core.IUpstreamControl
{
    public bool DelayPrepare, DelayRestore;
    public volatile bool Closed;
    public int LateChanges;
    public int DisconnectCalls;
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public async Task<PlayOnLAN.Core.UpstreamPreparation> DisconnectAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref DisconnectCalls);
        if (DelayPrepare)
        {
            await Release.Task;
            if (!cancellationToken.IsCancellationRequested) Interlocked.Increment(ref LateChanges);
            return PlayOnLAN.Core.UpstreamPreparation.Uncertain;
        }
        return PlayOnLAN.Core.UpstreamPreparation.Disconnected;
    }
    public async Task<PlayOnLAN.Core.UpstreamRestoration> RestoreAsync(CancellationToken cancellationToken)
    {
        if (DelayRestore)
        {
            await Release.Task;
            if (!cancellationToken.IsCancellationRequested) Interlocked.Increment(ref LateChanges);
        }
        return PlayOnLAN.Core.UpstreamRestoration.Failed;
    }
    public Task CloseAsync() { Closed = true; return Task.CompletedTask; }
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


sealed class TestPlatform : PlayOnLAN.Core.ISessionPlatform
{
    public event Action<PlayOnLAN.Core.PublisherStatus, string>? PublisherChanged;
    public event Action<Func<Task<PlayOnLAN.Core.SessionClient?>>, Action>? ClientRequested;
    public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int Stops;
    public bool FailStart;
    public string? NetworkName;
    private string? passwordReceived;
    public bool PasswordMatches(string password) => passwordReceived == password;
    public void Start(string ssid, string password)
    {
        if (FailStart) throw new InvalidOperationException("private startup error");
        NetworkName = ssid;
        passwordReceived = password;
        PublisherChanged?.Invoke(PlayOnLAN.Core.PublisherStatus.Started, "Success");
        Started.TrySetResult();
    }
    public void Stop() { Interlocked.Increment(ref Stops); PublisherChanged?.Invoke(PlayOnLAN.Core.PublisherStatus.Stopped, "Success"); }
    public void DetachClientHandler() { }
    public void DetachPublisherHandler() { }
    public bool Connect(Func<Task<PlayOnLAN.Core.SessionClient?>> open)
    {
        bool rejected = false;
        ClientRequested?.Invoke(open, () => rejected = true);
        return !rejected;
    }
    public void Abort() => PublisherChanged?.Invoke(PlayOnLAN.Core.PublisherStatus.Aborted, "Success");
}

sealed class TestConnection : PlayOnLAN.Core.IClientConnection
{
    private int connected = 1;
    private int disposals;
    public bool FailDispose;
    public bool IsConnected => Volatile.Read(ref connected) == 1;
    public int Disposals => Volatile.Read(ref disposals);
    public event Action? Disconnected;
    public void Disconnect() { Interlocked.Exchange(ref connected, 0); Disconnected?.Invoke(); }
    public void Dispose()
    {
        Interlocked.Increment(ref disposals);
        if (FailDispose) throw new InvalidOperationException("private cleanup error");
    }
}
