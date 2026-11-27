using SyncLocalCloud.Domain.Common;

namespace SyncLocalCloud.Domain.Entities;

public sealed class UserSubspace : BaseEntity
{
    public Guid UserId { get; private set; }
    public string RootRelativePath { get; private set; } = string.Empty;
    public long AllocatedQuotaBytes { get; private set; }
    public long UsedBytes { get; private set; }

    private UserSubspace() { }

    public static UserSubspace CreateForUser(Guid userId, string username, long allocatedQuotaBytes)
    {
        var safeFolderName = SanitizeDirectoryName(username);
        return new UserSubspace
        {
            UserId = userId,
            RootRelativePath = $"users/{safeFolderName}",
            AllocatedQuotaBytes = allocatedQuotaBytes
        };
    }
    private static string SanitizeDirectoryName(string rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
            throw new DomainException("SUBSPACE_INVALID_NAME", "Имя папки пользователя не может быть пустым.");

        var invalidChars = Path.GetInvalidFileNameChars();
        var cleaned = new string(rawName.Trim()
            .Select(ch => invalidChars.Contains(ch) || ch == '.' ? '_' : ch)
            .ToArray())
            .Trim('_');

        if (string.IsNullOrWhiteSpace(cleaned))
            throw new DomainException("SUBSPACE_INVALID_NAME", "Имя пользователя содержит только недопустимые символы.");

        return cleaned;
    }

    /// <summary>
    /// Нормализует относительный путь файла внутри подпространства пользователя
    /// и блокирует любые попытки выхода за пределы директории (Path Traversal).
    /// </summary>
    public string NormalizeAndValidateRelativePath(string unsafeRelativePath)
    {
        if (string.IsNullOrWhiteSpace(unsafeRelativePath))
            throw new DomainException("PATH_EMPTY", "Относительный путь файла не может быть пустым.");

        // Приводим разделители к POSIX-виду для единообразия между Windows (ПК) и Android/iOS (Mobile)
        var unified = unsafeRelativePath.Replace('\\', '/').Trim();

        if (unified.StartsWith('/') || Path.IsPathRooted(unified))
            throw new DomainException("PATH_TRAVERSAL_DETECTED", "Абсолютные пути запрещены.");

        var segments = unified.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
            throw new DomainException("PATH_EMPTY", "Путь не содержит имени файла.");

        foreach (var segment in segments)
        {
            if (segment is "." or "..")
                throw new DomainException("PATH_TRAVERSAL_DETECTED", $"Обнаружен запрещённый сегмент пути: '{segment}'.");

            if (segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new DomainException("PATH_INVALID_CHARS", $"Недопустимые символы в имени файла или папки: '{segment}'.");
        }

        return string.Join('/', segments);
    }

    public bool CanAccommodate(long deltaBytes)
    {
        if (deltaBytes <= 0) return true;
        return UsedBytes + deltaBytes <= AllocatedQuotaBytes;
    }

    public void ApplyUsageDelta(long deltaBytes)
    {
        var updatedUsage = UsedBytes + deltaBytes;
        if (updatedUsage < 0)
            updatedUsage = 0;

        if (updatedUsage > AllocatedQuotaBytes)
            throw new DomainException("SUBSPACE_QUOTA_EXCEEDED", $"Превышена квота хранилища ({AllocatedQuotaBytes} байт).");

        UsedBytes = updatedUsage;
        MarkUpdated();
    }

    public void UpdateQuota(long newQuotaBytes)
    {
        if (newQuotaBytes < UsedBytes)
            throw new DomainException("SUBSPACE_QUOTA_BELOW_USED", "Новая квота не может быть меньше уже занятого объёма.");

        AllocatedQuotaBytes = newQuotaBytes;
        MarkUpdated();
    }
}
