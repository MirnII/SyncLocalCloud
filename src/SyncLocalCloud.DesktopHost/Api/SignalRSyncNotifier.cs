using Microsoft.AspNetCore.SignalR;
using SyncLocalCloud.Application.Interfaces.Sync;

namespace SyncLocalCloud.DesktopHost.Api;

public sealed class SignalRSyncNotifier(IHubContext<SyncHub> hubContext) : ISyncNotifier
{
    public Task NotifySubspaceUpdatedAsync(
        Guid userId,
        long latestSequenceNumber,
        Guid? excludeDeviceId = null,
        CancellationToken cancellationToken = default)
    {
        return hubContext.Clients
            .Group(SyncHub.BuildUserGroup(userId))
            .SendAsync(
                "SubspaceUpdated",
                new { LatestSequenceNumber = latestSequenceNumber, ExcludeDeviceId = excludeDeviceId },
                cancellationToken);
    }
}
