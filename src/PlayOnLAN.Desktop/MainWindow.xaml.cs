using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using PlayOnLAN.Core;
using PlayOnLAN.Windows;
namespace PlayOnLAN.Desktop;
public partial class MainWindow : Window
{
    private SessionEngine? session;
    private bool closing;
    private bool allowClose;
    private bool simulated = true;
    private bool passwordRevealed;
    private bool updatingPassword;
    private Action? sessionChanged;
    private CancellationTokenSource? diagnosticsCancellation;
    private string? diagnosticEndpointKey;
    private readonly Func<IReadOnlyList<string>, CancellationToken, WirelessSnapshot> captureDiagnostics;
    private readonly Func<StreamingHostSnapshot> captureHosts;
    private readonly Func<UpstreamObservation> captureUpstream;
    private readonly Func<bool, IUpstreamControl> createUpstreamControl;
    private readonly Func<bool, ISessionPlatform> createSessionPlatform;

    public MainWindow() : this((endpoints, token) => new WirelessDiagnostics().Capture(endpoints, token)) { }
    public MainWindow(Func<IReadOnlyList<string>, CancellationToken, WirelessSnapshot> captureDiagnostics)
        : this(captureDiagnostics, () => new StreamingHostDiscovery().Capture(), () => new UpstreamDiscovery().Capture()) { }
    public MainWindow(Func<IReadOnlyList<string>, CancellationToken, WirelessSnapshot> captureDiagnostics, Func<StreamingHostSnapshot> captureHosts, Func<UpstreamObservation> captureUpstream, Func<bool, IUpstreamControl>? createUpstreamControl = null, Func<bool, ISessionPlatform>? createSessionPlatform = null)
    {
        this.captureDiagnostics = captureDiagnostics;
        this.captureHosts = captureHosts;
        this.captureUpstream = captureUpstream;
        this.createUpstreamControl = createUpstreamControl ?? (isSimulation => isSimulation ? new SimulatedUpstreamControl() : new VerifiedUpstreamControl(new NativeWlanTransitionTransport()));
        this.createSessionPlatform = createSessionPlatform ?? (isSimulation => isSimulation ? new SimulatedSessionPlatform() : new WindowsSessionPlatform());
        InitializeComponent();
        MaskedPassword.Password = Credentials.Generate(true);
    }
    private async void OnSimulate(object sender, RoutedEventArgs e)
    {
        ActionButton.IsEnabled = false;
        try
        {
            if (session is null)
            {
                string networkName = NetworkName.Text;
                string password = MaskedPassword.Password;
                string? validation = NetworkSettings.Validate(networkName, password);
                if (validation is not null)
                {
                    ValidationMessage.Text = validation;
                    ActionButton.IsEnabled = true;
                    return;
                }
                ValidationMessage.Text = "";
                ClearDiagnostics();
                UpstreamStatusLabel.Text = "Upstream Wi-Fi: refresh for current status";
                SetEditingEnabled(false);
                simulated = RealMode.IsChecked != true;
                ISessionPlatform platform = createSessionPlatform(simulated);
                session = new SessionEngine(platform);
                var current = session;
                int displayPending = 0;
                sessionChanged = () =>
                {
                    if (Dispatcher.HasShutdownStarted || Interlocked.Exchange(ref displayPending, 1) != 0) return;
                    Dispatcher.BeginInvoke(() =>
                    {
                        Interlocked.Exchange(ref displayPending, 0);
                        if (!ReferenceEquals(session, current)) return;
                        if (current.State == SessionState.Normal) { _ = StopSessionAsync(); return; }
                        Display();
                    });
                };
                current.Changed += sessionChanged;
                RealMode.IsEnabled = false;
                ModeLabel.Text = simulated ? "SIMULATION - NO NETWORK CHANGES" : "REAL WI-FI DIRECT SESSION";
                if (ConnectionPolicy.SelectedIndex == 1)
                {
                    bool simulationForSession = simulated;
                    var control = new DeferredUpstreamControl(() => createUpstreamControl(simulationForSession));
                    Task preparation = current.StartDedicatedAsync(networkName, password, control);
                    Display();
                    ActionButton.IsEnabled = true;
                    await preparation;
                }
                else
                {
                    PreparationStatus.Text = "Network preparation: upstream preserved";
                    current.Start(networkName, password);
                    Display();
                }
            }
            else await StopSessionAsync();
        }
        catch (Exception error)
        {
            if (session is not null) await StopSessionAsync();
            if (session is null)
            {
                RealMode.IsEnabled = true;
                SetEditingEnabled(true);
            }
            StateDescription.Text = $"Could not prepare Gaming Mode ({error.GetType().Name}). Check Wi-Fi in Windows Settings or use Keep Internet Connection.";
            ActionButton.IsEnabled = !closing && session is null;
            return;
        }
        ActionButton.IsEnabled = !closing && (session is null || session.State is not (SessionState.Stopping or SessionState.RecoveryRequired));
    }
    private void SetEditingEnabled(bool enabled)
    {
        NetworkName.IsReadOnly = !enabled;
        MaskedPassword.IsEnabled = enabled;
        VisiblePassword.IsReadOnly = !enabled;
        ConnectionPolicy.IsEnabled = enabled;
    }
    private void OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (updatingPassword || !passwordRevealed) return;
        updatingPassword = true;
        try { VisiblePassword.Text = MaskedPassword.Password; }
        finally { updatingPassword = false; }
    }
    private void OnVisiblePasswordChanged(object sender, TextChangedEventArgs e)
    {
        if (updatingPassword || !passwordRevealed) return;
        updatingPassword = true;
        try { MaskedPassword.Password = VisiblePassword.Text; }
        finally { updatingPassword = false; }
    }
    private void OnReveal(object sender, RoutedEventArgs e)
    {
        updatingPassword = true;
        try
        {
            passwordRevealed = !passwordRevealed;
            if (passwordRevealed)
            {
                VisiblePassword.Text = MaskedPassword.Password;
                MaskedPassword.Visibility = Visibility.Collapsed;
                VisiblePassword.Visibility = Visibility.Visible;
            }
            else
            {
                VisiblePassword.Visibility = Visibility.Collapsed;
                VisiblePassword.Clear();
                MaskedPassword.Visibility = Visibility.Visible;
            }
        }
        finally { updatingPassword = false; }
        string label = passwordRevealed ? "Hide password" : "Reveal password";
        RevealButton.ToolTip = label;
        System.Windows.Automation.AutomationProperties.SetName(RevealButton, label);
    }
    private async void OnRefreshUpstream(object sender, RoutedEventArgs e)
    {
        UpstreamRefresh.IsEnabled = false;
        try
        {
            var result = await Task.Run(captureUpstream);
            UpstreamStatusLabel.Text = result.Availability switch
            {
                UpstreamAvailability.Connected => result.Ssid is null ? "Upstream Wi-Fi (last refresh): connected; SSID unavailable" : $"Upstream Wi-Fi SSID (last refresh): {result.Ssid}",
                UpstreamAvailability.Offline => "Upstream Wi-Fi (last refresh): offline",
                _ => "Upstream Wi-Fi (last refresh): unavailable or ambiguous"
            };
        }
        catch (UpstreamCleanupException) { UpstreamStatusLabel.Text = "Upstream Wi-Fi observation cleanup could not be confirmed; restart PlayOnLAN if the problem persists."; }
        catch { UpstreamStatusLabel.Text = "Upstream Wi-Fi: unavailable or ambiguous"; }
        finally { UpstreamRefresh.IsEnabled = true; }
    }
    private async void OnRefreshHosts(object sender, RoutedEventArgs e)
    {
        HostRefresh.IsEnabled = false;
        try
        {
            var result = await Task.Run(captureHosts);
            string declared = result.DeclaredRunningHosts is { Count: > 0 } ? " Running process metadata declares " + string.Join(", ", result.DeclaredRunningHosts.Select(host => $"{host.Kind}{(host.Version is null ? "" : " (" + host.Version + ")")}")) + "; publisher identity is unverified." : "";
            HostStatusLabel.Text = string.Join("; ", result.Hosts.Select(host => $"{host.Kind} location: {HostLabel(host.Presence)}{(host.Version is null ? "" : " (" + host.Version + ")")}")) + $"; compatible service: {result.SharedServiceState}." + (result.OtherNamedProcessRunning ? " Another process named Apollo or Sunshine is running outside those locations." : "") + declared + " Executable identity, readiness and streaming: unknown.";
        }
        catch { HostStatusLabel.Text = "Streaming host information unavailable. Readiness and streaming: unknown."; }
        finally { HostRefresh.IsEnabled = true; }
    }
    private static string HostLabel(HostPresence presence) => presence switch
    {
        HostPresence.Running => "running",
        HostPresence.Detected => "detected",
        HostPresence.IdentityUnavailable => "identity unavailable",
        _ => "not detected"
    };
    private static string Show(Observation<string> value) => value.State == ObservationState.Observed ? value.Value ?? "Unknown" : value.State switch
    {
        ObservationState.Unavailable => "Currently unavailable",
        ObservationState.Unsupported => "Unsupported",
        ObservationState.AccessDenied => "Access denied",
        _ => "Unknown"
    };
    private async void OnRefreshDiagnostics(object sender, RoutedEventArgs e)
    {
        DiagnosticsRefresh.IsEnabled = false;
        var tokenSource = new CancellationTokenSource();
        diagnosticsCancellation = tokenSource;
        var captured = session;
        var endpoints = captured?.LocalEndpoints.ToArray() ?? Array.Empty<string>();
        var remote = captured?.RemoteEndpoints.ToArray() ?? Array.Empty<string>();
        diagnosticEndpointKey = string.Join("|", endpoints) + "/" + string.Join("|", remote);
        try
        {
            var snapshot = await Task.Run(() => captureDiagnostics(endpoints, tokenSource.Token), tokenSource.Token);
            if (tokenSource.IsCancellationRequested || captured != session || !(session?.LocalEndpoints ?? Array.Empty<string>()).SequenceEqual(endpoints) || !(session?.RemoteEndpoints ?? Array.Empty<string>()).SequenceEqual(remote)) return;
            BandStatus.Text = Show(snapshot.GoBand);
            string inventory = snapshot.WlanInterfaces.Count == 0 ? Show(snapshot.WlanInventory) : string.Join("\n", snapshot.WlanInterfaces.Select(x => $"  {x.Description} ({x.Id}): {Show(x.SupportedPhys)}"));
            DiagnosticsText.Text = $"Session interface: {Show(snapshot.SessionInterface)}\nSession interface ID: {Show(snapshot.SessionInterfaceId)}\nLocal endpoint: {(endpoints.Length == 0 ? "Unknown" : string.Join(", ", endpoints))}\nClient endpoint: {(remote.Length == 0 ? "Unknown" : string.Join(", ", remote))}\nInterface link speed (not throughput): {Show(snapshot.InterfaceLinkRate)}\nGO band / frequency / channel / width: {Show(snapshot.GoBand)} / {Show(snapshot.GoFrequency)} / {Show(snapshot.GoChannel)} / {Show(snapshot.GoChannelWidth)}\nGO TX / RX rates and signal: {Show(snapshot.GoTransmitRate)} / {Show(snapshot.GoReceiveRate)} / {Show(snapshot.GoSignal)}\nPhysical adapter / driver: {Show(snapshot.PhysicalAdapter)} / {Show(snapshot.DriverVersion)}\nSupported bands / GO capability: {Show(snapshot.SupportedBands)} / {Show(snapshot.GoCapability)}\nWLAN interface PHY capabilities (not GO operation):\n{inventory}\nObserved: {snapshot.WlanInventory.Timestamp.LocalDateTime:g} (source: {snapshot.WlanInventory.Source})";
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { DiagnosticsText.Text = $"Diagnostics unavailable ({error.GetType().Name}); session is unaffected."; }
        finally
        {
            if (ReferenceEquals(diagnosticsCancellation, tokenSource)) diagnosticsCancellation = null;
            tokenSource.Dispose();
            DiagnosticsRefresh.IsEnabled = true;
        }
    }
    private void ClearDiagnostics()
    {
        diagnosticsCancellation?.Cancel();
        diagnosticEndpointKey = null;
        BandStatus.Text = "Unknown";
        DiagnosticsText.Text = "Session changed. Refresh diagnostics.";
    }
    private void Display()
    {
        if (session is null) return;
        var state = session.State;
        if (diagnosticEndpointKey is not null && diagnosticEndpointKey != string.Join("|", session.LocalEndpoints) + "/" + string.Join("|", session.RemoteEndpoints)) ClearDiagnostics();
        var presentation = SessionPresentation.From(state, session.PublisherStatus, session.PublisherError, session.LocalEndpoints);
        StateLabel.Text = $"{presentation.State}{(simulated ? " (simulated)" : "")}";
        StateDescription.Text = presentation.Description;
        if (state == SessionState.Stopping && session.NetworkStatus == "Upstream Wi-Fi requires manual preparation")
        {
            StateLabel.Text = "Dedicated Gaming not started";
            StateDescription.Text = "Disconnect Wi-Fi manually in Windows and retry, or select Keep Internet Connection. PlayOnLAN did not change Wi-Fi.";
        }
        LinkLabel.Text = presentation.Link;
        NetworkStatus.Text = presentation.Network;
        HostIp.Text = presentation.HostIp;
        ClientCount.Text = presentation.Clients;
        if (ConnectionPolicy.SelectedIndex == 1) PreparationStatus.Text = $"Network preparation/restoration: {session.NetworkStatus}";
        ActionButton.Content = state == SessionState.Normal ? "Start Gaming Mode" : state == SessionState.RecoveryRequired ? "Recovery required" : "Stop Gaming Mode";
        if (state == SessionState.RecoveryRequired) ActionButton.IsEnabled = false;
    }
    private async Task StopSessionAsync()
    {
        if (session is null) return;
        var current = session;
        ClearDiagnostics();
        var outcome = await current.StopAsync();
        if (outcome == SessionShutdown.RecoveryRequired) { Display(); return; }
        if (session != current) return;
        if (ConnectionPolicy.SelectedIndex == 1) PreparationStatus.Text = $"Network preparation/restoration: {current.NetworkStatus}";
        current.Changed -= sessionChanged;
        sessionChanged = null;
        session = null;
        UpstreamStatusLabel.Text = "Upstream Wi-Fi: refresh for current status";
        RealMode.IsEnabled = true;
        SetEditingEnabled(true);
        StateLabel.Text = "Normal mode";
        StateDescription.Text = current.NetworkStatus == "Upstream Wi-Fi requires manual preparation"
            ? "Disconnect Wi-Fi manually in Windows and retry, or select Keep Internet Connection. PlayOnLAN did not change Wi-Fi."
            : "Session stopped.";
        LinkLabel.Text = "Disconnected";
        NetworkStatus.Text = "Not running";
        HostIp.Text = "Unknown";
        ClientCount.Text = "Unknown";
        ActionButton.Content = "Start Gaming Mode";
        ActionButton.IsEnabled = !closing;
    }
    protected override async void OnClosing(CancelEventArgs e)
    {
        diagnosticsCancellation?.Cancel();
        if (session is not null && !allowClose)
        {
            e.Cancel = true;
            if (closing) return;
            closing = true;
            ActionButton.IsEnabled = false;
            await StopSessionAsync();
            if (session?.State == SessionState.RecoveryRequired)
                MessageBox.Show(this, $"{session.NetworkStatus}. {session.FailureReason} Check the access point and reconnect Wi-Fi manually in Windows Settings.", "Recovery required");
            allowClose = true;
            Close();
            return;
        }
        base.OnClosing(e);
    }
}
