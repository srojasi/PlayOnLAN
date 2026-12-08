using System.Security.Cryptography;
using System.Net.NetworkInformation;
using System.Text;
using Windows.Devices.WiFiDirect;
using PlayOnLAN.Poc;

// REVIEW ARTIFACT: compiled, but not hardware-validated or authorized for radio operation.
// The user must approve each actual AP start/stop test separately.
if (args.Length == 0 || (args.Length == 1 && args[0] is "help" or "--help" or "-h"))
{
    Console.WriteLine("Commands: help, diagnose, validate, start");
    Console.WriteLine("start creates a wireless access point and requires prior explicit approval.");
    return;
}
if (args.Length == 1 && args[0] == "validate")
{
    int bytes = Encoding.UTF8.GetByteCount("PlayOnLAN");
    Console.WriteLine(bytes is >= 1 and <= 32 ? "Default SSID length is valid." : "Default SSID length is invalid.");
    Console.WriteLine("Credentials are generated in memory at session startup; actual authentication is unverified.");
    return;
}
if (args.Length == 1 && args[0] == "diagnose")
{
    Console.WriteLine($"Windows: {Environment.OSVersion}; process architecture: {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}");
    foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
        Console.WriteLine($"Interface: {nic.Name}; type: {nic.NetworkInterfaceType}; status: {nic.OperationalStatus}");
    Console.WriteLine("Wi-Fi Direct support, hotspot state and selected radio: unknown.");
    return;
}
if (args.Length != 1 || args[0] != "start")
{
    Console.Error.WriteLine("Unknown command. Use help. No access point was started.");
    Environment.ExitCode = 2;
    return;
}
if (Console.IsInputRedirected || Console.IsOutputRedirected)
{
    Console.Error.WriteLine("The AP test requires an interactive console. No access point was started.");
    Environment.ExitCode = 2;
    return;
}

using var session = new LegacySession();
await session.RunAsync();

internal sealed class LegacySession : IDisposable
{
    private readonly WiFiDirectAdvertisementPublisher publisher = new();
    private readonly WiFiDirectConnectionListener listener = new();
    private readonly ConnectionSlot clients = new();
    private readonly PublisherCoordinator lifecycle;

    public LegacySession() => lifecycle = new PublisherCoordinator(() => { clients.Stop(); });

    public async Task RunAsync()
    {
        // Hex provides 128 random bits, uses WPA-compatible ASCII and is never persisted.
        string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        publisher.Advertisement.IsAutonomousGroupOwnerEnabled = true;
        publisher.Advertisement.LegacySettings.IsEnabled = true;
        publisher.Advertisement.LegacySettings.Ssid = "PlayOnLAN";
        publisher.Advertisement.LegacySettings.Passphrase.Password = password;
        publisher.StatusChanged += OnStatusChanged;
        listener.ConnectionRequested += OnConnectionRequested;
        Console.CancelKeyPress += OnCancel;
        try
        {
            Console.WriteLine("Starting publisher; success is not proof of a usable AP.");
            if (!lifecycle.TryStart(() => { publisher.Start(); return Task.CompletedTask; }))
                return;
            Console.WriteLine("SSID: PlayOnLAN. Type reveal to display password, or stop to exit.");
            using var sessionTimeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            using var timeoutRegistration = sessionTimeout.Token.Register(RequestStop);
            while (!lifecycle.StopRequested.IsCompleted)
            {
                // Isolate blocking console input so cancellation can request shutdown.
                Task<string?> input = Task.Run(Console.ReadLine);
                if (await Task.WhenAny(input, lifecycle.StopRequested) == lifecycle.StopRequested) break;
                string? command = await input;
                if (command is null || command.Equals("stop", StringComparison.OrdinalIgnoreCase)) { RequestStop(); break; }
                if (command.Equals("reveal", StringComparison.OrdinalIgnoreCase))
                    Console.WriteLine($"Password: {password}");
            }
        }
        finally
        {
            RequestStop();
            bool eventCleanupFailed = !await PublisherCoordinator.DetachAsync(
                () => listener.ConnectionRequested -= OnConnectionRequested, TimeSpan.FromSeconds(10));
            if (eventCleanupFailed) SafeLog.Error("Listener event cleanup failed or timed out.");
            var cleanup = clients.Stop();
            if (cleanup.Pending || cleanup.CleanupFailed)
                SafeLog.Error("Client cleanup incomplete or pending; recovery may be required.");
            ShutdownOutcome outcome = ShutdownOutcome.RecoveryRequired;
            try
            {
                SafeLog.Info("Stop requested; waiting for publisher confirmation.");
                outcome = await lifecycle.StopAsync(
                    () => { publisher.Stop(); return Task.CompletedTask; }, TimeSpan.FromSeconds(10),
                    eventCleanupFailed || cleanup.Pending || cleanup.CleanupFailed);
            }
            catch (Exception error)
            {
                SafeLog.Error($"Publisher stop failed: {error.GetType().Name} (0x{error.HResult:X8}); recovery may be required.");
                Environment.ExitCode = 1;
            }
            finally
            {
                if (!await PublisherCoordinator.DetachAsync(
                    () => publisher.StatusChanged -= OnStatusChanged, TimeSpan.FromSeconds(10)))
                {
                    SafeLog.Error("Publisher event cleanup failed or timed out; recovery may be required.");
                    outcome = ShutdownOutcome.RecoveryRequired;
                }
                Console.CancelKeyPress -= OnCancel;
            }
            if (outcome == ShutdownOutcome.Confirmed) SafeLog.Info("Publisher reported Stopped; managed cleanup confirmed.");
            else if (outcome == ShutdownOutcome.NotStarted) SafeLog.Info("Publisher was not started.");
            else { SafeLog.Error($"{lifecycle.FailureReason} Recovery required; check Wi-Fi in Windows Settings."); Environment.ExitCode = 1; }
        }
    }

