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
        if (args.Length == 1 && args[0] == "--privacy-observation")
        {
            var observation = new PlayOnLAN.Windows.UpstreamDiscovery().Capture();
            Console.WriteLine($"Read-only upstream state: {observation.Availability}; connected SSID: {(observation.Ssid is null ? "unavailable" : "available")}; restoration identity: unavailable");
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
        var network = Find<TextBlock>(window, "NetworkStatus");
        var refresh = Find<Button>(window, "DiagnosticsRefresh");
        var diagnosticText = Find<TextBlock>(window, "DiagnosticsText");
        var band = Find<TextBlock>(window, "BandStatus");
        var policy = Find<ComboBox>(window, "ConnectionPolicy");
        Check(policy.SelectedIndex == 0);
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
            if (i == 0)
            {
                Click(refresh);
                WaitUntil(() => refresh.IsEnabled && diagnosticText.Text.StartsWith("Diagnostics unavailable", StringComparison.Ordinal));
                Check(network.Text == "Active" && band.Text == "Unknown" && !diagnosticText.Text.Contains("private diagnostic failure", StringComparison.Ordinal));
            }
            Click(reveal);
            Check(visible.Visibility == Visibility.Visible && visible.IsReadOnly && visible.Text == "TestPassword9");
            Click(reveal);
            Check(visible.Visibility == Visibility.Collapsed && visible.Text.Length == 0);
            Click(action);
            WaitUntil(() => action.IsEnabled && !name.IsReadOnly);
            Check(masked.IsEnabled && !visible.IsReadOnly && mode.IsEnabled);
            Check(name.Text == "Simulation Test" && masked.Password == "TestPassword9");
            Check(network.Text == "Not running");
        }
        policy.SelectedIndex = 1;
        Click(action);
        WaitUntil(() => dedicated is not null && dedicated.Entered && action.IsEnabled);
        Check(!policy.IsEnabled && name.IsReadOnly && !masked.IsEnabled && reveal.IsEnabled);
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
        preparationResult = PlayOnLAN.Core.UpstreamPreparation.AlreadyOffline;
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
        Console.Error.WriteLine($"FAIL desktop simulation: {error.GetType().Name}");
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
