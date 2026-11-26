using SyncLocalCloud.Domain.Common;

namespace SyncLocalCloud.Domain.Entities;

public sealed class SyncedFileEntry : BaseEntity
{
    public Guid SubspaceId { get; private set; }
    public string RelativePath { get; private set; } = string.Empty;
    public string Sha256Hash { get; private set; } = string.Empty;
    public long SizeBytes { get; private set; }
    public long Version { get; private set; }
    public DateTimeOffset LastModifiedUtc { get; private set; }
    public bool IsDeleted { get; private set; }

    private SyncedFileEntry() { }

    public static SyncedFileEntry CreateNew(
        Guid subspaceId,
        string normalizedRelativePath,
        string sha256Hash,
        long sizeBytes,
        DateTimeOffset lastModifiedUtc)
    {
        ValidateFileMetadata(normalizedRelativePath, sha256Hash, sizeBytes);

        return new SyncedFileEntry
        {
            SubspaceId = subspaceId,
            RelativePath = normalizedRelativePath,
            Sha256Hash = sha256Hash.ToLowerInvariant(),
            SizeBytes = sizeBytes,
            Version = 1,
            LastModifiedUtc = lastModifiedUtc,
            IsDeleted = false
        };
    }

    public void UpdateContent(string newSha256Hash, long newSizeBytes, DateTimeOffset lastModifiedUtc)
    {
        ValidateFileMetadata(RelativePath, newSha256Hash, newSizeBytes);

        Sha256Hash = newSha256Hash.ToLowerInvariant();
        SizeBytes = newSizeBytes;
        LastModifiedUtc = lastModifiedUtc;
        IsDeleted = false;
        Version++;
        MarkUpdated();
    }

    /// <summary>
    /// Переводит запись в состояние Tombstone (мягкое удаление), чтобы другие устройства
    /// при следующей синхронизации удалили локальную копию, а не загрузили её повторно.
    /// </summary>
    public void MarkAsDeleted(DateTimeOffset deletedAtUtc)
    {
        if (IsDeleted) return;

        IsDeleted = true;
        Sha256Hash = string.Empty;
        SizeBytes = 0;
        LastModifiedUtc = deletedAtUtc;
        Version++;
        MarkUpdated();
    }

    private static void ValidateFileMetadata(string relativePath, string sha256Hash, long sizeBytes)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
            throw new DomainException("FILE_INVALID_PATH", "Путь к файлу не может быть пустым.");

        if (string.IsNullOrWhiteSpace(sha256Hash) || sha256Hash.Length != 64)
            throw new DomainException("FILE_INVALID_HASH", "SHA-256 хеш должен состоять ровно из 64 hex-символов.");

        if (sizeBytes < 0)
            throw new DomainException("FILE_INVALID_SIZE", "Размер файла не может быть отрицательным.");
    }
}
