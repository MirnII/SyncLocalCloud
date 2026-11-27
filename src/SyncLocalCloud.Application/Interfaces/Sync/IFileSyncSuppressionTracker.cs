namespace SyncLocalCloud.Application.Interfaces.Sync;

public interface IFileSyncSuppressionTracker
{
    IDisposable Suppress(string subspaceRootRelativePath, string normalizedRelativePath);
    bool IsSuppressed(string subspaceRootRelativePath, string normalizedRelativePath);
}
