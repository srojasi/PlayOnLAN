using System.Security.Cryptography;
using System.Net.NetworkInformation;
using System.Text;
using System.Diagnostics;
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
    private readonly Stopwatch clock = Stopwatch.StartNew();

    public LegacySession() => lifecycle = new PublisherCoordinator(() => { clients.Stop(); });

    public async Task RunAsync()
    {
        // Hex provides 128 random bits, uses WPA-compatible ASCII and is never persisted.
        string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        publisher.Advertisement.IsAutonomousGroupOwnerEnabled = true;
        publisher.Advertisement.LegacySettings.IsEnabled = true;
        publisher.Advertisement.LegacySettings.Ssid = "PlayOnLAN";
        publisher.Advertisement.LegacySettings.Passphrase.Password = password;
        Trace($"Initialized on apartment {Thread.CurrentThread.GetApartmentState()}; autonomous GO and legacy enabled; SSID and generated passphrase configured (values redacted).");
        publisher.StatusChanged += OnStatusChanged;
        listener.ConnectionRequested += OnConnectionRequested;
        Trace("Publisher and connection listener handlers registered before Start.");
        Console.CancelKeyPress += OnCancel;
        try
        {
            Console.WriteLine("Starting publisher; success is not proof of a usable AP.");
            if (!lifecycle.TryStart(() =>
            {
                Trace($"Start invoked on apartment {Thread.CurrentThread.GetApartmentState()}.");
                TracePublisherStatus("before Start");
                try { publisher.Start(); Trace("Start returned without synchronous exception."); }
                catch (Exception error) { TraceError("Start threw", error); throw; }
                finally { TracePublisherStatus("after Start"); }
                return Task.CompletedTask;
            }))
                return;
            Console.WriteLine("SSID: PlayOnLAN. Type reveal to display password, or stop to exit.");
            using var sessionTimeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            using var timeoutRegistration = sessionTimeout.Token.Register(() => { Trace("Five-minute session timeout requested stop."); RequestStop(); });
            while (!lifecycle.StopRequested.IsCompleted)
            {
                // Isolate blocking console input so cancellation can request shutdown.
                Task<string?> input = Task.Run(Console.ReadLine);
                if (await Task.WhenAny(input, lifecycle.StopRequested) == lifecycle.StopRequested) break;
                string? command = await input;
                if (command is null || command.Equals("stop", StringComparison.OrdinalIgnoreCase)) { Trace("Console input requested stop."); RequestStop(); break; }
                if (command.Equals("reveal", StringComparison.OrdinalIgnoreCase))
                    Console.WriteLine($"Password: {password}");
            }
        }
        finally
        {
            RequestStop();
            bool eventCleanupFailed = !await PublisherCoordinator.DetachAsync(
                () => listener.ConnectionRequested -= OnConnectionRequested, TimeSpan.FromSeconds(10));
            Trace(eventCleanupFailed ? "Listener unsubscription failed or timed out." : "Listener handler unsubscribed.");
            if (eventCleanupFailed) SafeLog.Error("Listener event cleanup failed or timed out.");
            var cleanup = clients.Stop();
            if (cleanup.Pending || cleanup.CleanupFailed)
                SafeLog.Error("Client cleanup incomplete or pending; recovery may be required.");
            ShutdownOutcome outcome = ShutdownOutcome.RecoveryRequired;
            try
            {
                SafeLog.Info("Stop requested; waiting for publisher confirmation.");
                outcome = await lifecycle.StopAsync(
                    () =>
                    {
                        Trace("Stop invoked.");
                        TracePublisherStatus("before Stop");
                        try { publisher.Stop(); Trace("Stop returned without synchronous exception."); }
                        catch (Exception error) { TraceError("Stop threw", error); throw; }
                        finally { TracePublisherStatus("after Stop"); }
                        return Task.CompletedTask;
                    }, TimeSpan.FromSeconds(10),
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
        Trace("Ctrl+C requested stop.");
        RequestStop();
    }

    private void RequestStop() { clients.Stop(); lifecycle.RequestStop(); }

    private void OnStatusChanged(WiFiDirectAdvertisementPublisher sender,
        WiFiDirectAdvertisementPublisherStatusChangedEventArgs args)
    {
        try
        {
            var eventStatus = args.Status;
            var eventError = args.Error;
            Console.WriteLine($"Publisher: {eventStatus}; error: {eventError}");
            Trace($"StatusChanged event: status={eventStatus} ({(int)eventStatus}); error={eventError} ({(int)eventError}).");
            if (eventStatus == WiFiDirectAdvertisementPublisherStatus.Started) lifecycle.Notice(PublisherNotice.Started);
            if (eventStatus == WiFiDirectAdvertisementPublisherStatus.Stopped) { clients.Stop(); lifecycle.Notice(PublisherNotice.Stopped); }
            if (eventStatus == WiFiDirectAdvertisementPublisherStatus.Aborted) { clients.Stop(); lifecycle.Notice(PublisherNotice.Aborted); }
            TracePublisherStatus("after StatusChanged dispatch");
        }
        catch (Exception error)
        {
            SafeLog.Error($"Publisher callback failed: {error.GetType().Name} (0x{error.HResult:X8}).");
            clients.Stop();
            lifecycle.Fail();
        }
    }

    private void Trace(string message) => SafeLog.Info($"[+{clock.Elapsed.TotalMilliseconds:F0} ms] {message}");

    private void TraceError(string operation, Exception error) =>
        Trace($"{operation}: {error.GetType().Name}; HRESULT=0x{error.HResult:X8}.");

    private void TracePublisherStatus(string location)
    {
        try { var status = publisher.Status; Trace($"Publisher.Status {location}: {status} ({(int)status})."); }
        catch (Exception error) { TraceError($"Publisher.Status {location} failed", error); }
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
