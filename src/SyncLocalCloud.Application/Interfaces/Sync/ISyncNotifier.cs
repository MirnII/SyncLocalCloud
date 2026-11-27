namespace SyncLocalCloud.Application.Interfaces.Sync;


public interface ISyncNotifier
{
    Task NotifySubspaceUpdatedAsync(
        Guid userId,
        long latestSequenceNumber,
        Guid? excludeDeviceId = null,
        CancellationToken cancellationToken = default);
}
