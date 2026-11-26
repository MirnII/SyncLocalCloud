namespace SyncLocalCloud.Application.Interfaces.Sync;

public interface IFileSyncSuppressionTracker
{
    IDisposable Suppress(Guid userId, string normalizedRelativePath);
    bool IsSuppressed(Guid userId, string normalizedRelativePath);
}