    private void OnCancel(object? sender, ConsoleCancelEventArgs e)
    {
        e.Cancel = true;
        RequestStop();
    }

    private void RequestStop() { clients.Stop(); lifecycle.RequestStop(); }

    private void OnStatusChanged(WiFiDirectAdvertisementPublisher sender,
        WiFiDirectAdvertisementPublisherStatusChangedEventArgs args)
    {
        try
        {
            Console.WriteLine($"Publisher: {args.Status}; error: {args.Error}");
            if (args.Status == WiFiDirectAdvertisementPublisherStatus.Started) lifecycle.Notice(PublisherNotice.Started);
            if (args.Status == WiFiDirectAdvertisementPublisherStatus.Stopped) { clients.Stop(); lifecycle.Notice(PublisherNotice.Stopped); }
            if (args.Status == WiFiDirectAdvertisementPublisherStatus.Aborted) { clients.Stop(); lifecycle.Notice(PublisherNotice.Aborted); }
        }
        catch (Exception error)
        {
            SafeLog.Error($"Publisher callback failed: {error.GetType().Name} (0x{error.HResult:X8}).");
            clients.Stop();
            lifecycle.Fail();
        }
    }

    private void OnConnectionRequested(WiFiDirectConnectionListener sender,
        WiFiDirectConnectionRequestedEventArgs args)
    {
        try
        {
            var request = args.GetConnectionRequest();
            if (!clients.TryBegin(async () =>
            {
                using (request)
                {
                    WiFiDirectDevice? device = await WiFiDirectDevice.FromIdAsync(request.DeviceInformation.Id);
                    if (device is null) return null;
                    try
                    {
                        Console.WriteLine($"Client status: {device.ConnectionStatus}");
                        foreach (var endpoint in device.GetConnectionEndpointPairs())
                            Console.WriteLine($"Connection local endpoint: {endpoint.LocalHostName?.CanonicalName ?? "unknown"}");
                        return device;
                    }
                    catch { device.Dispose(); throw; }
                }
            }, out _)) request.Dispose();
        }
        catch (Exception ex)
        {
            // Avoid printing exception messages, device identifiers or credentials.
            SafeLog.Error($"Connection processing failed: {ex.GetType().Name} (0x{ex.HResult:X8}).");
        }
    }

    public void Dispose()
    {
        // WinRT publisher and listener do not implement IDisposable.
    }
}
