using SyncLocalCloud.Application.Interfaces.Persistence;
using SyncLocalCloud.Application.Interfaces.Security;
using SyncLocalCloud.Application.Interfaces.Sync;
using SyncLocalCloud.Domain.Common;
using SyncLocalCloud.Domain.Entities;
using SyncLocalCloud.Domain.Enums;
using SyncLocalCloud.Domain.Interfaces;

namespace SyncLocalCloud.Application.Features.Sync;

public sealed class FileSyncService(
    IUserRepository userRepository,
    IFileIndexRepository fileIndexRepository,
    IStorageProvider storageProvider,
    IFileHasher fileHasher,
    IFileSyncSuppressionTracker suppressionTracker,
    ISyncNotifier syncNotifier,
    IUnitOfWork unitOfWork)
{
    public async Task WriteChunkAsync(UploadChunkCommand command, CancellationToken cancellationToken = default)
    {
        if (command.Offset < 0)
            throw new DomainException("CHUNK_INVALID_OFFSET", "Смещение чанка не может быть отрицательным.");

        var user = await GetActiveUserAsync(command.UserId, cancellationToken);
        var normalizedPath = user.Subspace.NormalizeAndValidateRelativePath(command.RelativePath);

        // Предварительная проверка квоты до записи чанка на диск
        var projectedSize = command.Offset + (command.ChunkStream.CanSeek ? command.ChunkStream.Length : 0);
        var existingEntry = await fileIndexRepository.GetByPathAsync(user.Subspace.Id, normalizedPath, cancellationToken);
        var previousSize = existingEntry is { IsDeleted: false } ? existingEntry.SizeBytes : 0L;

        if (projectedSize > previousSize && !user.Subspace.CanAccommodate(projectedSize - previousSize))
            throw new DomainException("SUBSPACE_QUOTA_EXCEEDED", "Недостаточно свободного места в подпространстве пользователя.");

        // Подавляем события FileSystemWatcher на время записи чанка

        using (suppressionTracker.Suppress(user.Subspace.RootRelativePath, normalizedPath))

        {
            await storageProvider.WriteChunkAsync(
                user.Subspace.RootRelativePath,
                normalizedPath,
                command.Offset,
                command.ChunkStream,
                cancellationToken);
        }
    }

    public async Task<CommitUploadResult> CommitUploadAsync(CommitUploadCommand command, CancellationToken cancellationToken = default)
    {
        var initialUser = await GetActiveUserAsync(command.UserId, cancellationToken);
        var normalizedPath = initialUser.Subspace.NormalizeAndValidateRelativePath(command.RelativePath);

        if (!await storageProvider.FileExistsAsync(initialUser.Subspace.RootRelativePath, normalizedPath, cancellationToken))
            throw new DomainException("FILE_NOT_FOUND_ON_STORAGE", "Загруженный файл не найден в хранилище для финализации.");

        var actualSize = await storageProvider.GetFileSizeAsync(initialUser.Subspace.RootRelativePath, normalizedPath, cancellationToken);

        string actualHash;
        await using (var readStream = await storageProvider.OpenReadAsync(initialUser.Subspace.RootRelativePath, normalizedPath, cancellationToken))
        {
            actualHash = await fileHasher.ComputeSha256Async(readStream, cancellationToken);
        }

        if (!actualHash.Equals(command.ExpectedSha256Hash.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            using (suppressionTracker.Suppress(initialUser.Subspace.RootRelativePath, normalizedPath))
            {
                await storageProvider.DeleteFileAsync(initialUser.Subspace.RootRelativePath, normalizedPath, cancellationToken);
            }
            throw new DomainException("FILE_HASH_MISMATCH", "Контрольная сумма SHA-256 загруженного файла не совпадает с ожидаемой.");
        }

        SyncedFileEntry? committedEntry = null;
        SyncDeltaLog? committedDelta = null;

        await unitOfWork.ExecuteWithConcurrencyRetryAsync(async () =>
        {
            var user = await GetActiveUserAsync(command.UserId, cancellationToken);
            var existingEntry = await fileIndexRepository.GetByPathAsync(user.Subspace.Id, normalizedPath, cancellationToken);

            // Если этот же файл с тем же хешем уже зафиксирован параллельным запросом — просто возвращаем его
            if (existingEntry is { IsDeleted: false } &&
                existingEntry.Sha256Hash.Equals(actualHash, StringComparison.OrdinalIgnoreCase))
            {
                committedEntry = existingEntry;
                var latestSeq = await fileIndexRepository.GetLatestSequenceNumberAsync(user.Subspace.Id, cancellationToken);
                committedDelta = SyncDeltaLog.Record(user.Subspace.Id, existingEntry, SyncOperationType.Modified, command.DeviceId);
                return;
            }

            var oldSize = existingEntry is { IsDeleted: false } ? existingEntry.SizeBytes : 0L;
            var sizeDelta = actualSize - oldSize;

            user.Subspace.ApplyUsageDelta(sizeDelta);

            SyncedFileEntry entry;
            SyncOperationType operation;

            if (existingEntry is null)
            {
                entry = SyncedFileEntry.CreateNew(
                    user.Subspace.Id,
                    normalizedPath,
                    actualHash,
                    actualSize,
                    command.LastModifiedUtc);

                await fileIndexRepository.AddFileEntryAsync(entry, cancellationToken);
                operation = SyncOperationType.Created;
            }
            else
            {
                operation = existingEntry.IsDeleted ? SyncOperationType.Created : SyncOperationType.Modified;
                existingEntry.UpdateContent(actualHash, actualSize, command.LastModifiedUtc);
                entry = existingEntry;
            }

            var deltaLog = SyncDeltaLog.Record(user.Subspace.Id, entry, operation, command.DeviceId);
            await fileIndexRepository.AddDeltaLogAsync(deltaLog, cancellationToken);

            await unitOfWork.SaveChangesAsync(cancellationToken);

            committedEntry = entry;
            committedDelta = deltaLog;
        }, cancellationToken: cancellationToken);

        await syncNotifier.NotifySubspaceUpdatedAsync(
            initialUser.Id,
            committedDelta!.SequenceNumber,
            excludeDeviceId: command.DeviceId,
            cancellationToken);

        return new CommitUploadResult(
            committedEntry!.Id,
            committedEntry.RelativePath,
            committedEntry.Sha256Hash,
            committedEntry.SizeBytes,
            committedEntry.Version,
            committedDelta.SequenceNumber);
    }

    public async Task<FileDownloadDescriptor> OpenDownloadAsync(
        Guid userId,
        string relativePath,
        CancellationToken cancellationToken = default)
    {
        var user = await GetActiveUserAsync(userId, cancellationToken);
        var normalizedPath = user.Subspace.NormalizeAndValidateRelativePath(relativePath);

        var entry = await fileIndexRepository.GetByPathAsync(user.Subspace.Id, normalizedPath, cancellationToken);
        if (entry is null || entry.IsDeleted)
            throw new DomainException("FILE_NOT_FOUND", "Файл не найден или был удалён.");

        if (!await storageProvider.FileExistsAsync(user.Subspace.RootRelativePath, normalizedPath, cancellationToken))
            throw new DomainException("FILE_MISSING_ON_DISK", "Файл отсутствует на физическом диске сервера.");

        var stream = await storageProvider.OpenReadAsync(user.Subspace.RootRelativePath, normalizedPath, cancellationToken);

        return new FileDownloadDescriptor(
            stream,
            entry.RelativePath,
            entry.Sha256Hash,
            entry.SizeBytes,
            entry.Version,
            entry.LastModifiedUtc);
    }

    public async Task<long> DeleteFileAsync(DeleteFileCommand command, CancellationToken cancellationToken = default)
    {
        var user = await GetActiveUserAsync(command.UserId, cancellationToken);
        var normalizedPath = user.Subspace.NormalizeAndValidateRelativePath(command.RelativePath);

        var entry = await fileIndexRepository.GetByPathAsync(user.Subspace.Id, normalizedPath, cancellationToken);
        if (entry is null || entry.IsDeleted)
            return await fileIndexRepository.GetLatestSequenceNumberAsync(user.Subspace.Id, cancellationToken);

        var freedBytes = entry.SizeBytes;

        using (suppressionTracker.Suppress(user.Subspace.RootRelativePath, normalizedPath))

        {
            await storageProvider.DeleteFileAsync(user.Subspace.RootRelativePath, normalizedPath, cancellationToken);
        }

        entry.MarkAsDeleted(DateTimeOffset.UtcNow);
        user.Subspace.ApplyUsageDelta(-freedBytes);

        var deltaLog = SyncDeltaLog.Record(user.Subspace.Id, entry, SyncOperationType.Deleted, command.DeviceId);
        await fileIndexRepository.AddDeltaLogAsync(deltaLog, cancellationToken);

        await unitOfWork.SaveChangesAsync(cancellationToken);

        await syncNotifier.NotifySubspaceUpdatedAsync(
            user.Id,
            deltaLog.SequenceNumber,
            excludeDeviceId: command.DeviceId,
            cancellationToken);

        return deltaLog.SequenceNumber;
    }

    public async Task<DeltaFeedResponse> GetDeltaFeedAsync(
        Guid userId,
        long afterSequenceNumber,
        int limit = 200,
        CancellationToken cancellationToken = default)
    {
        var safeLimit = Math.Clamp(limit, 1, 1000);
        var user = await GetActiveUserAsync(userId, cancellationToken);

        var deltas = await fileIndexRepository.GetDeltasAfterAsync(
            user.Subspace.Id,
            afterSequenceNumber,
            safeLimit + 1,
            cancellationToken);

        var hasMore = deltas.Count > safeLimit;
        var page = hasMore ? deltas.Take(safeLimit).ToList() : deltas.ToList();

        var items = new List<DeltaItemDto>(page.Count);
        foreach (var delta in page)
        {
            var currentEntry = await fileIndexRepository.GetByPathAsync(user.Subspace.Id, delta.RelativePath, cancellationToken);
            items.Add(new DeltaItemDto(
                delta.SequenceNumber,
                delta.FileEntryId,
                delta.RelativePath,
                delta.Operation,
                delta.FileVersion,
                delta.SourceDeviceId,
                delta.OccurredAtUtc,
                currentEntry?.Sha256Hash,
                currentEntry?.SizeBytes ?? 0L,
                currentEntry?.IsDeleted ?? (delta.Operation == SyncOperationType.Deleted)));
        }

        var maxSeq = page.Count > 0
            ? page[^1].SequenceNumber
            : await fileIndexRepository.GetLatestSequenceNumberAsync(user.Subspace.Id, cancellationToken);

        return new DeltaFeedResponse(maxSeq, hasMore, items);
    }

    private async Task<UserAccount> GetActiveUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await userRepository.GetByIdWithDetailsAsync(userId, cancellationToken)
?? throw new DomainException("USER_NOT_FOUND", "Пользователь не найден.");
        if (!user.IsActive)
            throw new DomainException("USER_DEACTIVATED", "Учётная запись пользователя деактивирована.");
        return user;
    }
}