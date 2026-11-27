namespace SyncLocalCloud.Application.Interfaces.Sync;

public enum DiskChangeKind
{
    CreatedOrModified = 1,
    Deleted = 2
}

public sealed record DiskFileChangedEvent(
    string SubspaceRootRelativePath,
    string NormalizedRelativePath,
    DiskChangeKind Kind,
    DateTimeOffset DetectedAtUtc);

public interface IDiskChangeHandler
{
    Task HandleAsync(DiskFileChangedEvent changeEvent, CancellationToken cancellationToken = default);
}
