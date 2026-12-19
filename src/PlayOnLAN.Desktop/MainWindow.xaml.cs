using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using PlayOnLAN.Core;
using PlayOnLAN.Windows;
using System.IO;
using Forms = System.Windows.Forms;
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
    private bool productMode;
    private bool persistSettings;
    private bool protectedPasswordUnavailable;
    private Func<string, bool>? confirmRealStart = null;
    private Action<string> copyToClipboard = System.Windows.Clipboard.SetText;
    private DesktopSettingsStore? settingsStore;
    private DesktopSettings? settings;
    private Forms.NotifyIcon? tray;
    private Forms.ToolStripMenuItem? trayAction;
    private Forms.ToolStripMenuItem? trayStatus;
    private Mutex? sessionMutex;
    private bool exiting;
    private WifiQrWindow? qrWindow;

    public MainWindow() : this((endpoints, token) => new WirelessDiagnostics().Capture(endpoints, token)) { }
    public MainWindow(bool simulation) : this()
    {
        productMode = true;
        persistSettings = !simulation;
        RealMode.IsChecked = !simulation;
        ModeLabel.Text = simulation ? "SIMULATION · NO NETWORK CHANGES" : "";
        settingsStore = new DesktopSettingsStore(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PlayOnLAN"), new CurrentUserPasswordProtector());
        // Development simulation must never read or write the real user's settings.
        if (!simulation) LoadSettings();
        InitializeTray();
        StateChanged += OnWindowStateChanged;
        SourceInitialized += (_, _) => ApplyDarkTitleBar();
    }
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
        if (!ActionButton.IsEnabled || closing) return;
        ActionButton.IsEnabled = false;
        UpdateTray();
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
                    UpdateTray();
                    return;
                }
                ValidationMessage.Text = "";
                if (productMode && RealMode.IsChecked == true)
                {
                    string policy = ConnectionPolicy.SelectedIndex == 1
                        ? ManualReconnection.IsChecked == true
                            ? "Dedicated Gaming will disconnect upstream Wi-Fi if one physical adapter is unambiguous. PlayOnLAN will not reconnect it automatically, even if startup is cancelled or fails. You must reconnect manually in Windows."
                            : SavedProfiles.SelectedItem is SavedWlanProfile
                            ? "Dedicated Gaming will disconnect the selected adapter and attempt to reconnect it to your chosen saved profile afterward. If recovery fails, reconnect manually in Windows."
                            : "Dedicated Gaming requires upstream Wi-Fi to be disconnected manually before starting. Reconnect it manually afterward."
                        : "Your existing upstream connection will be preserved; internet access is not shared with the client.";
                    bool confirmed = confirmRealStart?.Invoke(policy) ?? System.Windows.MessageBox.Show(this, $"Start a real Wi-Fi Direct network?\n\n{policy}", "Start Gaming Mode", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
                    if (!confirmed) { ActionButton.IsEnabled = true; UpdateTray(); return; }
                    if (!AcquireSessionOwnership()) { ValidationMessage.Text = "Another PlayOnLAN instance owns a real session. Stop it before starting another."; ActionButton.IsEnabled = true; UpdateTray(); return; }
                }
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
                    bool manualForSession = ManualReconnection.IsChecked == true;
                    var destination = SavedProfiles.SelectedItem as SavedWlanProfile;
                    var control = new DeferredUpstreamControl(() => !simulationForSession && manualForSession
                        ? new VerifiedUpstreamControl(new NativeWlanTransitionTransport(), manualReconnection: true)
                        : !simulationForSession && destination is not null
                            ? new VerifiedUpstreamControl(new NativeWlanTransitionTransport(destination.InterfaceId), selectedInterface: destination.InterfaceId, selectedDestination: destination.ProfileName)
                            : createUpstreamControl(simulationForSession), manualForSession);
                    Task preparation = current.StartDedicatedAsync(networkName, password, control);
                    Display();
                    ActionButton.IsEnabled = true;
                    UpdateTray();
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
                ReleaseSessionOwnership();
                RealMode.IsEnabled = true;
                SetEditingEnabled(true);
            }
            StateDescription.Text = $"Could not prepare Gaming Mode ({error.GetType().Name}). Check Wi-Fi in Windows Settings or use Keep Internet Connection.";
            ActionButton.IsEnabled = !closing && session is null;
            UpdateTray();
            return;
        }
        ActionButton.IsEnabled = !closing && (session is null || session.State is not (SessionState.Stopping or SessionState.RecoveryRequired));
        UpdateTray();
    }
    private void SetEditingEnabled(bool enabled)
    {
        NetworkName.IsReadOnly = !enabled;
        MaskedPassword.IsEnabled = enabled;
        VisiblePassword.IsReadOnly = !enabled;
        ConnectionPolicy.IsEnabled = enabled;
        ManualReconnection.IsEnabled = enabled;
        RefreshSavedProfiles.IsEnabled = enabled && ManualReconnection.IsChecked != true;
        SavedProfiles.IsEnabled = enabled && ManualReconnection.IsChecked != true;
    }
    private void OnManualReconnectionChanged(object sender, RoutedEventArgs e)
    {
        if (SavedProfiles is null || RefreshSavedProfiles is null) return;
        bool manual = ManualReconnection.IsChecked == true;
        if (manual) SavedProfiles.SelectedItem = null;
        SavedProfiles.IsEnabled = !manual && session is null;
        RefreshSavedProfiles.IsEnabled = !manual && session is null;
    }
    private async void OnRefreshSavedProfiles(object sender, RoutedEventArgs e)
    {
        RefreshSavedProfiles.IsEnabled = false;
        SavedProfiles.ItemsSource = null;
        try
        {
            bool simulation = RealMode.IsChecked != true;
            var profiles = simulation
                ? new[] { new SavedWlanProfile(Guid.Parse("11111111-1111-1111-1111-111111111111"), "Simulated adapter", "Simulated profile") }
                : await Task.Run(() => new UpstreamDiscovery().GetSavedProfiles());
            if (session is not null || closing || ManualReconnection.IsChecked == true) return;
            SavedProfiles.ItemsSource = profiles;
            SavedProfilesStatus.Text = profiles.Count == 0 ? "No saved profiles available. Disconnect and reconnect manually." : "Select a destination, or leave blank to disconnect and reconnect manually. The destination may differ from the current network.";
        }
        catch
        {
            SavedProfilesStatus.Text = "Saved profiles are unavailable. Disconnect and reconnect Wi-Fi manually, or choose Keep Internet Connection.";
        }
        finally { if (session is null && !closing && ManualReconnection.IsChecked != true) RefreshSavedProfiles.IsEnabled = true; }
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
            HomeHostStatus.Text = "Streaming host: " + string.Join(", ", result.Hosts.Select(host => $"{host.Kind} {HostLabel(host.Presence)}")) + "; readiness unknown";
        }
        catch { HostStatusLabel.Text = "Streaming host information unavailable. Readiness and streaming: unknown."; HomeHostStatus.Text = "Streaming host: unavailable"; }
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
        if (state == SessionState.RecoveryRequired && session.NetworkStatus == "Upstream Wi-Fi disconnected; reconnect manually")
            StateDescription.Text += " PlayOnLAN disconnected Wi-Fi; reconnect manually in Windows.";
        if (state == SessionState.Stopping && session.NetworkStatus == "Upstream Wi-Fi requires manual preparation")
        {
            StateLabel.Text = "Dedicated Gaming not started";
            StateDescription.Text = SavedProfiles.SelectedItem is null
                ? "Disconnect Wi-Fi manually in Windows and retry, or select Keep Internet Connection. PlayOnLAN did not change Wi-Fi."
                : "The selected adapter or profile was unavailable, or disconnection was denied. Refresh the profile list or disconnect Wi-Fi manually. PlayOnLAN did not change Wi-Fi.";
        }
        LinkLabel.Text = presentation.Link;
        LinkLabel.Foreground = state == SessionState.ClientConnected ? (System.Windows.Media.Brush)FindResource("Accent") : (System.Windows.Media.Brush)FindResource("Muted");
        StateLabel.Foreground = state == SessionState.RecoveryRequired ? System.Windows.Media.Brushes.Salmon : System.Windows.Media.Brushes.White;
        NetworkStatus.Text = presentation.Network;
        HostIp.Text = presentation.HostIp;
        ClientCount.Text = presentation.Clients;
        if (ConnectionPolicy.SelectedIndex == 1) PreparationStatus.Text = $"Network preparation/restoration: {session.NetworkStatus}";
        ActionButton.Content = state == SessionState.Normal ? "Start Gaming Mode" : state == SessionState.RecoveryRequired ? "Recovery required" : "Stop Gaming Mode";
        ActionButton.Background = (System.Windows.Media.Brush)FindResource(state == SessionState.Normal ? "Accent" : "Surface");
        ActionButton.Foreground = state == SessionState.Normal ? System.Windows.Media.Brushes.Black : System.Windows.Media.Brushes.White;
        if (state == SessionState.RecoveryRequired) ActionButton.IsEnabled = false;
        bool qrAvailable = IsQrAvailable(session);
        WifiQrButton.IsEnabled = qrAvailable;
        if (!qrAvailable) CloseQrWindow();
        UpdateTray();
    }
    private async Task StopSessionAsync()
    {
        if (session is null) return;
        var current = session;
        WifiQrButton.IsEnabled = false;
        CloseQrWindow();
        ClearDiagnostics();
        var outcome = await current.StopAsync();
        if (outcome == SessionShutdown.RecoveryRequired) { Display(); return; }
        if (session != current) return;
        if (ConnectionPolicy.SelectedIndex == 1) PreparationStatus.Text = $"Network preparation/restoration: {current.NetworkStatus}";
        current.Changed -= sessionChanged;
        sessionChanged = null;
        session = null;
        ReleaseSessionOwnership();
        ModeLabel.Text = simulated ? "SIMULATION - NO NETWORK CHANGES" : productMode ? "" : "REAL MODE - NO ACTIVE SESSION";
        UpstreamStatusLabel.Text = "Upstream Wi-Fi: refresh for current status";
        RealMode.IsEnabled = true;
        SetEditingEnabled(true);
        StateLabel.Text = "Normal mode";
        StateDescription.Text = current.NetworkStatus == "Upstream Wi-Fi disconnected; reconnect manually"
            ? "PlayOnLAN disconnected Wi-Fi. Reconnect manually in Windows when ready."
            : current.NetworkStatus == "Upstream Wi-Fi requires manual preparation"
            ? SavedProfiles.SelectedItem is null
                ? "Disconnect Wi-Fi manually in Windows and retry, or select Keep Internet Connection. PlayOnLAN did not change Wi-Fi."
                : "The selected adapter or profile was unavailable, or disconnection was denied. Refresh the profile list or disconnect Wi-Fi manually. PlayOnLAN did not change Wi-Fi."
            : "Session stopped.";
        LinkLabel.Text = "Disconnected";
        LinkLabel.Foreground = (System.Windows.Media.Brush)FindResource("Muted");
        StateLabel.Foreground = System.Windows.Media.Brushes.White;
        NetworkStatus.Text = "Not running";
        HostIp.Text = "Unknown";
        ClientCount.Text = "Unknown";
        if (passwordRevealed) OnReveal(RevealButton, new RoutedEventArgs());
        ActionButton.Content = "Start Gaming Mode";
        ActionButton.Background = (System.Windows.Media.Brush)FindResource("Accent");
        ActionButton.Foreground = System.Windows.Media.Brushes.Black;
        ActionButton.IsEnabled = !closing;
        WifiQrButton.IsEnabled = false;
        UpdateTray();
    }
    protected override async void OnClosing(CancelEventArgs e)
    {
        if (productMode && session is not null && !allowClose && !exiting && IsVisible && tray is not null)
        {
            if (CloseBehavior.SelectedIndex == 1) { e.Cancel = true; Hide(); return; }
            if (CloseBehavior.SelectedIndex == 0)
            {
                var answer = System.Windows.MessageBox.Show(this, "Stop Gaming Mode and exit? Choose No to keep the session running in the tray.", "PlayOnLAN", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (answer == MessageBoxResult.Cancel) { e.Cancel = true; return; }
                if (answer == MessageBoxResult.No) { e.Cancel = true; Hide(); return; }
            }
        }
        diagnosticsCancellation?.Cancel();
        CloseQrWindow();
        if (session is not null && !allowClose)
        {
            e.Cancel = true;
            if (closing) return;
            closing = true;
            ActionButton.IsEnabled = false;
            UpdateTray();
            await StopSessionAsync();
            if (session?.State == SessionState.RecoveryRequired)
                System.Windows.MessageBox.Show(this, $"{session.NetworkStatus}. {session.FailureReason} Check the access point and reconnect Wi-Fi manually in Windows Settings.", "Recovery required");
            allowClose = true;
            Close();
            return;
        }
        if (!SaveSettings() && productMode)
            System.Windows.MessageBox.Show(this, "Settings could not be saved securely and may not be retained. Review password settings and Windows account protection.", "PlayOnLAN settings", MessageBoxButton.OK, MessageBoxImage.Warning);
        if (tray is not null)
        {
            tray.Visible = false;
            tray.ContextMenuStrip?.Dispose();
            tray.Icon?.Dispose();
            tray.Dispose();
        }
        tray = null;
        ReleaseSessionOwnership();
        base.OnClosing(e);
    }
}
