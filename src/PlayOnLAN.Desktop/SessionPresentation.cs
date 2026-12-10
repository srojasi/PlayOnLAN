using System.Net;
using PlayOnLAN.Core;

namespace PlayOnLAN.Desktop;

internal sealed record SessionPresentation(string State, string Description, string Link, string Network, string HostIp, string Clients)
{
    public static SessionPresentation From(SessionState state, PublisherStatus publisher, string error, IReadOnlyList<string> endpoints)
    {
        string label = state switch
        {
            SessionState.Normal => "Normal mode",
            SessionState.Preparing => "Preparing network",
            SessionState.Starting => "Starting network",
            SessionState.WaitingForClient => "Waiting for a client",
            SessionState.ClientConnected => "Client connected",
            SessionState.Stopping => "Stopping network",
            SessionState.RecoveryRequired => "Recovery required",
            _ => "Unknown"
        };
        string description = state == SessionState.RecoveryRequired
            ? "The network stopped unexpectedly or cleanup could not be confirmed. Check Wi-Fi in Windows Settings."
            : error is not ("" or "Success") ? "Windows reported a network error." : publisher switch
            {
                PublisherStatus.Created => "Network publisher is not ready yet.",
                PublisherStatus.Started => "Network publisher is active.",
                PublisherStatus.Stopped => "Network publisher has stopped.",
                PublisherStatus.Aborted => "Network publisher stopped unexpectedly.",
                _ => "Network publisher status is unknown."
            };
        string link = state switch
        {
            SessionState.ClientConnected => "Client connected",
            SessionState.WaitingForClient => "Waiting for client",
            _ => "Disconnected"
        };
        string network = state switch
        {
            SessionState.Starting => "Starting",
            SessionState.Preparing => "Preparing",
            SessionState.WaitingForClient or SessionState.ClientConnected when publisher == PublisherStatus.Started => "Active",
            SessionState.ClientConnected => "Starting",
            SessionState.Stopping => "Stopping",
            SessionState.Normal => "Not running",
            _ => "Unknown"
        };
        string host = "Unknown";
        if (state == SessionState.ClientConnected)
        {
            var addresses = endpoints.Where(value => IPAddress.TryParse(value, out _)).Distinct().ToArray();
            if (addresses.Length > 0) host = string.Join(", ", addresses);
        }
        string clients = state switch
        {
            SessionState.ClientConnected => "1 connected",
            SessionState.WaitingForClient => "None detected",
            _ => "Unknown"
        };
        return new(label, description, link, network, host, clients);
    }
}
