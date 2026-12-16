using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Windows.Devices.WiFiDirect;

if (args.Length == 1 && args[0] is "diagnose-credentials" or "start-default" or "start-explicit" or "start-c3a" or "start-c3b" or "start-c4a" or "start-c4b")
{
    using var diagnosticProbe = new ReferenceProbe(args[0]);
    Environment.ExitCode = diagnosticProbe.Run();
    return;
}
if (args.Length != 1 || args[0] != "start")
{
    Console.WriteLine("Reference probe: use start only after separate approval. No AP started.");
    return;
}
if (Console.IsInputRedirected || Console.IsOutputRedirected)
{
    Console.Error.WriteLine("An interactive console is required. No AP started.");
    Environment.ExitCode = 2;
    return;
}
using var probe = new ReferenceProbe();
Environment.ExitCode = probe.Run();

internal sealed class ReferenceProbe : IDisposable
{
    private readonly BlockingCollection<Action> queue = new();
    private readonly ManualResetEventSlim ready = new();
    private readonly ManualResetEventSlim stopped = new();
    private readonly ManualResetEventSlim finish = new();
    private readonly ManualResetEventSlim stopConfirmed = new();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly object sync = new();
    private readonly List<WiFiDirectDevice> clients = [];
    private WiFiDirectAdvertisementPublisher? publisher;
    private WiFiDirectConnectionListener? listener;
    private string? password;
    private bool closing;
    private bool startedCall;
    private volatile bool aborted;
    private volatile bool failure;
    private int pendingClients;
    private readonly string mode;

    public ReferenceProbe(string mode = "start") => this.mode = mode;

    private void Log(string text) => Console.WriteLine($"[+{clock.ElapsedMilliseconds} ms; thread={Environment.CurrentManagedThreadId}; apartment={Thread.CurrentThread.GetApartmentState()}] {text}");
    private void Error(string label, Exception ex) => Log($"{label}: {ex.GetType().Name}, HRESULT=0x{ex.HResult:X8}");

    public int Run()
    {
        var worker = new Thread(Worker) { IsBackground = true, Name = "ReferenceProbe.WinRT" };
        worker.SetApartmentState(ApartmentState.MTA);
        Console.CancelKeyPress += Cancel;
        worker.Start();
        try
        {
            if (!ready.Wait(TimeSpan.FromSeconds(15))) { Console.Error.WriteLine("Initialization timed out; recovery required."); return 1; }
            if (failure)
            {
                if (!stopped.Wait(TimeSpan.FromSeconds(15))) Console.Error.WriteLine("Cleanup timed out; recovery required.");
                return 1;
            }
            if (mode == "diagnose-credentials") { stopped.Wait(TimeSpan.FromSeconds(1)); return failure ? 1 : 0; }
            Console.WriteLine("Commands: reveal, stop. Session limit: five minutes.");
            Task<string?> input = Task.Run(Console.ReadLine);
            Task timeout = Task.Delay(TimeSpan.FromMinutes(5));
            Task stopSignal = Task.Run(() => finish.Wait());
            while (true)
            {
                Task done = Task.WhenAny(input, timeout, stopSignal).GetAwaiter().GetResult();
                if (done != input) break;
                string? command = input.GetAwaiter().GetResult();
                if (command is null || command.Equals("stop", StringComparison.OrdinalIgnoreCase)) break;
                if (command.Equals("reveal", StringComparison.OrdinalIgnoreCase))
                    Console.WriteLine($"SSID: {publisher?.Advertisement.LegacySettings.Ssid}\nPassword: {password}");
                input = Task.Run(Console.ReadLine);
            }
            lock (sync) closing = true;
            queue.Add(Shutdown);
            if (!stopped.Wait(TimeSpan.FromSeconds(15))) { Console.Error.WriteLine("Shutdown timed out; OS cleanup is unconfirmed. Restore Wi-Fi manually."); return 1; }
            return failure || aborted ? 1 : 0;
        }
        finally { Console.CancelKeyPress -= Cancel; }
    }

    private void Cancel(object? sender, ConsoleCancelEventArgs e) { e.Cancel = true; Log("Ctrl+C requested shutdown."); finish.Set(); }

