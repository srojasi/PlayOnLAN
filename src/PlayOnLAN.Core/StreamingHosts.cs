namespace PlayOnLAN.Core;

public enum HostKind { Apollo, Sunshine }
public enum HostPresence { NotDetected, Detected, Running, IdentityUnavailable }
public sealed record HostEvidence(HostKind Kind, string ExpectedExecutable, bool FileExists, string? Version, IReadOnlyList<string?> RunningPaths);
public sealed record HostStatus(HostKind Kind, HostPresence Presence, string? Version);
public static class StreamingHostInterpretation
{
    public static HostStatus Interpret(HostEvidence evidence)
    {
        bool running = evidence.RunningPaths.Any(path => path is not null && string.Equals(path, evidence.ExpectedExecutable, StringComparison.OrdinalIgnoreCase));
        bool uncertain = evidence.RunningPaths.Any(path => path is null);
        HostPresence presence = running ? HostPresence.Running : evidence.FileExists ? HostPresence.Detected : uncertain ? HostPresence.IdentityUnavailable : HostPresence.NotDetected;
        return new(evidence.Kind, presence, evidence.FileExists ? evidence.Version : null);
    }
}
