using SyncLocalCloud.Domain.Common;
using SyncLocalCloud.Domain.Enum;
using SyncLocalCloud.Domain.Enums;

namespace SyncLocalCloud.Domain.Entities;

public sealed class ClientDevice : BaseEntity
{
    public Guid UserId { get; private set; }
    public string DeviceName { get; private set; } = string.Empty;
    public DevicePlatform Platform { get; private set; }
    public string DeviceTokenHash { get; private set; } = string.Empty;
    public DateTimeOffset? LastSyncAtUtc { get; private set; }
    public bool IsRevoked { get; private set; }

    private ClientDevice() { }

    public static ClientDevice Register(Guid userId, string deviceName, DevicePlatform platform, string deviceTokenHash)
    {
        if (string.IsNullOrWhiteSpace(deviceName))
            throw new DomainException("DEVICE_INVALID_NAME", "Название устройства не может быть пустым.");

        if (platform == DevicePlatform.Unknown)
            throw new DomainException("DEVICE_INVALID_PLATFORM", "Необходимо указать платформу устройства.");

        if (string.IsNullOrWhiteSpace(deviceTokenHash))
            throw new DomainException("DEVICE_INVALID_TOKEN", "Хеш токена устройства не может быть пустым.");

        return new ClientDevice
        {
            UserId = userId,
            DeviceName = deviceName.Trim(),
            Platform = platform,
            DeviceTokenHash = deviceTokenHash,
            IsRevoked = false
        };
    }

    public void RecordSync(DateTimeOffset syncedAtUtc)
    {
        EnsureActive();
        LastSyncAtUtc = syncedAtUtc;
        MarkUpdated();
    }

    public void Revoke()
    {
        if (IsRevoked) return;
        IsRevoked = true;
        MarkUpdated();
    }

    public void EnsureActive()
    {
        if (IsRevoked)
            throw new DomainException("DEVICE_REVOKED", "Доступ данного устройства был отозван владельцем сервера.");
    }
}
