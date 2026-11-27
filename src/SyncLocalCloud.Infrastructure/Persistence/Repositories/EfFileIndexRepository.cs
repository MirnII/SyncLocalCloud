using Microsoft.EntityFrameworkCore;
using SyncLocalCloud.Application.Interfaces.Persistence;
using SyncLocalCloud.Domain.Entities;

namespace SyncLocalCloud.Infrastructure.Persistence.Repositories;

public sealed class EfFileIndexRepository(SyncDbContext dbContext) : IFileIndexRepository
{
    public Task<SyncedFileEntry?> GetByPathAsync(
        Guid subspaceId,
        string normalizedRelativePath,
        CancellationToken cancellationToken = default) =>
        dbContext.FileEntries
            .FirstOrDefaultAsync(
                f => f.SubspaceId == subspaceId && f.RelativePath == normalizedRelativePath,
                cancellationToken);

    public async Task<IReadOnlyList<SyncDeltaLog>> GetDeltasAfterAsync(
        Guid subspaceId,
        long afterSequenceNumber,
        int limit = 500,
        CancellationToken cancellationToken = default)
    {
        return await dbContext.DeltaLogs
            .AsNoTracking()
            .Where(d => d.SubspaceId == subspaceId && d.SequenceNumber > afterSequenceNumber)
            .OrderBy(d => d.SequenceNumber)
            .Take(limit)
            .ToListAsync(cancellationToken);
    }

    public async Task<long> GetLatestSequenceNumberAsync(Guid subspaceId, CancellationToken cancellationToken = default)
    {
        return await dbContext.DeltaLogs
            .Where(d => d.SubspaceId == subspaceId)
            .MaxAsync(d => (long?)d.SequenceNumber, cancellationToken) ?? 0L;
    }

    public async Task AddFileEntryAsync(SyncedFileEntry entry, CancellationToken cancellationToken = default) =>
        await dbContext.FileEntries.AddAsync(entry, cancellationToken);

    public async Task AddDeltaLogAsync(SyncDeltaLog deltaLog, CancellationToken cancellationToken = default) =>
        await dbContext.DeltaLogs.AddAsync(deltaLog, cancellationToken);
}
