namespace PlayOnLAN.Core;

public enum HostKind { Apollo, Sunshine }
public enum HostPresence { NotDetected, Detected, Running, IdentityUnavailable }
public sealed record HostEvidence(HostKind Kind, string ExpectedExecutable, bool FileExists, string? Version, IReadOnlyList<string?> RunningPaths);
public sealed record HostStatus(HostKind Kind, HostPresence Presence, string? Version);
public sealed record DeclaredRunningHost(HostKind Kind, string? Version);
public static class StreamingHostInterpretation
{
    // PE version metadata is self-declared, not proof of publisher identity.
    public static HostKind? DeclaredProduct(string? productName) => productName?.Trim() switch
    {
        var name when string.Equals(name, "Apollo", StringComparison.OrdinalIgnoreCase) => HostKind.Apollo,
        var name when string.Equals(name, "Sunshine", StringComparison.OrdinalIgnoreCase) => HostKind.Sunshine,
        _ => null
    };

    // A process name alone is not enough to identify a Sunshine-compatible fork.
    public static bool HasUnmatchedProcess(IReadOnlyList<string?> runningPaths, IReadOnlyList<string> expectedPaths) =>
        runningPaths.Any(path => path is not null && !expectedPaths.Any(expected => string.Equals(path, expected, StringComparison.OrdinalIgnoreCase)));

    public static HostStatus Interpret(HostEvidence evidence)
    {
        bool running = evidence.RunningPaths.Any(path => path is not null && string.Equals(path, evidence.ExpectedExecutable, StringComparison.OrdinalIgnoreCase));
        bool uncertain = evidence.RunningPaths.Any(path => path is null);
        HostPresence presence = running ? HostPresence.Running : evidence.FileExists ? HostPresence.Detected : uncertain ? HostPresence.IdentityUnavailable : HostPresence.NotDetected;
        return new(evidence.Kind, presence, evidence.FileExists ? evidence.Version : null);
    }
}
