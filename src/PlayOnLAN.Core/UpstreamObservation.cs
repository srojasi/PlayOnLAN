namespace PlayOnLAN.Core;

// Observations are deliberately separate from session ownership and never authorize a network change.
public enum UpstreamAvailability { Connected, Offline, Unavailable }
public sealed record UpstreamCandidate(bool Physical, bool Connected, bool Known, string? Profile);
public sealed record UpstreamObservation(UpstreamAvailability Availability, string? Profile, string? Ssid = null);
public sealed record ConnectionProfileCandidate(Guid InterfaceId, bool IsWlan, bool Connected);

public static class UpstreamInterpretation
{
    public static string? ReadOptionalSsid(Func<string?> read)
    {
        try { return read(); }
        catch (Exception error) when (error is UnauthorizedAccessException or System.Runtime.InteropServices.COMException or InvalidOperationException) { return null; }
    }
    // This selection is only for optional display, never for WLAN restoration.
    public static int? SelectConnectedProfile(Guid interfaceId, IReadOnlyList<ConnectionProfileCandidate> candidates)
    {
        if (interfaceId == Guid.Empty) return null;
        var matches = candidates.Select((value, index) => (value, index))
            .Where(item => item.value.IsWlan && item.value.Connected && item.value.InterfaceId == interfaceId)
            .Select(item => item.index).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }
    // WLAN interface state 1 is connected, 4 is disconnected. This observation
    // does not identify the saved WLAN profile or authorize disconnect by itself.
    public static WlanSnapshot FromInterfaceState(Guid interfaceId, int state) => new(interfaceId, state switch
    {
        1 => UpstreamAvailability.Connected,
        4 => UpstreamAvailability.Offline,
        _ => UpstreamAvailability.Unavailable
    }, null);
    // No adapter selection is needed when every identifiable physical WLAN is
    // already offline. Multiple adapters with any other state remain ambiguous.
    public static WlanSnapshot? SelectPhysical(IReadOnlyList<WlanSnapshot> candidates)
    {
        if (candidates.Any(candidate => candidate.InterfaceId == Guid.Empty) || candidates.Select(candidate => candidate.InterfaceId).Distinct().Count() != candidates.Count) return null;
        if (candidates.Count == 1) return candidates[0];
        if (candidates.Count > 1 && candidates.All(candidate => candidate.Availability == UpstreamAvailability.Offline))
            return new(Guid.Empty, UpstreamAvailability.Offline, null);
        return null;
    }
    public static WlanSnapshot? SelectPhysical(IReadOnlyList<WlanSnapshot> candidates, Guid selectedInterface)
    {
        if (selectedInterface == Guid.Empty || candidates.Any(candidate => candidate.InterfaceId == Guid.Empty) || candidates.Select(candidate => candidate.InterfaceId).Distinct().Count() != candidates.Count) return null;
        return candidates.SingleOrDefault(candidate => candidate.InterfaceId == selectedInterface);
    }

    public static UpstreamObservation Interpret(IReadOnlyList<UpstreamCandidate> candidates, bool complete)
    {
        if (!complete || candidates.Any(c => !c.Known)) return new(UpstreamAvailability.Unavailable, null);
        var physical = candidates.Where(c => c.Physical).ToArray();
        if (physical.Length == 0) return new(UpstreamAvailability.Unavailable, null);
        var connected = physical.Where(c => c.Connected).ToArray();
        if (connected.Length == 0) return new(UpstreamAvailability.Offline, null);
        if (connected.Length != 1 || string.IsNullOrWhiteSpace(connected[0].Profile)) return new(UpstreamAvailability.Unavailable, null);
        return new(UpstreamAvailability.Connected, connected[0].Profile);
    }
}
