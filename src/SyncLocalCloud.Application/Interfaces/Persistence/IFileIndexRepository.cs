using SyncLocalCloud.Domain.Entities;

namespace SyncLocalCloud.Application.Interfaces.Persistence;

public interface IFileIndexRepository
{
    Task<SyncedFileEntry?> GetByPathAsync(Guid subspaceId, string normalizedRelativePath, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SyncDeltaLog>> GetDeltasAfterAsync(Guid subspaceId, long afterSequenceNumber, int limit = 500, CancellationToken cancellationToken = default);
    Task<long> GetLatestSequenceNumberAsync(Guid subspaceId, CancellationToken cancellationToken = default);
    Task AddFileEntryAsync(SyncedFileEntry entry, CancellationToken cancellationToken = default);
    Task AddDeltaLogAsync(SyncDeltaLog deltaLog, CancellationToken cancellationToken = default);
}
