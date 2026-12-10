namespace PlayOnLAN.Core;

// Observations are deliberately separate from session ownership and never authorize a network change.
public enum UpstreamAvailability { Connected, Offline, Unavailable }
public sealed record UpstreamCandidate(bool Physical, bool Connected, bool Known, string? Profile);
public sealed record UpstreamObservation(UpstreamAvailability Availability, string? Profile);

public static class UpstreamInterpretation
{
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
