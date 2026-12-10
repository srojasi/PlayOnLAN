using PlayOnLAN.Core;
using Windows.Devices.WiFiDirect;

namespace PlayOnLAN.Windows;

// WinRT owns radio behavior; all admission and lifecycle policy lives in SessionEngine.
public sealed class WindowsSessionPlatform : ISessionPlatform
{
    private readonly WiFiDirectAdvertisementPublisher publisher = new();
    private readonly WiFiDirectConnectionListener listener = new();
    public event Action<PublisherStatus, string>? PublisherChanged;
    public event Action<Func<Task<SessionClient?>>, Action>? ClientRequested;

    public WindowsSessionPlatform()
    {
        publisher.StatusChanged += OnStatusChanged;
        listener.ConnectionRequested += OnConnectionRequested;
    }
    public void Start(string ssid, string password)
    {
        publisher.Advertisement.IsAutonomousGroupOwnerEnabled = true;
        publisher.Advertisement.LegacySettings.IsEnabled = true;
        publisher.Advertisement.LegacySettings.Ssid = ssid;
        publisher.Advertisement.LegacySettings.Passphrase.Password = password;
        publisher.Start();
    }
    public void Stop() => publisher.Stop();
    public void DetachClientHandler() => listener.ConnectionRequested -= OnConnectionRequested;
    public void DetachPublisherHandler() => publisher.StatusChanged -= OnStatusChanged;
    private void OnStatusChanged(WiFiDirectAdvertisementPublisher sender, WiFiDirectAdvertisementPublisherStatusChangedEventArgs args)
    {
        PublisherStatus? status = args.Status switch
        {
            WiFiDirectAdvertisementPublisherStatus.Started => PublisherStatus.Started,
            WiFiDirectAdvertisementPublisherStatus.Stopped => PublisherStatus.Stopped,
            WiFiDirectAdvertisementPublisherStatus.Aborted => PublisherStatus.Aborted,
            _ => null
        };
        if (status.HasValue) PublisherChanged?.Invoke(status.Value, args.Error.ToString());
    }
    private void OnConnectionRequested(WiFiDirectConnectionListener sender, WiFiDirectConnectionRequestedEventArgs args)
    {
        try
        {
            var request = args.GetConnectionRequest();
            if (ClientRequested is null) { request.Dispose(); return; }
            ClientRequested.Invoke(async () =>
            {
                using (request)
                {
                    WiFiDirectDevice? device = await WiFiDirectDevice.FromIdAsync(request.DeviceInformation.Id);
                    if (device is null) return null;
                    try
                    {
                        var pairs = device.GetConnectionEndpointPairs();
                        var endpoints = pairs.Select(pair => pair.LocalHostName?.CanonicalName ?? "unknown").ToArray();
                        string[] remoteEndpoints;
                        try { remoteEndpoints = pairs.Select(pair => pair.RemoteHostName?.CanonicalName ?? "unknown").ToArray(); }
                        catch { remoteEndpoints = Array.Empty<string>(); } // Optional diagnostics must not reject the client.
                        return new SessionClient(new WindowsClientConnection(device), endpoints, remoteEndpoints);
                    }
                    catch { device.Dispose(); throw; }
                }
            }, request.Dispose);
        }
        catch (Exception error)
        {
            try { Console.Error.WriteLine($"Connection processing failed: {error.GetType().Name} (0x{error.HResult:X8})."); } catch (IOException) { }
        }
    }
}

internal sealed class WindowsClientConnection : IClientConnection
{
    private readonly WiFiDirectDevice device;
    public WindowsClientConnection(WiFiDirectDevice device)
    {
        this.device = device;
        device.ConnectionStatusChanged += OnConnectionStatusChanged;
    }
    public event Action? Disconnected;
    public bool IsConnected => device.ConnectionStatus == WiFiDirectConnectionStatus.Connected;
    private void OnConnectionStatusChanged(WiFiDirectDevice sender, object args)
    {
        try { if (!IsConnected) Disconnected?.Invoke(); }
        catch (Exception error)
        {
            try { Console.Error.WriteLine($"Client status processing failed: {error.GetType().Name} (0x{error.HResult:X8})."); } catch (IOException) { }
            Disconnected?.Invoke();
        }
    }
    public void Dispose()
    {
        try { device.ConnectionStatusChanged -= OnConnectionStatusChanged; }
        finally { device.Dispose(); }
    }
}
