using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PlayOnLAN.Desktop;

internal static class Program
{
[STAThread]
static int Main(string[] args)
{
    try
    {
        if (args.Length == 1 && args[0] == "--memory-probe") return RunMemoryProbe();
        if (args.Length == 2 && args[0] == "--capture") return CaptureSimulation(args[1]);
        if (args.Length == 2 && args[0] == "--layout") return VerifyLayout(args[1]);
        if (args.Length == 1 && args[0] == "--privacy-observation")
        {
            var observation = new PlayOnLAN.Windows.UpstreamDiscovery().Capture();
            Console.WriteLine($"Read-only upstream state: {observation.Availability}; connected SSID: {(observation.Ssid is null ? "unavailable" : "available")}; restoration identity: unavailable");
            return 0;
        }
        if (args.Length == 1 && args[0] == "--saved-profile-observation")
        {
            var profiles = new PlayOnLAN.Windows.UpstreamDiscovery().GetSavedProfiles();
            Console.WriteLine($"Read-only saved profile inventory available: {profiles.Count} entries across {profiles.Select(p => p.InterfaceId).Distinct().Count()} physical interfaces; names omitted.");
            return 0;
        }
        if (args.Length == 1 && args[0] == "--read-only-diagnostics")
        {
            var snapshot = new PlayOnLAN.Windows.WirelessDiagnostics().Capture(Array.Empty<string>(), CancellationToken.None);
            Check(snapshot.GoBand.State == PlayOnLAN.Core.ObservationState.Unknown);
            Console.WriteLine($"PASS read-only WLAN discovery: {snapshot.WlanInventory.State}, interfaces: {snapshot.WlanInterfaces.Count}; GO band remains unknown");
            return 0;
        }
        // Verify ABI layouts without opening a WLAN handle or accessing an adapter.
        if (IntPtr.Size == 8)
        {
            const System.Reflection.BindingFlags nested = System.Reflection.BindingFlags.NonPublic;
            var transportType = typeof(PlayOnLAN.Windows.NativeWlanTransitionTransport);
            var notification = transportType.GetNestedType("NotificationData", nested)!;
            var parameters = transportType.GetNestedType("ConnectionParameters", nested)!;
            var row = typeof(PlayOnLAN.Windows.UpstreamDiscovery).GetNestedType("InterfaceRowPrefix", nested)!;
            var savedProfile = typeof(PlayOnLAN.Windows.UpstreamDiscovery).GetNestedType("WlanProfile", nested)!;
            Check(System.Runtime.InteropServices.Marshal.SizeOf(savedProfile) == 516);
            Check(System.Runtime.InteropServices.Marshal.SizeOf(notification) == 40);
            Check(System.Runtime.InteropServices.Marshal.OffsetOf(notification, "Data").ToInt32() == 32);
            Check(System.Runtime.InteropServices.Marshal.SizeOf(parameters) == 40);
            Check(System.Runtime.InteropServices.Marshal.OffsetOf(parameters, "Profile").ToInt32() == 8);
            Check(System.Runtime.InteropServices.Marshal.OffsetOf(row, "Flags").ToInt32() == 1152);
            var classify = transportType.GetMethod("ClassifyNotification", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
            IntPtr payload = System.Runtime.InteropServices.Marshal.AllocHGlobal(564);
            try
            {
                System.Runtime.InteropServices.Marshal.Copy(new byte[564], 0, payload, 564);
                byte[] profileBytes = System.Text.Encoding.Unicode.GetBytes("original\0ignored");
                System.Runtime.InteropServices.Marshal.Copy(profileBytes, 0, IntPtr.Add(payload, 4), profileBytes.Length);
                var readProfile = typeof(PlayOnLAN.Windows.UpstreamDiscovery).GetMethod("ReadFixedProfile", nested | System.Reflection.BindingFlags.Static)!;
                Check((string?)readProfile.Invoke(null, new object[] { payload, 4 }) == "original");
                for (int i = 0; i < 256; i++) System.Runtime.InteropServices.Marshal.WriteInt16(payload, 4 + i * 2, (short)'x');
                Check(readProfile.Invoke(null, new object[] { payload, 4 }) is null);
                System.Runtime.InteropServices.Marshal.WriteInt32(payload, 560, 0);
                Check((PlayOnLAN.Core.WlanEventKind)classify.Invoke(null, new object[] { 10u, payload, 564u })! == PlayOnLAN.Core.WlanEventKind.ConnectionCompleted);
                System.Runtime.InteropServices.Marshal.WriteInt32(payload, 560, 1);
                Check((PlayOnLAN.Core.WlanEventKind)classify.Invoke(null, new object[] { 10u, payload, 564u })! == PlayOnLAN.Core.WlanEventKind.ConnectionFailed);
                Check((PlayOnLAN.Core.WlanEventKind)classify.Invoke(null, new object[] { 10u, payload, 563u })! == PlayOnLAN.Core.WlanEventKind.ConnectionFailed);
                Check((PlayOnLAN.Core.WlanEventKind)classify.Invoke(null, new object[] { 11u, IntPtr.Zero, 0u })! == PlayOnLAN.Core.WlanEventKind.ConnectionAttemptFailed);

                // Exercise the callback bridge without invoking the native constructor.
                var transport = (PlayOnLAN.Windows.NativeWlanTransitionTransport)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(transportType);
                var events = new List<(Guid Id, PlayOnLAN.Core.WlanEventKind Kind, string? Profile)>();
                transport.Changed += (id, kind, profile) => events.Add((id, kind, profile));
                var callback = transportType.GetMethod("OnNotification", nested | System.Reflection.BindingFlags.Instance)!;
                object packet = Activator.CreateInstance(notification)!;
                Guid adapterId = Guid.NewGuid();
                notification.GetField("Source")!.SetValue(packet, 8u);
                notification.GetField("InterfaceId")!.SetValue(packet, adapterId);
                notification.GetField("Data")!.SetValue(packet, payload);
                notification.GetField("DataSize")!.SetValue(packet, 564u);
                System.Runtime.InteropServices.Marshal.Copy(new byte[564], 0, payload, 564);
                System.Runtime.InteropServices.Marshal.Copy(profileBytes, 0, IntPtr.Add(payload, 4), profileBytes.Length);
                notification.GetField("Code")!.SetValue(packet, 21u);
                callback.Invoke(transport, new object[] { packet, IntPtr.Zero });
                Check(events.Count == 1 && events[0] == (adapterId, PlayOnLAN.Core.WlanEventKind.Disconnected, "original"));
                notification.GetField("Code")!.SetValue(packet, 10u);
                callback.Invoke(transport, new object[] { packet, IntPtr.Zero });
                Check(events.Count == 2 && events[1] == (adapterId, PlayOnLAN.Core.WlanEventKind.ConnectionCompleted, "original"));
                System.Runtime.InteropServices.Marshal.WriteInt32(payload, 560, 1);
                callback.Invoke(transport, new object[] { packet, IntPtr.Zero });
                Check(events.Count == 3 && events[2] == (adapterId, PlayOnLAN.Core.WlanEventKind.ConnectionFailed, null));
                notification.GetField("Code")!.SetValue(packet, 21u);
                notification.GetField("DataSize")!.SetValue(packet, 0u);
                callback.Invoke(transport, new object[] { packet, IntPtr.Zero });
                Check(events.Count == 4 && events[3] == (adapterId, PlayOnLAN.Core.WlanEventKind.Disconnected, null));
                notification.GetField("Source")!.SetValue(packet, 16u);
                callback.Invoke(transport, new object[] { packet, IntPtr.Zero });
                Check(events.Count == 4);
            }
            finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(payload); }
        }
        // No window is shown and RealMode is left unchecked throughout.
        RunSettingsTests();
        RunQrTests();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var localPathCheck = typeof(PlayOnLAN.Windows.StreamingHostDiscovery).GetMethod("IsLocalNonReparsePath", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        Check(!(bool)localPathCheck.Invoke(null, new object[] { @"\\example.invalid\share\sunshine.exe" })!);
        Check(!(bool)localPathCheck.Invoke(null, new object[] { @"relative\sunshine.exe" })!);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        try { new PlayOnLAN.Windows.WirelessDiagnostics().Capture(Array.Empty<string>(), cancelled.Token); throw new InvalidOperationException("Cancellation ignored"); }
        catch (OperationCanceledException) { }
        DesktopUpstream? dedicated = null;
        bool delayDedicated = true;
        var preparationResult = PlayOnLAN.Core.UpstreamPreparation.AlreadyOffline;
        bool blockFactory = false;
        using var factoryEntered = new ManualResetEventSlim();
        using var factoryContinue = new ManualResetEventSlim();
        var window = new MainWindow((_, _) => throw new System.IO.IOException("private diagnostic failure"), () => new PlayOnLAN.Windows.StreamingHostSnapshot(
            new[] { new PlayOnLAN.Core.HostStatus(PlayOnLAN.Core.HostKind.Apollo, PlayOnLAN.Core.HostPresence.Running, "test-version") }, "Unknown", true,
            new[] { new PlayOnLAN.Core.DeclaredRunningHost(PlayOnLAN.Core.HostKind.Apollo, "test-version") }),
            () => new PlayOnLAN.Core.UpstreamObservation(PlayOnLAN.Core.UpstreamAvailability.Connected, null, "Synthetic network"),
            isSimulation => { Check(isSimulation); if (blockFactory) { factoryEntered.Set(); if (!factoryContinue.Wait(TimeSpan.FromSeconds(3))) throw new TimeoutException(); } dedicated = new DesktopUpstream(); if (!delayDedicated) dedicated.Complete(preparationResult); return dedicated; });
        var mode = Find<CheckBox>(window, "RealMode");
        var name = Find<TextBox>(window, "NetworkName");
        var masked = Find<PasswordBox>(window, "MaskedPassword");
        var visible = Find<TextBox>(window, "VisiblePassword");
        var reveal = Find<Button>(window, "RevealButton");
        var action = Find<Button>(window, "ActionButton");
        var qrButton = Find<Button>(window, "WifiQrButton");
        Check(!qrButton.IsEnabled);
        var network = Find<TextBlock>(window, "NetworkStatus");
        var refresh = Find<Button>(window, "DiagnosticsRefresh");
        var diagnosticText = Find<TextBlock>(window, "DiagnosticsText");
        var band = Find<TextBlock>(window, "BandStatus");
        var policy = Find<ComboBox>(window, "ConnectionPolicy");
        var manualReconnect = Find<CheckBox>(window, "ManualReconnection");
        Check(policy.SelectedIndex == 0);
        Check(manualReconnect.IsChecked != true);
        string? copied = null;
        typeof(MainWindow).GetField("copyToClipboard", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(window, (Action<string>)(value => copied = value));
        Click(Find<Button>(window, "CopyIpButton"));
        Check(copied is null);
        Click(Find<Button>(window, "SettingsNavigation"));
        Check(Find<ScrollViewer>(window, "SettingsScroll").Visibility == Visibility.Visible && action.Visibility == Visibility.Collapsed);
        Click(Find<Button>(window, "DiagnosticsNavigation"));
        Check(Find<ScrollViewer>(window, "DiagnosticsScroll").Visibility == Visibility.Visible);
        Click(Find<Button>(window, "HomeNavigation"));
        Check(Find<ScrollViewer>(window, "HomeScroll").Visibility == Visibility.Visible && action.Visibility == Visibility.Visible);
        var hostRefresh = Find<Button>(window, "HostRefresh");
        var hostStatus = Find<TextBlock>(window, "HostStatusLabel");
        Click(hostRefresh);
        WaitUntil(() => hostRefresh.IsEnabled && hostStatus.Text.Contains("Apollo location: running", StringComparison.Ordinal));
        Check(hostStatus.Text.Contains("readiness and streaming: unknown", StringComparison.Ordinal));
        Check(hostStatus.Text.Contains("outside those locations", StringComparison.Ordinal));
        Check(hostStatus.Text.Contains("metadata declares Apollo (test-version); publisher identity is unverified", StringComparison.Ordinal));
        var upstreamRefresh = Find<Button>(window, "UpstreamRefresh");
        var upstreamStatus = Find<TextBlock>(window, "UpstreamStatusLabel");
        Click(upstreamRefresh);
        WaitUntil(() => upstreamRefresh.IsEnabled && upstreamStatus.Text.Contains("Synthetic network", StringComparison.Ordinal));
        Check(mode.IsChecked != true && masked.Password.Length == 8);
        name.Text = "Simulation Test";
        masked.Password = "TestPassword9";
        for (int i = 0; i < 2; i++)
        {
            Check(mode.IsChecked != true);
            Click(action);
            Check(name.IsReadOnly && !masked.IsEnabled && visible.IsReadOnly && reveal.IsEnabled && !mode.IsEnabled);
            WaitUntil(() => network.Text == "Active");
            Check(qrButton.IsEnabled);
            Click(Find<Button>(window, "CopyPasswordButton"));
            Check(copied == "TestPassword9");
            if (i == 0)
            {
                Click(refresh);
                WaitUntil(() => refresh.IsEnabled && diagnosticText.Text.StartsWith("Diagnostics unavailable", StringComparison.Ordinal));
                Check(network.Text == "Active" && band.Text == "Unknown" && !diagnosticText.Text.Contains("private diagnostic failure", StringComparison.Ordinal));
            }
            Click(reveal);
            Check(visible.Visibility == Visibility.Visible && visible.IsReadOnly && visible.Text == "TestPassword9");
            if (i == 0) { Click(reveal); Check(visible.Visibility == Visibility.Collapsed && visible.Text.Length == 0); }
            Click(action);
            WaitUntil(() => action.IsEnabled && !name.IsReadOnly);
            Check(visible.Visibility == Visibility.Collapsed && visible.Text.Length == 0);
            Check(masked.IsEnabled && !visible.IsReadOnly && mode.IsEnabled);
            Check(name.Text == "Simulation Test" && masked.Password == "TestPassword9");
            Check(network.Text == "Not running");
            Check(!qrButton.IsEnabled);
        }
        policy.SelectedIndex = 1;
        Click(action);
        WaitUntil(() => dedicated is not null && dedicated.Entered && action.IsEnabled);
        Check(!policy.IsEnabled && name.IsReadOnly && !masked.IsEnabled && reveal.IsEnabled);
        Check(!qrButton.IsEnabled);
        Click(action);
        dedicated!.Complete();
        WaitUntil(() => action.IsEnabled && policy.IsEnabled && !name.IsReadOnly);
        Check(dedicated.Restores == 0 && network.Text == "Not running");
        delayDedicated = false;
        Action? staleHandler = null;
        for (int i = 0; i < 2; i++)
        {
            Click(action);
            WaitUntil(() => network.Text == "Active");
            Check(!policy.IsEnabled && name.IsReadOnly);
            if (i == 1) staleHandler = (Action)typeof(MainWindow).GetField("sessionChanged", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window)!;
            Click(action);
            WaitUntil(() => action.IsEnabled && policy.IsEnabled && network.Text == "Not running");
        }
        preparationResult = PlayOnLAN.Core.UpstreamPreparation.Failed;
        Click(action);
        var description = Find<TextBlock>(window, "StateDescription");
        WaitUntil(() => policy.IsEnabled && description.Text.Contains("Disconnect Wi-Fi manually", StringComparison.Ordinal));
        Check(action.IsEnabled && network.Text == "Not running");
        bool failedMessageDrained = false;
        window.Dispatcher.BeginInvoke(() => failedMessageDrained = true);
        WaitUntil(() => failedMessageDrained);
        Check(description.Text.Contains("Disconnect Wi-Fi manually", StringComparison.Ordinal) && policy.SelectedIndex == 1);
        Check(Find<TextBlock>(window, "ModeLabel").Text.Contains("SIMULATION", StringComparison.Ordinal));
        preparationResult = PlayOnLAN.Core.UpstreamPreparation.AlreadyOffline;
        var profileRefresh = Find<Button>(window, "RefreshSavedProfiles");
        var savedProfiles = Find<ComboBox>(window, "SavedProfiles");
        Click(profileRefresh);
        WaitUntil(() => profileRefresh.IsEnabled && savedProfiles.Items.Count == 1);
        Check(((PlayOnLAN.Windows.SavedWlanProfile)savedProfiles.Items[0]).ProfileName == "Simulated profile");
        savedProfiles.SelectedIndex = 0;
        Click(action);
        WaitUntil(() => network.Text == "Active");
        Check(!savedProfiles.IsEnabled && !profileRefresh.IsEnabled);
        Click(action);
        WaitUntil(() => action.IsEnabled && savedProfiles.IsEnabled && profileRefresh.IsEnabled);
        savedProfiles.SelectedIndex = 0;
        manualReconnect.IsChecked = true;
        Check(savedProfiles.SelectedItem is null && !savedProfiles.IsEnabled && !profileRefresh.IsEnabled);
        preparationResult = PlayOnLAN.Core.UpstreamPreparation.Disconnected;
        Click(action);
        WaitUntil(() => network.Text == "Active");
        Check(!manualReconnect.IsEnabled && !savedProfiles.IsEnabled && !profileRefresh.IsEnabled);
        dedicated!.Restoration = PlayOnLAN.Core.UpstreamRestoration.ManualReconnectionRequired;
        Click(action);
        WaitUntil(() => action.IsEnabled && manualReconnect.IsEnabled && network.Text == "Not running");
        Check(description.Text.Contains("reconnect manually", StringComparison.OrdinalIgnoreCase));
        manualReconnect.IsChecked = false;
        Check(savedProfiles.IsEnabled && profileRefresh.IsEnabled);
        preparationResult = PlayOnLAN.Core.UpstreamPreparation.AlreadyOffline;
        savedProfiles.SelectedIndex = -1;
        bool windowClosed = false;
        window.Closed += (_, _) => windowClosed = true;
        blockFactory = true;
        Click(action);
        WaitUntil(() => factoryEntered.IsSet);
        staleHandler!();
        bool dispatcherDrained = false;
        window.Dispatcher.BeginInvoke(() => dispatcherDrained = true);
        WaitUntil(() => dispatcherDrained);
        Check(!policy.IsEnabled && action.IsEnabled);
        Click(action);
        Check(!policy.IsEnabled && !action.IsEnabled);
        factoryContinue.Set();
        WaitUntil(() => action.IsEnabled && policy.IsEnabled && network.Text == "Not running");
        Check(dedicated is not null && !dedicated.Entered && dedicated.Closed);
        blockFactory = false;
        Click(action);
        WaitUntil(() => network.Text == "Active");
        window.Close();
        WaitUntil(() => windowClosed);
        var unknown = PlayOnLAN.Core.Observation<string>.Create(PlayOnLAN.Core.ObservationState.Unknown, null, "test");
        var observedBand = PlayOnLAN.Core.Observation<string>.Create(PlayOnLAN.Core.ObservationState.Observed, "synthetic band", "test only");
        var synthetic = new PlayOnLAN.Core.WirelessSnapshot(unknown, unknown, unknown, observedBand, unknown, unknown, unknown, unknown, unknown, unknown, unknown, unknown, unknown, unknown, unknown, Array.Empty<PlayOnLAN.Core.WirelessCapability>());
        var presentationWindow = new MainWindow((_, _) => synthetic);
        var presentationAction = Find<Button>(presentationWindow, "ActionButton");
        var presentationRefresh = Find<Button>(presentationWindow, "DiagnosticsRefresh");
        var presentationBand = Find<TextBlock>(presentationWindow, "BandStatus");
        var presentationNetwork = Find<TextBlock>(presentationWindow, "NetworkStatus");
        Click(presentationAction);
        WaitUntil(() => presentationNetwork.Text == "Active");
        Click(presentationRefresh);
        WaitUntil(() => presentationRefresh.IsEnabled && presentationBand.Text == "synthetic band");
        Click(presentationAction);
        WaitUntil(() => presentationAction.IsEnabled && presentationNetwork.Text == "Not running");
        Check(presentationBand.Text == "Unknown");
        presentationWindow.Close();
        var failedPlatformWindow = new MainWindow((_, _) => synthetic,
            () => new PlayOnLAN.Windows.StreamingHostSnapshot(Array.Empty<PlayOnLAN.Core.HostStatus>(), "Unknown"),
            () => new PlayOnLAN.Core.UpstreamObservation(PlayOnLAN.Core.UpstreamAvailability.Unavailable, null),
            createSessionPlatform: isSimulation => { Check(isSimulation); throw new InvalidOperationException("private platform failure"); });
        var failedAction = Find<Button>(failedPlatformWindow, "ActionButton");
        var failedName = Find<TextBox>(failedPlatformWindow, "NetworkName");
        var failedPassword = Find<PasswordBox>(failedPlatformWindow, "MaskedPassword");
        var failedPolicy = Find<ComboBox>(failedPlatformWindow, "ConnectionPolicy");
        var failedDescription = Find<TextBlock>(failedPlatformWindow, "StateDescription");
        Click(failedAction);
        WaitUntil(() => failedAction.IsEnabled && failedDescription.Text.StartsWith("Could not prepare Gaming Mode", StringComparison.Ordinal));
        Check(!failedName.IsReadOnly && failedPassword.IsEnabled && failedPolicy.IsEnabled && !failedDescription.Text.Contains("private platform failure", StringComparison.Ordinal));
        failedPlatformWindow.Close();
        bool platformInvoked = false;
        var consentWindow = new MainWindow((_, _) => synthetic,
            () => new PlayOnLAN.Windows.StreamingHostSnapshot(Array.Empty<PlayOnLAN.Core.HostStatus>(), "Unknown"),
            () => new PlayOnLAN.Core.UpstreamObservation(PlayOnLAN.Core.UpstreamAvailability.Unavailable, null),
            createSessionPlatform: _ => { platformInvoked = true; throw new InvalidOperationException(); });
        const System.Reflection.BindingFlags privateInstance = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        typeof(MainWindow).GetField("productMode", privateInstance)!.SetValue(consentWindow, true);
        string? consentText = null;
        typeof(MainWindow).GetField("confirmRealStart", privateInstance)!.SetValue(consentWindow, (Func<string, bool>)(message => { consentText = message; return false; }));
        Find<CheckBox>(consentWindow, "RealMode").IsChecked = true;
        Find<ComboBox>(consentWindow, "ConnectionPolicy").SelectedIndex = 1;
        Find<CheckBox>(consentWindow, "ManualReconnection").IsChecked = true;
        Click(Find<Button>(consentWindow, "ActionButton"));
        Check(!platformInvoked && Find<Button>(consentWindow, "ActionButton").IsEnabled);
        Check(consentText is not null && consentText.Contains("disconnect upstream Wi-Fi", StringComparison.Ordinal) && consentText.Contains("will not reconnect", StringComparison.Ordinal) && consentText.Contains("cancelled or fails", StringComparison.Ordinal));
        var ownershipName = @"Local\PlayOnLAN.Test." + Guid.NewGuid().ToString("N");
        var acquire = typeof(MainWindow).GetMethod("AcquireSessionOwnership", privateInstance)!;
        var release = typeof(MainWindow).GetMethod("ReleaseSessionOwnership", privateInstance)!;
        Check((bool)acquire.Invoke(window, new object?[] { ownershipName })!);
        Check(!Task.Run(() => (bool)acquire.Invoke(consentWindow, new object?[] { ownershipName })!).GetAwaiter().GetResult());
        release.Invoke(window, null);
        Check(Task.Run(() => { bool owned = (bool)acquire.Invoke(consentWindow, new object?[] { ownershipName })!; if (owned) release.Invoke(consentWindow, null); return owned; }).GetAwaiter().GetResult());
        typeof(MainWindow).GetField("productMode", privateInstance)!.SetValue(consentWindow, false);
        consentWindow.Close();
        var cleanupFailureWindow = new MainWindow((_, _) => synthetic,
            () => new PlayOnLAN.Windows.StreamingHostSnapshot(Array.Empty<PlayOnLAN.Core.HostStatus>(), "Unknown"),
            () => throw new PlayOnLAN.Core.UpstreamCleanupException());
        var cleanupRefresh = Find<Button>(cleanupFailureWindow, "UpstreamRefresh");
        var cleanupStatus = Find<TextBlock>(cleanupFailureWindow, "UpstreamStatusLabel");
        var cleanupAction = Find<Button>(cleanupFailureWindow, "ActionButton");
        var cleanupNetwork = Find<TextBlock>(cleanupFailureWindow, "NetworkStatus");
        Click(cleanupAction);
        WaitUntil(() => cleanupNetwork.Text == "Active");
        Click(cleanupRefresh);
        WaitUntil(() => cleanupRefresh.IsEnabled && cleanupStatus.Text.Contains("cleanup could not be confirmed", StringComparison.Ordinal));
        Check(cleanupAction.IsEnabled && cleanupNetwork.Text == "Active");
        Click(cleanupAction);
        WaitUntil(() => cleanupAction.IsEnabled && cleanupNetwork.Text == "Not running");
        cleanupFailureWindow.Close();
        var failedRestore = new DesktopUpstream { Restoration = PlayOnLAN.Core.UpstreamRestoration.Failed };
        failedRestore.Complete(PlayOnLAN.Core.UpstreamPreparation.Disconnected);
        var recoveryWindow = new MainWindow((_, _) => synthetic,
            () => new PlayOnLAN.Windows.StreamingHostSnapshot(Array.Empty<PlayOnLAN.Core.HostStatus>(), "Unknown"),
            () => new PlayOnLAN.Core.UpstreamObservation(PlayOnLAN.Core.UpstreamAvailability.Unavailable, null),
            isSimulation => { Check(isSimulation); return failedRestore; });
        var recoveryPolicy = Find<ComboBox>(recoveryWindow, "ConnectionPolicy");
        var recoveryAction = Find<Button>(recoveryWindow, "ActionButton");
        var recoveryNetwork = Find<TextBlock>(recoveryWindow, "NetworkStatus");
        var recoveryState = Find<TextBlock>(recoveryWindow, "StateLabel");
        var recoveryDetails = Find<TextBlock>(recoveryWindow, "PreparationStatus");
        recoveryPolicy.SelectedIndex = 1;
        Click(recoveryAction);
        WaitUntil(() => recoveryNetwork.Text == "Active");
        Click(recoveryAction);
        WaitUntil(() => recoveryState.Text.StartsWith("Recovery required", StringComparison.Ordinal));
        Check(!recoveryPolicy.IsEnabled && !recoveryAction.IsEnabled && recoveryDetails.Text.Contains("restoration failed", StringComparison.Ordinal));
        // The never-shown simulation window has no native resources after shutdown.
        // Avoid opening its interactive recovery message during an automated test.
        Console.WriteLine("PASS desktop simulation: WLAN callback decoding, policy, cancellation, failure and recovery, host and diagnostic binding, credential locking, reveal and repeated sessions");
        return 0;
    }
    catch (Exception error)
    {
        Console.Error.WriteLine($"FAIL desktop simulation: {error.GetType().Name} (0x{error.HResult:X8}, native {(error is System.ComponentModel.Win32Exception win32 ? win32.NativeErrorCode : 0)})");
        return 1;
    }
}

sealed class DesktopUpstream : PlayOnLAN.Core.IUpstreamControl
{
    private readonly TaskCompletionSource<PlayOnLAN.Core.UpstreamPreparation> pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public volatile bool Entered;
    public volatile bool Closed;
    public int Restores;
    public PlayOnLAN.Core.UpstreamRestoration Restoration = PlayOnLAN.Core.UpstreamRestoration.Restored;
    public Task<PlayOnLAN.Core.UpstreamPreparation> DisconnectAsync(CancellationToken cancellationToken) { Entered = true; return pending.Task; }
    public Task<PlayOnLAN.Core.UpstreamRestoration> RestoreAsync(CancellationToken cancellationToken) { Restores++; return Task.FromResult(Restoration); }
    public Task CloseAsync() { Closed = true; return Task.CompletedTask; }
    public void Complete(PlayOnLAN.Core.UpstreamPreparation result = PlayOnLAN.Core.UpstreamPreparation.AlreadyOffline) => pending.TrySetResult(result);
}
static void RunSettingsTests()
{
    string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "PlayOnLAN-tests-" + Guid.NewGuid().ToString("N"));
    try
    {
        var protector = new TestProtector();
        var store = new DesktopSettingsStore(directory, protector);
        Check(store.Load().NetworkName == "PlayOnLAN");
        var settings = new DesktopSettings { NetworkName = "Test network", Dedicated = true, RememberPassword = false, CloseBehavior = "Hide" };
        const string password = "SyntheticTest9!";
        store.Save(settings, password);
        Check(store.Load().NetworkName == settings.NetworkName && store.Load().Dedicated && store.Load().CloseBehavior == "Hide");
        Check(!System.IO.File.Exists(System.IO.Path.Combine(directory, "password.dat")));
        Check(!System.IO.File.ReadAllText(System.IO.Path.Combine(directory, "settings.json")).Contains(password, StringComparison.Ordinal));
        settings.RememberPassword = true;
        store.Save(settings, password);
        var protectedBytes = System.IO.File.ReadAllBytes(System.IO.Path.Combine(directory, "password.dat"));
        Check(!System.Text.Encoding.UTF8.GetString(protectedBytes).Contains(password, StringComparison.Ordinal));
        Check(store.LoadPassword(store.Load()) == password);
        store.ForgetPassword();
        Check(store.LoadPassword(store.Load()) is null);
        var failing = new DesktopSettingsStore(directory, new FailingProtector());
        try { failing.Save(settings, password); throw new InvalidOperationException("Protection failure was ignored"); }
        catch (System.Security.Cryptography.CryptographicException) { }
        Check(!System.IO.File.Exists(System.IO.Path.Combine(directory, "password.dat")));
        System.IO.File.WriteAllText(System.IO.Path.Combine(directory, "settings.json"), "{bad json");
        Check(store.Load().NetworkName == "PlayOnLAN");
        try
        {
            byte[] clear = System.Text.Encoding.UTF8.GetBytes(password);
            byte[] encrypted = new CurrentUserPasswordProtector().Protect(clear);
            Check(System.Text.Encoding.UTF8.GetString(new CurrentUserPasswordProtector().Unprotect(encrypted)) == password);
            Console.WriteLine("PASS Windows DPAPI current-user roundtrip");
        }
        catch (System.ComponentModel.Win32Exception error) { Console.WriteLine($"SKIP Windows DPAPI current-user roundtrip: native error {error.NativeErrorCode}"); }
        Console.WriteLine("PASS desktop settings: isolated defaults, roundtrip, opt-in, forget, corruption and protection failure");
    }
    finally { if (System.IO.Directory.Exists(directory)) System.IO.Directory.Delete(directory, true); }
}
static void RunQrTests()
{
    const string ssid = "测试\";,:\\Net";
    const string password = "p\"\\;,:word9";
    string payload = WifiQrCode.CreatePayload(ssid, password);
    Check(payload == "WIFI:T:WPA;S:测试\\\"\\;\\,\\:\\\\Net;P:p\\\"\\\\\\;\\,\\:word9;;");
    Check(WifiQrCode.CreatePayload("ABCD", "12345678") == "WIFI:T:WPA;S:\"ABCD\";P:\"12345678\";;");
    Check(WifiQrCode.CreatePayload("ABCD", password).StartsWith("WIFI:T:WPA;S:\"ABCD\";", StringComparison.Ordinal));
    try { WifiQrCode.CreatePayload("", password); throw new InvalidOperationException("Invalid SSID accepted"); } catch (ArgumentException) { }
    try { WifiQrCode.CreatePayload("Test", "short"); throw new InvalidOperationException("Invalid password accepted"); } catch (ArgumentException) { }
    var image = WifiQrCode.CreateImage(ssid, password);
    Check(image.PixelWidth > 0 && image.PixelWidth == image.PixelHeight);
    var pixels = new System.Windows.Media.Imaging.FormatConvertedBitmap(image, System.Windows.Media.PixelFormats.Bgra32, null, 0);
    var bytes = new byte[pixels.PixelWidth * pixels.PixelHeight * 4];
    pixels.CopyPixels(bytes, pixels.PixelWidth * 4, 0);
    Check(bytes[0] == 255 && bytes[1] == 255 && bytes[2] == 255);
    const int quietPixels = 32; // Four QR modules at eight pixels per module.
    for (int y = 0; y < pixels.PixelHeight; y++)
        for (int x = 0; x < pixels.PixelWidth; x++)
            if (x < quietPixels || y < quietPixels || x >= pixels.PixelWidth - quietPixels || y >= pixels.PixelHeight - quietPixels)
            {
                int pixel = (y * pixels.PixelWidth + x) * 4;
                Check(bytes[pixel] == 255 && bytes[pixel + 1] == 255 && bytes[pixel + 2] == 255);
            }
    Check(Enumerable.Range(0, pixels.PixelWidth * pixels.PixelHeight).Any(i => bytes[i * 4] == 0 && bytes[i * 4 + 1] == 0 && bytes[i * 4 + 2] == 0));
    Console.WriteLine("PASS Wi-Fi QR: Unicode, reserved characters, hexadecimal fields, invalid settings and in-memory black/white image");
}
sealed class FailingProtector : IPasswordProtector
{
    public byte[] Protect(byte[] value) => throw new System.Security.Cryptography.CryptographicException();
    public byte[] Unprotect(byte[] value) => throw new System.Security.Cryptography.CryptographicException();
}
sealed class TestProtector : IPasswordProtector
{
    public byte[] Protect(byte[] value) => value.Select(b => (byte)(b ^ 0xA5)).ToArray();
    public byte[] Unprotect(byte[] value) => Protect(value);
}
sealed class VisualPlatform : PlayOnLAN.Core.ISessionPlatform
{
    public event Action<PlayOnLAN.Core.PublisherStatus, string>? PublisherChanged;
    public event Action<Func<Task<PlayOnLAN.Core.SessionClient?>>, Action>? ClientRequested;
    public void Start(string name, string password) => PublisherChanged?.Invoke(PlayOnLAN.Core.PublisherStatus.Started, "Success");
    public void Stop() => PublisherChanged?.Invoke(PlayOnLAN.Core.PublisherStatus.Stopped, "Success");
    public void DetachClientHandler() { }
    public void DetachPublisherHandler() { }
    public void Connect() => ClientRequested?.Invoke(() => Task.FromResult<PlayOnLAN.Core.SessionClient?>(new(new System.IO.MemoryStream(), new[] { "192.0.2.1" })), () => { });
    public void Abort() => PublisherChanged?.Invoke(PlayOnLAN.Core.PublisherStatus.Aborted, "Success");
}
static int RunMemoryProbe()
{
    SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
    var window = new MainWindow();
    var action = Find<Button>(window, "ActionButton");
    var mode = Find<CheckBox>(window, "RealMode");
    var network = Find<TextBlock>(window, "NetworkStatus");
    using var process = Process.GetCurrentProcess();
    void Snapshot(int cycles)
    {
        process.Refresh();
        Console.WriteLine($"cycles={cycles} managed_bytes={GC.GetTotalMemory(false)} heap_size_bytes={GC.GetGCMemoryInfo().HeapSizeBytes} allocated_bytes={GC.GetTotalAllocatedBytes(true)} private_committed_bytes={process.PrivateMemorySize64} total_working_set_bytes={process.WorkingSet64} active_timers={System.Threading.Timer.ActiveCount}");
    }
    Snapshot(0);
    for (int i = 1; i <= 100; i++)
    {
        Check(mode.IsChecked != true);
        Click(action);
        WaitUntil(() => network.Text == "Active");
        Click(action);
        WaitUntil(() => action.IsEnabled && network.Text == "Not running");
        if (i is 1 or 25 or 100) Snapshot(i);
    }
    window.Close();
    return 0;
}
static int VerifyLayout(string directory)
{
    System.IO.Directory.CreateDirectory(directory);
    var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
    var window = new MainWindow();
    window.Show();
    var home = Find<ScrollViewer>(window, "HomeScroll");
    var description = Find<TextBlock>(window, "StateDescription");
    var status = Find<TextBlock>(window, "StateLabel");
    var prep = Find<TextBlock>(window, "PreparationStatus");
    Find<TextBlock>(window, "HomeHostStatus").Text = "Streaming host: Apollo identity unavailable, Sunshine identity unavailable; readiness unknown";
    var states = new (string Name, string Label, string Description, string Preparation)[]
    {
        ("normal", "Normal mode", "Ready when you are.", "Network preparation: not started"),
        ("preparing", "Preparing network (simulated)", "Network publisher is not ready yet.", "Network preparation/restoration: Preparing upstream Wi-Fi"),
        ("waiting", "Waiting for a client (simulated)", "Network publisher is active.", "Network preparation/restoration: Upstream Wi-Fi disconnected"),
        ("connected", "Client connected (simulated)", "Network publisher is active.", "Network preparation/restoration: Upstream Wi-Fi disconnected"),
        ("stopping", "Stopping network (simulated)", "Network publisher is active.", "Network preparation/restoration: Upstream Wi-Fi disconnected"),
        ("restoring", "Stopping network (simulated)", "Network publisher has stopped.", "Network preparation/restoration: Restoring upstream Wi-Fi"),
        ("manual", "Dedicated Gaming not started", "Disconnect Wi-Fi manually in Windows and retry, or select Keep Internet Connection. PlayOnLAN did not change Wi-Fi.", "Network preparation/restoration: Upstream Wi-Fi requires manual preparation"),
        ("recovery", "Recovery required (simulated)", "The network stopped unexpectedly or cleanup could not be confirmed. Check Wi-Fi in Windows Settings.", "Network preparation/restoration: Upstream restoration uncertain; reconnect manually")
    };
    System.Windows.Media.Visual root = window;
    while (System.Windows.Media.VisualTreeHelper.GetParent(root) is System.Windows.Media.Visual parent) root = parent;
    var originalDpi = System.Windows.Media.VisualTreeHelper.GetDpi(root);
    foreach (int dpi in new[] { 96, 120, 144 })
    {
        System.Windows.Media.VisualTreeHelper.SetRootDpi(root, new DpiScale(dpi / 96d, dpi / 96d));
        Check(Math.Abs(System.Windows.Media.VisualTreeHelper.GetDpi(window).DpiScaleX - dpi / 96d) < 0.001);
        foreach (var size in new[] { (Width: 590d, Height: 780d), (Width: 520d, Height: 750d) })
        {
            window.Width = size.Width; window.Height = size.Height;
            foreach (var state in states)
            {
                status.Text = state.Label; description.Text = state.Description; prep.Text = state.Preparation;
                Find<TextBlock>(window, "HostIp").Text = state.Name == "connected" ? "192.168.137.1, fe80::1234:5678:9abc:def0" : "Unknown";
                Find<TextBlock>(window, "ClientCount").Text = state.Name == "connected" ? "1 connected" : "Unknown";
                window.UpdateLayout();
                Console.WriteLine($"{dpi} DPI {size.Width}x{size.Height} {state.Name}: extent={home.ExtentHeight:F1}, viewport={home.ViewportHeight:F1}, scrollable={home.ScrollableHeight:F1}, horizontal={home.ScrollableWidth:F1}");
                Check(home.ScrollableHeight < 0.5 && home.ScrollableWidth < 0.5);
                Check(home.ComputedVerticalScrollBarVisibility != Visibility.Visible);
                var fixedHeader = Find<Grid>(window, "HeaderPanel");
                var fixedFooter = Find<StackPanel>(window, "FooterPanel");
                Check(fixedHeader.TransformToAncestor(window).TransformBounds(new Rect(fixedHeader.RenderSize)).Top >= 0);
                Check(fixedFooter.TransformToAncestor(window).TransformBounds(new Rect(fixedFooter.RenderSize)).Bottom <= window.ActualHeight);
                var target = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth * dpi / 96), (int)Math.Ceiling(window.ActualHeight * dpi / 96), dpi, dpi, System.Windows.Media.PixelFormats.Pbgra32);
                target.Render(window);
                if (state.Name == "recovery") { var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder(); encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(target)); using var file = System.IO.File.Create(System.IO.Path.Combine(directory, $"recovery-{size.Width}-{dpi}.png")); encoder.Save(file); }
            }
        }
    }
    System.Windows.Media.VisualTreeHelper.SetRootDpi(root, originalDpi); window.UpdateLayout();
    var minMethod = typeof(MainWindow).GetMethod("MinimumForWorkArea", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    Check((Size)minMethod.Invoke(null, new object[] { new Size(480, 600) })! == new Size(480, 600));
    double contentWidth = Find<StackPanel>(window, "HomeView").ActualWidth;
    window.MinHeight = 600; window.Height = 600; window.UpdateLayout();
    Check(home.ScrollableHeight > 0 && home.ComputedVerticalScrollBarVisibility == Visibility.Visible);
    Check(Math.Abs(contentWidth - Find<StackPanel>(window, "HomeView").ActualWidth) < 0.5);
    var bar = (System.Windows.Controls.Primitives.ScrollBar)home.Template.FindName("PART_VerticalScrollBar", home);
    bar.ApplyTemplate();
    var track = (System.Windows.Controls.Primitives.Track)bar.Template.FindName("PART_Track", bar);
    Check(Math.Abs(bar.ActualWidth - 18) < 0.5 && track.Thumb is not null);
    track.Thumb!.ApplyTemplate();
    var thumbVisual = (Border)track.Thumb.Template.FindName("ThumbVisual", track.Thumb);
    Check(Math.Abs(thumbVisual.Width - 7) < 0.5 && ((System.Windows.Media.SolidColorBrush)thumbVisual.Background).Color == System.Windows.Media.Color.FromRgb(0x4B, 0x55, 0x63));
    Check(System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(bar) is System.Windows.Automation.Peers.ScrollBarAutomationPeer);
    home.ScrollToVerticalOffset(30); WaitUntil(() => home.VerticalOffset > 0);
    home.ScrollToVerticalOffset(0); WaitUntil(() => home.VerticalOffset == 0);
    var wheel = new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, -120) { RoutedEvent = System.Windows.Input.Mouse.MouseWheelEvent };
    home.RaiseEvent(wheel); WaitUntil(() => home.VerticalOffset > 0);
    home.ScrollToVerticalOffset(0); WaitUntil(() => home.VerticalOffset == 0);
    var key = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(home), Environment.TickCount, System.Windows.Input.Key.PageDown) { RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent };
    home.RaiseEvent(key); WaitUntil(() => home.VerticalOffset > 0);
    home.ScrollToVerticalOffset(0); window.UpdateLayout();
    System.Windows.Controls.Primitives.ScrollBar.PageDownCommand.Execute(null, bar); WaitUntil(() => home.VerticalOffset > 0);
    home.ScrollToVerticalOffset(0); window.UpdateLayout();
    track.Thumb!.RaiseEvent(new System.Windows.Controls.Primitives.DragDeltaEventArgs(0, 20) { RoutedEvent = System.Windows.Controls.Primitives.Thumb.DragDeltaEvent });
    WaitUntil(() => home.VerticalOffset > 0);
    var header = Find<Grid>(window, "HeaderPanel");
    var footer = Find<StackPanel>(window, "FooterPanel");
    Check(header.TransformToAncestor(window).TransformBounds(new Rect(header.RenderSize)).Top >= 0);
    Check(footer.TransformToAncestor(window).TransformBounds(new Rect(footer.RenderSize)).Bottom <= window.ActualHeight);
    window.Height = 750; window.MinHeight = 750;
    Click(Find<Button>(window, "DiagnosticsNavigation"));
    Find<TextBlock>(window, "DiagnosticsText").Text = string.Join("\n", Enumerable.Repeat("Synthetic diagnostic detail", 80));
    window.UpdateLayout();
    var diagnostics = Find<ScrollViewer>(window, "DiagnosticsScroll");
    Check(diagnostics.ScrollableHeight > 0 && diagnostics.ScrollableWidth < 0.5);
    diagnostics.ScrollToVerticalOffset(120); window.UpdateLayout();
    double diagnosticsOffset = diagnostics.VerticalOffset;
    Check(diagnosticsOffset > 0);
    var settings = Find<ScrollViewer>(window, "SettingsScroll");
    Click(Find<Button>(window, "SettingsNavigation"));
    Find<TextBlock>(window, "SettingsMessage").Text = string.Join("\n", Enumerable.Repeat("Synthetic settings notice", 80));
    window.UpdateLayout();
    Check(settings.ScrollableHeight > 0 && settings.ScrollableWidth < 0.5 && settings.VerticalOffset == 0);
    settings.ScrollToVerticalOffset(60); window.UpdateLayout();
    double settingsOffset = settings.VerticalOffset;
    Click(Find<Button>(window, "DiagnosticsNavigation")); window.UpdateLayout();
    Check(Math.Abs(diagnostics.VerticalOffset - diagnosticsOffset) < 0.5);
    Click(Find<Button>(window, "SettingsNavigation")); window.UpdateLayout();
    Check(Math.Abs(settings.VerticalOffset - settingsOffset) < 0.5);
    var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
    bitmap.Render(window);
    var png = new System.Windows.Media.Imaging.PngBitmapEncoder(); png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
    using (var output = System.IO.File.Create(System.IO.Path.Combine(directory, "settings-scroll.png"))) png.Save(output);
    window.Close(); app.Shutdown();
    Console.WriteLine("PASS page offsets, scrollbar target, automation, wheel, paging, dragging and small-work-area fallback");
    return 0;
}
static int CaptureSimulation(string directory)
{
    System.IO.Directory.CreateDirectory(directory);
    var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
    SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
    var window = new MainWindow(true);
    window.Show();
    string isolatedDirectory = System.IO.Path.Combine(directory, "isolated-settings");
    var isolatedStore = new DesktopSettingsStore(isolatedDirectory, new TestProtector());
    isolatedStore.Save(new DesktopSettings { RememberPassword = true }, "SyntheticTest9!");
    typeof(MainWindow).GetField("settingsStore", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(window, isolatedStore);
    Click(Find<Button>(window, "ForgetPasswordButton"));
    Check(System.IO.File.Exists(System.IO.Path.Combine(isolatedDirectory, "password.dat")));
    void Capture(string name)
    {
        window.UpdateLayout();
        var target = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth), (int)Math.Ceiling(window.ActualHeight), 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        target.Render(window);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(target));
        using var file = System.IO.File.Create(System.IO.Path.Combine(directory, name + ".png"));
        encoder.Save(file);
    }
    Capture("normal");
    Click(Find<Button>(window, "SettingsNavigation")); Capture("settings");
    Click(Find<Button>(window, "DiagnosticsNavigation")); Capture("diagnostics");
    Click(Find<Button>(window, "HomeNavigation"));
    Click(Find<Button>(window, "ActionButton"));
    WaitUntil(() => Find<TextBlock>(window, "NetworkStatus").Text == "Active");
    var qrButton = Find<Button>(window, "WifiQrButton");
    Check(qrButton.IsEnabled);
    var qrField = typeof(MainWindow).GetField("qrWindow", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
    Check(qrField.GetValue(window) is null);
    Click(qrButton);
    var qrDialog = (WifiQrWindow)qrField.GetValue(window)!;
    Check(qrDialog.IsVisible && ((TextBlock)qrDialog.FindName("SimulationLabel")).Visibility == Visibility.Visible);
    Check(((TextBlock)qrDialog.FindName("NetworkLabel")).Text == Find<TextBox>(window, "NetworkName").Text);
    var escape = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(qrDialog), Environment.TickCount, System.Windows.Input.Key.Escape) { RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent };
    qrDialog.RaiseEvent(escape);
    Check(qrField.GetValue(window) is null && ((Image)qrDialog.FindName("QrImage")).Source is null);
    Click(qrButton);
    qrDialog = (WifiQrWindow)qrField.GetValue(window)!;
    Capture("waiting");
    Find<ComboBox>(window, "CloseBehavior").SelectedIndex = 1;
    window.Close();
    Check(!window.IsVisible);
    var notify = (System.Windows.Forms.NotifyIcon)typeof(MainWindow).GetField("tray", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window)!;
    notify.ContextMenuStrip!.Items[0].PerformClick();
    Check(window.IsVisible);
    notify.ContextMenuStrip.Items[2].PerformClick();
    WaitUntil(() => Find<TextBlock>(window, "NetworkStatus").Text == "Not running");
    Check(qrField.GetValue(window) is null && ((Image)qrDialog.FindName("QrImage")).Source is null && !qrButton.IsEnabled);
    Find<TextBox>(window, "NetworkName").Text = "Second synthetic network";
    Find<PasswordBox>(window, "MaskedPassword").Password = "AnotherTest9";
    notify.ContextMenuStrip.Items[2].PerformClick();
    WaitUntil(() => Find<TextBlock>(window, "NetworkStatus").Text == "Active");
    Click(qrButton);
    var secondQr = (WifiQrWindow)qrField.GetValue(window)!;
    Check(!ReferenceEquals(secondQr, qrDialog) && ((TextBlock)secondQr.FindName("NetworkLabel")).Text == "Second synthetic network");
    bool closed = false;
    window.Closed += (_, _) => closed = true;
    notify.ContextMenuStrip.Items[3].PerformClick();
    WaitUntil(() => closed);
    Check(qrField.GetValue(window) is null && ((Image)secondQr.FindName("QrImage")).Source is null);
    var fake = new VisualPlatform();
    window = new MainWindow((_, _) => throw new InvalidOperationException(),
        () => new PlayOnLAN.Windows.StreamingHostSnapshot(Array.Empty<PlayOnLAN.Core.HostStatus>(), "Unknown"),
        () => new PlayOnLAN.Core.UpstreamObservation(PlayOnLAN.Core.UpstreamAvailability.Unavailable, null),
        createSessionPlatform: simulated => { Check(simulated); return fake; });
    window.Show();
    Click(Find<Button>(window, "ActionButton"));
    WaitUntil(() => Find<TextBlock>(window, "NetworkStatus").Text == "Active");
    fake.Connect();
    WaitUntil(() => Find<TextBlock>(window, "ClientCount").Text == "1 connected");
    qrButton = Find<Button>(window, "WifiQrButton");
    Click(qrButton);
    var abortQr = (WifiQrWindow)qrField.GetValue(window)!;
    string? copiedEndpoint = null;
    typeof(MainWindow).GetField("copyToClipboard", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(window, (Action<string>)(value => copiedEndpoint = value));
    Click(Find<Button>(window, "CopyIpButton"));
    Check(copiedEndpoint == "192.0.2.1");
    Capture("connected");
    fake.Abort();
    WaitUntil(() => Find<TextBlock>(window, "StateLabel").Text.StartsWith("Recovery required", StringComparison.Ordinal));
    Check(qrField.GetValue(window) is null && ((Image)abortQr.FindName("QrImage")).Source is null && !qrButton.IsEnabled);
    Capture("recovery");
    // A deliberately failed synthetic publisher has no native resource; avoid an interactive recovery dialog.
    typeof(MainWindow).GetField("allowClose", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(window, true);
    window.Close();
    app.Shutdown();
    System.IO.Directory.Delete(isolatedDirectory, true);
    Console.WriteLine("PASS simulation render capture (including connected and recovery), settings isolation and tray hide/show/stop/exit");
    return 0;
}
static T Find<T>(Window window, string name) where T : class => (T)window.FindName(name);
static void Check(bool condition) { if (!condition) throw new InvalidOperationException("Assertion failed"); }
static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
static void WaitUntil(Func<bool> condition)
{
    var deadline = Stopwatch.StartNew();
    while (!condition())
    {
        if (deadline.Elapsed > TimeSpan.FromSeconds(3)) throw new TimeoutException();
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
}

}
