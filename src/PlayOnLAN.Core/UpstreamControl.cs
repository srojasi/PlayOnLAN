namespace PlayOnLAN.Core;

public enum UpstreamPreparation { AlreadyOffline, Disconnected, Failed, Uncertain }
public enum UpstreamRestoration { Restored, UserChangedNetwork, Failed }

// Implementations own a single verified association and must never infer ownership
// from an accepted native call. Failed means no transition was initiated; Uncertain
// means one may still be in flight and must be treated as requiring manual recovery.
public interface IUpstreamControl
{
    Task<UpstreamPreparation> DisconnectAsync(CancellationToken cancellationToken);
    Task<UpstreamRestoration> RestoreAsync(CancellationToken cancellationToken);
}
