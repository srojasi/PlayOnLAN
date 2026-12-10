using System.Net;

namespace PlayOnLAN.Core;

public enum ObservationState { Observed, Unavailable, Unsupported, AccessDenied, Unknown }
public sealed record Observation<T>(ObservationState State, T? Value, string Source, DateTimeOffset Timestamp)
{
    public static Observation<T> Create(ObservationState state, T? value, string source) => new(state, value, source, DateTimeOffset.UtcNow);
}
public sealed record InterfaceCandidate(string Id, string Name, string Description, IReadOnlyList<IPAddress> Addresses, long SpeedBitsPerSecond);
public sealed record WirelessCapability(string Id, string Description, Observation<string> SupportedPhys);
public sealed record WirelessSnapshot(
    Observation<string> SessionInterface,
    Observation<string> SessionInterfaceId,
    Observation<string> InterfaceLinkRate,
    Observation<string> GoBand,
    Observation<string> GoChannel,
    Observation<string> GoFrequency,
    Observation<string> GoChannelWidth,
    Observation<string> GoTransmitRate,
    Observation<string> GoReceiveRate,
    Observation<string> GoSignal,
    Observation<string> PhysicalAdapter,
    Observation<string> DriverVersion,
    Observation<string> SupportedBands,
    Observation<string> GoCapability,
    Observation<string> WlanInventory,
    IReadOnlyList<WirelessCapability> WlanInterfaces);

public static class WirelessInterpretation
{
    // Only exact IP address matches from the active WinRT endpoint are accepted.
    public static InterfaceCandidate? SelectSessionInterface(IEnumerable<string> endpoints, IEnumerable<InterfaceCandidate> interfaces)
    {
        var addresses = endpoints.Select(x => IPAddress.TryParse(x, out var address) ? address : null)
            .Where(x => x is not null && !IPAddress.IsLoopback(x) && !x.Equals(IPAddress.Any) && !x.Equals(IPAddress.IPv6Any))
            .ToArray();
        var matches = interfaces.Where(candidate => candidate.Addresses.Any(address => addresses.Any(address.Equals))).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }
    public static ObservationState FromWindowsError(uint error) => error switch
    {
        0 => ObservationState.Observed,
        5 => ObservationState.AccessDenied,
        50 or 120 => ObservationState.Unsupported,
        1168 or 5023 or 1062 => ObservationState.Unavailable,
        _ => ObservationState.Unknown
    };
    public static string DescribePhy(int code) => code switch
    {
        1 => "FHSS", 2 => "DSSS", 3 => "IR", 4 => "802.11a", 5 => "802.11b", 6 => "802.11g",
        7 => "802.11n", 8 => "802.11ac", 9 => "802.11ad", 10 => "802.11ax", 11 => "802.11be",
        _ => $"Unknown PHY ({code})"
    };
    public static string FormatLinkRate(long bitsPerSecond) => bitsPerSecond <= 0 ? "Unknown" : $"{bitsPerSecond / 1_000_000d:0.##} Mbps";
}