    private void Worker()
    {
        try
        {
            Log("Creating publisher; Windows-generated SSID and passphrase will be retained.");
            publisher = new WiFiDirectAdvertisementPublisher();
            Log("Publisher instantiated successfully.");
            if (mode == "diagnose-credentials")
            {
                DiagnoseCredentials();
                ready.Set();
                return;
            }
            publisher.StatusChanged += StatusChanged;
            var ad = publisher.Advertisement;
            Log("Advertisement obtained.");
            ad.IsAutonomousGroupOwnerEnabled = true;
            Log("Autonomous GO enabled.");
            var legacy = ad.LegacySettings;
            Log("LegacySettings obtained.");
            legacy.IsEnabled = true;
            Log("Legacy mode enabled.");
            if (mode is "start-explicit" or "start-c3a" or "start-c3b" or "start-c4a" or "start-c4b")
            {
                legacy.Ssid = "PlayOnLAN-Probe";
                password = mode == "start-c4b" ? CreateEightCharacterPassword() : Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
                var credential = legacy.Passphrase;
                credential.Password = password;
                if (mode == "start-c4a")
                {
                    var replacement = new Windows.Security.Credentials.PasswordCredential { Password = password };
                    legacy.Passphrase = replacement;
                }
            }
            if (mode == "start-c3a") ad.ListenStateDiscoverability = WiFiDirectAdvertisementListenStateDiscoverability.Normal;
            if (mode == "start-c3b") ad.ListenStateDiscoverability = WiFiDirectAdvertisementListenStateDiscoverability.Intensive;
            string ssid = legacy.Ssid;
            var initialCredential = legacy.Passphrase;
            password = initialCredential?.Password;
            ReportCredential("Immediately before Start", ssid, password);
            Log($"Selected mode={mode}; GO={ad.IsAutonomousGroupOwnerEnabled}; legacy={legacy.IsEnabled}; discoverability={ad.ListenStateDiscoverability}.");
            if (!IsValid(ssid, password)) { Log("Credential validation failed; Start was not invoked."); failure = true; ready.Set(); return; }
            Log($"Credentials present and validated; SSID UTF-8 bytes={Encoding.UTF8.GetByteCount(ssid)}, passphrase length={password!.Length}; printable ASCII valid=yes. Publisher before Start: {publisher.Status} ({(int)publisher.Status}).");
            startedCall = true;
            publisher.Start();
            Log($"Start returned; publisher property: {publisher.Status} ({(int)publisher.Status}).");
            ready.Set();
            foreach (Action action in queue.GetConsumingEnumerable()) action();
        }
        catch (Exception ex)
        {
            failure = true; Error("WinRT operation failed; recovery required", ex); ready.Set(); finish.Set();
            if (startedCall) { lock (sync) closing = true; Shutdown(); }
        }
        finally { stopped.Set(); }
    }

