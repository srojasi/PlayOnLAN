using PlayOnLAN.Core;
using System.Net.NetworkInformation;
using System.Text;
using PlayOnLAN.Poc;

// REVIEW ARTIFACT: compiled, but not hardware-validated or authorized for radio operation.
// The user must approve each actual AP start/stop test separately.
if (args.Length == 0 || (args.Length == 1 && args[0] is "help" or "--help" or "-h"))
{
    Console.WriteLine("Commands: help, diagnose, validate, start [--minutes N] [--test-password]");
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
TimeSpan? duration = null;
bool testPassword = false;
if (args.Length == 0 || args[0] != "start")
{
    Console.Error.WriteLine("Unknown command. Use help. No access point was started.");
    Environment.ExitCode = 2;
    return;
}
for (int i = 1; i < args.Length; i++)
{
    if (args[i] == "--test-password" && !testPassword) testPassword = true;
    else if (args[i] == "--minutes" && duration is null && ++i < args.Length && int.TryParse(args[i], out int minutes) && minutes is >= 1 and <= 1440)
        duration = TimeSpan.FromMinutes(minutes);
    else { Console.Error.WriteLine("Invalid start options. No access point was started."); Environment.ExitCode = 2; return; }
}
if (Console.IsInputRedirected || Console.IsOutputRedirected)
{
    Console.Error.WriteLine("The AP test requires an interactive console. No access point was started.");
    Environment.ExitCode = 2;
    return;
}

var session = new SessionEngine(new PlayOnLAN.Windows.WindowsSessionPlatform());
void OnChanged() => SafeLog.Info($"Publisher: {session.PublisherStatus}; error: {session.PublisherError}; session: {session.State}; local endpoints: {string.Join(", ", session.LocalEndpoints)}");
void OnCancel(object? sender, ConsoleCancelEventArgs e) { e.Cancel = true; _ = session.StopAsync(); }
session.Changed += OnChanged;
Console.CancelKeyPress += OnCancel;
using var sessionTimeout = new CancellationTokenSource();
using var timeoutRegistration = sessionTimeout.Token.Register(() => { _ = session.StopAsync(); });
try
{
    session.Start(testPassword);
    Console.WriteLine("Starting publisher; success is not proof of a usable AP.");
    Console.WriteLine("SSID: PlayOnLAN. Type reveal to display password, or stop to exit.");
    Console.WriteLine(duration.HasValue ? $"Session limit: {duration.Value.TotalMinutes} minutes." : "Session limit: none.");
    if (duration.HasValue) sessionTimeout.CancelAfter(duration.Value);
    while (!session.StopRequested.IsCompleted)
    {
        Task<string?> input = Task.Run(Console.ReadLine);
        if (await Task.WhenAny(input, session.StopRequested) == session.StopRequested) break;
        string? command = await input;
        if (command is null || command.Equals("stop", StringComparison.OrdinalIgnoreCase)) break;
        if (command.Equals("reveal", StringComparison.OrdinalIgnoreCase)) Console.WriteLine($"Password: {session.Password}");
    }
}
finally
{
    SessionShutdown outcome = await session.StopAsync();
    Console.CancelKeyPress -= OnCancel;
    session.Changed -= OnChanged;
    if (outcome == SessionShutdown.Confirmed) SafeLog.Info("Publisher reported Stopped; managed cleanup confirmed.");
    else if (outcome == SessionShutdown.NotStarted) SafeLog.Info("Publisher was not started.");
    else { SafeLog.Error($"{session.FailureReason} Recovery required; check Wi-Fi in Windows Settings."); Environment.ExitCode = 1; }
}
