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
    private readonly TaskCompletionSource stop = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource publisherStopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool startAttempted;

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
            startAttempted = true;
            publisher.Start();
            Console.WriteLine("SSID: PlayOnLAN. Type reveal to display password, or stop to exit.");
            using var sessionTimeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            using var timeoutRegistration = sessionTimeout.Token.Register(() => stop.TrySetResult());
            while (!stop.Task.IsCompleted)
            {
                // Isolate blocking console input so cancellation can request shutdown.
                Task<string?> input = Task.Run(Console.ReadLine);
                if (await Task.WhenAny(input, stop.Task) == stop.Task) break;
                string? command = await input;
                if (command is null || command.Equals("stop", StringComparison.OrdinalIgnoreCase)) break;
                if (command.Equals("reveal", StringComparison.OrdinalIgnoreCase))
                    Console.WriteLine($"Password: {password}");
            }
        }
        finally
        {
            Console.CancelKeyPress -= OnCancel;
            listener.ConnectionRequested -= OnConnectionRequested;
            var cleanup = clients.Stop();
            if (cleanup.Pending || cleanup.CleanupFailed)
                Console.Error.WriteLine("Client cleanup incomplete or pending; recovery may be required.");
            try
            {
                if (startAttempted)
                {
                    Console.WriteLine("Stop requested; waiting for publisher confirmation.");
                    Task requestStop = Task.Run(publisher.Stop);
                    Task first = await Task.WhenAny(requestStop, Task.Delay(TimeSpan.FromSeconds(10)));
                    if (first == requestStop)
                    {
                        await requestStop;
                        if (await Task.WhenAny(publisherStopped.Task, Task.Delay(TimeSpan.FromSeconds(10))) == publisherStopped.Task)
                            Console.WriteLine("Publisher reported Stopped.");
                        else
                            Console.Error.WriteLine("Publisher stop not confirmed; recovery may be required.");
                    }
                    else
                    {
                        Console.Error.WriteLine("Publisher stop request timed out; recovery may be required.");
                        _ = ObserveLateStopAsync(requestStop);
                    }
                }
            }
            catch (Exception error)
            {
                Console.Error.WriteLine($"Publisher stop failed: {error.GetType().Name} (0x{error.HResult:X8}); recovery may be required.");
            }
            finally
            {
                publisher.StatusChanged -= OnStatusChanged;
            }
        }
    }

    private void OnCancel(object? sender, ConsoleCancelEventArgs e)
    {
        e.Cancel = true;
        stop.TrySetResult();
    }

    private void OnStatusChanged(WiFiDirectAdvertisementPublisher sender,
        WiFiDirectAdvertisementPublisherStatusChangedEventArgs args)
    {
        try
        {
            Console.WriteLine($"Publisher: {args.Status}; error: {args.Error}");
            if (args.Status == WiFiDirectAdvertisementPublisherStatus.Stopped)
            {
                publisherStopped.TrySetResult();
                stop.TrySetResult();
            }
            if (args.Status == WiFiDirectAdvertisementPublisherStatus.Aborted) stop.TrySetResult();
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Publisher callback failed: {error.GetType().Name} (0x{error.HResult:X8}).");
            stop.TrySetResult();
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
            Console.Error.WriteLine($"Connection processing failed: {ex.GetType().Name} (0x{ex.HResult:X8}).");
        }
    }

    private static async Task ObserveLateStopAsync(Task task)
    {
        try { await task; }
        catch (Exception error) { Console.Error.WriteLine($"Late publisher stop failed: {error.GetType().Name} (0x{error.HResult:X8})."); }
    }

    public void Dispose()
    {
        // WinRT publisher and listener do not implement IDisposable.
    }
}