    private static string CreateEightCharacterPassword()
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
        Span<byte> random = stackalloc byte[8];
        System.Security.Cryptography.RandomNumberGenerator.Fill(random);
        Span<char> result = stackalloc char[8];
        for (int i = 0; i < result.Length; i++) result[i] = alphabet[random[i] % alphabet.Length];
        return new string(result);
    }

    private void DiagnoseCredentials()
    {
        var ad = publisher!.Advertisement;
        Snapshot("After Advertisement", ad);
        ad.IsAutonomousGroupOwnerEnabled = true;
        Snapshot("After autonomous GO enabled", ad);
        var legacy = ad.LegacySettings;
        Snapshot("After LegacySettings obtained", ad);
        legacy.IsEnabled = true;
        Snapshot("After Legacy mode enabled", ad);
        var existing = legacy.Passphrase;
        string generated = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        existing.Password = generated;
        ReportCredential("Mutation A: existing PasswordCredential.Password", legacy.Ssid, existing.Password);
        legacy.Passphrase = existing;
        ReportCredential("Mutation B: existing credential reassigned", legacy.Ssid, legacy.Passphrase?.Password);
        var replacement = new Windows.Security.Credentials.PasswordCredential { Password = generated };
        legacy.Passphrase = replacement;
        ReportCredential("Mutation C: new PasswordCredential assigned", legacy.Ssid, legacy.Passphrase?.Password);
        Log("Diagnostic only: publisher Start was not invoked.");
    }

    private void Snapshot(string stage, WiFiDirectAdvertisement ad)
    {
        try { ReportCredential(stage, ad.LegacySettings.Ssid, ad.LegacySettings.Passphrase?.Password); }
        catch (Exception ex) { Error($"{stage} property read failed", ex); }
        Log($"{stage} flags: autonomousGO={ad.IsAutonomousGroupOwnerEnabled}; legacyEnabled={ad.LegacySettings.IsEnabled}; discoverability={ad.ListenStateDiscoverability}.");
    }

    private void ReportCredential(string stage, string? ssid, string? value)
    {
        int bytes = ssid is null ? -1 : Encoding.UTF8.GetByteCount(ssid);
        bool ssidValid = !string.IsNullOrWhiteSpace(ssid) && bytes <= 32;
        bool passValid = IsValidPassphrase(value);
        Log($"{stage}: ssidNull={ssid is null}; ssidEmpty={ssid is { Length: 0 }}; ssidUtf8Bytes={bytes}; directPrefix={ssid?.StartsWith("DIRECT-", StringComparison.Ordinal) == true}; credentialNull={value is null}; credentialEmpty={value is { Length: 0 }}; passwordLength={value?.Length ?? -1}; passwordPredicateValid={passValid}; ssidPredicateValid={ssidValid}.");
    }

    private static bool IsValid(string? ssid, string? value) => !string.IsNullOrWhiteSpace(ssid) && Encoding.UTF8.GetByteCount(ssid) <= 32 && IsValidPassphrase(value);

    private static bool IsValidPassphrase(string? value)
    {
        if (value is null || value.Length is < 8 or > 63) return false;
        return value.All(c => c >= 32 && c <= 126);
    }

    private void StatusChanged(WiFiDirectAdvertisementPublisher sender, WiFiDirectAdvertisementPublisherStatusChangedEventArgs args)
    {
        try
        {
            var status = args.Status; var error = args.Error;
            Log($"StatusChanged: {status} ({(int)status}); error={error} ({(int)error}).");
            if (status == WiFiDirectAdvertisementPublisherStatus.Aborted) { aborted = true; finish.Set(); }
            if (status == WiFiDirectAdvertisementPublisherStatus.Stopped) stopConfirmed.Set();
            if (status == WiFiDirectAdvertisementPublisherStatus.Started)
            {
                lock (sync) { if (!closing) queue.Add(CreateListener); }
            }
        }
        catch (Exception ex) { failure = true; Error("Status callback failed", ex); finish.Set(); }
    }

    private void CreateListener()
    {
        lock (sync) { if (closing) return; }
        listener = new WiFiDirectConnectionListener();
        listener.ConnectionRequested += ConnectionRequested;
        Log("Listener registered after Started.");
    }

    private async void ConnectionRequested(WiFiDirectConnectionListener sender, WiFiDirectConnectionRequestedEventArgs args)
    {
        Interlocked.Increment(ref pendingClients);
        try
        {
            using var request = args.GetConnectionRequest();
            var device = await WiFiDirectDevice.FromIdAsync(request.DeviceInformation.Id);
            if (device is null) { Log("Connection returned no device."); return; }
            lock (sync)
            {
                if (closing || clients.Count != 0) { device.Dispose(); return; }
                clients.Add(device);
            }
            Log($"Client status: {device.ConnectionStatus}; endpoint count: {device.GetConnectionEndpointPairs().Count}.");
        }
        catch (Exception ex) { Error("Connection callback failed", ex); }
        finally { Interlocked.Decrement(ref pendingClients); }
    }

    private void Shutdown()
    {
        try
        {
            if (listener is not null) listener.ConnectionRequested -= ConnectionRequested;
            lock (sync) { foreach (var device in clients) device.Dispose(); clients.Clear(); }
            if (Volatile.Read(ref pendingClients) != 0) { Log("Client operation still pending; OS cleanup is unconfirmed."); failure = true; }
            if (publisher is not null)
            {
                var state = publisher.Status;
                Log($"Before Stop property: {state} ({(int)state}).");
                if (startedCall && !aborted && state is not WiFiDirectAdvertisementPublisherStatus.Aborted and not WiFiDirectAdvertisementPublisherStatus.Stopped)
                {
                    publisher.Stop();
                    if (stopConfirmed.Wait(TimeSpan.FromSeconds(5))) Log("Publisher reported Stopped; OS cleanup remains unverified.");
                    else { Log("Stop returned but Stopped was not observed; recovery required."); failure = true; }
                }
                else if (aborted || state == WiFiDirectAdvertisementPublisherStatus.Aborted)
                {
                    Log("Publisher already Aborted; no Stop call. OS cleanup is unconfirmed.");
                    failure = true;
                }
                publisher.StatusChanged -= StatusChanged;
            }
        }
        catch (Exception ex) { failure = true; Error("Shutdown failed; recovery required", ex); }
        finally { queue.CompleteAdding(); }
    }

    public void Dispose() { /* Late native callbacks may still be in flight until process exit. */ }
}
