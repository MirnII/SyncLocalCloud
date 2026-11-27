using SyncLocalCloud.Application.Interfaces.Persistence;
using SyncLocalCloud.Application.Interfaces.Security;
using SyncLocalCloud.Application.Interfaces.Sync;
using SyncLocalCloud.Domain.Entities;
using SyncLocalCloud.Domain.Enums;
using SyncLocalCloud.Domain.Interfaces;

namespace SyncLocalCloud.Application.Features.Sync;


public sealed class DiskChangeEventHandler(
    IUserRepository userRepository,
    IFileIndexRepository fileIndexRepository,
    IStorageProvider storageProvider,
    IFileHasher fileHasher,
    ISyncNotifier syncNotifier,
    IUnitOfWork unitOfWork) : IDiskChangeHandler
{
    public async Task HandleAsync(DiskFileChangedEvent changeEvent, CancellationToken cancellationToken = default)
    {
        var user = await userRepository.GetBySubspaceRootPathAsync(changeEvent.SubspaceRootRelativePath, cancellationToken);
        if (user is null || !user.IsActive)
            return;

        string normalizedPath;
        try
        {
            normalizedPath = user.Subspace.NormalizeAndValidateRelativePath(changeEvent.NormalizedRelativePath);
        }
        catch
        {
            return; // Игнорируем некорректные пути
        }

        var existingEntry = await fileIndexRepository.GetByPathAsync(user.Subspace.Id, normalizedPath, cancellationToken);

        if (changeEvent.Kind == DiskChangeKind.Deleted)
        {
            if (existingEntry is null || existingEntry.IsDeleted)
                return;

            var freedBytes = existingEntry.SizeBytes;
            existingEntry.MarkAsDeleted(changeEvent.DetectedAtUtc);
            user.Subspace.ApplyUsageDelta(-freedBytes);

            var deleteDelta = SyncDeltaLog.Record(user.Subspace.Id, existingEntry, SyncOperationType.Deleted, sourceDeviceId: null);
            await fileIndexRepository.AddDeltaLogAsync(deleteDelta, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);

            await syncNotifier.NotifySubspaceUpdatedAsync(user.Id, deleteDelta.SequenceNumber, excludeDeviceId: null, cancellationToken);
            return;
        }

        // Событие CreatedOrModified: проверяем, что файл действительно существует на диске
        if (!await storageProvider.FileExistsAsync(user.Subspace.RootRelativePath, normalizedPath, cancellationToken))
            return;

        var sizeBytes = await storageProvider.GetFileSizeAsync(user.Subspace.RootRelativePath, normalizedPath, cancellationToken);
        string sha256;
        await using (var stream = await storageProvider.OpenReadAsync(user.Subspace.RootRelativePath, normalizedPath, cancellationToken))
        {
            sha256 = await fileHasher.ComputeSha256Async(stream, cancellationToken);
        }

        // Если файл уже проиндексирован с тем же самым SHA-256 (например, сменилось только время доступа) — пропускаем
        if (existingEntry is { IsDeleted: false } &&
            existingEntry.Sha256Hash.Equals(sha256, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var oldSize = existingEntry is { IsDeleted: false } ? existingEntry.SizeBytes : 0L;
        var deltaBytes = sizeBytes - oldSize;

        // Если пользователь скопировал на диск ПК больше файлов, чем позволяет квота, фиксируем факт без падения фонового сервиса
        if (user.Subspace.CanAccommodate(deltaBytes))
        {
            user.Subspace.ApplyUsageDelta(deltaBytes);
        }

        SyncedFileEntry entry;
        SyncOperationType operation;

        if (existingEntry is null)
        {
            entry = SyncedFileEntry.CreateNew(
                user.Subspace.Id,
                normalizedPath,
                sha256,
                sizeBytes,
                changeEvent.DetectedAtUtc);

            await fileIndexRepository.AddFileEntryAsync(entry, cancellationToken);
            operation = SyncOperationType.Created;
        }
        else
        {
            operation = existingEntry.IsDeleted ? SyncOperationType.Created : SyncOperationType.Modified;
            existingEntry.UpdateContent(sha256, sizeBytes, changeEvent.DetectedAtUtc);
            entry = existingEntry;
        }

        var deltaLog = SyncDeltaLog.Record(user.Subspace.Id, entry, operation, sourceDeviceId: null);
        await fileIndexRepository.AddDeltaLogAsync(deltaLog, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await syncNotifier.NotifySubspaceUpdatedAsync(user.Id, deltaLog.SequenceNumber, excludeDeviceId: null, cancellationToken);
    }
}