using System.Security.Cryptography;
using System.Net.NetworkInformation;
using System.Text;
using Windows.Devices.WiFiDirect;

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
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<WiFiDirectDevice> clients = [];
    private readonly TaskCompletionSource stop = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource publisherStopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource connectionCancellation = new();
    private bool stopping;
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
            connectionCancellation.Cancel();
            await gate.WaitAsync();
            try
            {
                stopping = true;
                try
                {
                    if (startAttempted)
                    {
                        publisher.Stop();
                        if (await Task.WhenAny(publisherStopped.Task, Task.Delay(TimeSpan.FromSeconds(10))) != publisherStopped.Task)
                            Console.Error.WriteLine("Publisher stop was not confirmed within 10 seconds; manual recovery may be needed.");
                    }
                }
                finally
                {
                    foreach (WiFiDirectDevice client in clients)
                    {
                        client.ConnectionStatusChanged -= OnClientStatusChanged;
                        client.Dispose();
                    }
                    clients.Clear();
                }
            }
            finally
            {
                gate.Release();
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
        Console.WriteLine($"Publisher: {args.Status}; error: {args.Error}");
        if (args.Status is WiFiDirectAdvertisementPublisherStatus.Stopped or WiFiDirectAdvertisementPublisherStatus.Aborted)
            publisherStopped.TrySetResult();
        if (args.Status == WiFiDirectAdvertisementPublisherStatus.Aborted) stop.TrySetResult();
    }

    private async void OnConnectionRequested(WiFiDirectConnectionListener sender,
        WiFiDirectConnectionRequestedEventArgs args)
    {
        try
        {
            using var request = args.GetConnectionRequest();
            await gate.WaitAsync();
            try
            {
                if (stopping) return;
                // Limit this experiment to one retained client until cleanup is validated.
                if (clients.Count != 0)
                {
                    Console.WriteLine("A client is already retained; restart to test another.");
                    return;
                }
                using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(connectionCancellation.Token);
                requestTimeout.CancelAfter(TimeSpan.FromSeconds(15));
                WiFiDirectDevice? device = await WiFiDirectDevice.FromIdAsync(request.DeviceInformation.Id).AsTask(requestTimeout.Token);
                if (device is null)
                {
                    Console.WriteLine("Client connection could not be opened.");
                    return;
                }
                clients.Add(device);
                device.ConnectionStatusChanged += OnClientStatusChanged;
                Console.WriteLine($"Client status: {device.ConnectionStatus}");
                foreach (var endpoint in device.GetConnectionEndpointPairs())
                    Console.WriteLine($"Connection local endpoint: {endpoint.LocalHostName?.CanonicalName ?? "unknown"}");
            }
            finally { gate.Release(); }
        }
        catch (Exception ex)
        {
            // Avoid printing exception messages, device identifiers or credentials.
            Console.Error.WriteLine($"Connection processing failed: {ex.GetType().Name} (0x{ex.HResult:X8}).");
        }
    }

    private static void OnClientStatusChanged(WiFiDirectDevice sender, object args) =>
        Console.WriteLine($"Client status: {sender.ConnectionStatus}");

    public void Dispose()
    {
        // The gate is intentionally not disposed: callbacks already queued by WinRT may
        // still arrive after unsubscription and must be able to observe the stop flag.
    }
}
