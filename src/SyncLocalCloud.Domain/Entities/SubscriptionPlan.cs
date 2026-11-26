using SyncLocalCloud.Domain.Common;
using SyncLocalCloud.Domain.Enums;

namespace SyncLocalCloud.Domain.Entities;

public sealed class SubscriptionPlan : BaseEntity
{

    public Guid UserId { get; private set; }
    public SubscriptionTier Tier { get; private set; }
    public long CloudAddonLimitBytes { get; private set; }
    public DateTimeOffset? ExpiresAtUtc { get; private set; }

    private SubscriptionPlan() { }

    public static SubscriptionPlan CreateFree(Guid userId)
    {
        return new SubscriptionPlan
        {
            UserId = userId,
            Tier = SubscriptionTier.Free,
            CloudAddonLimitBytes = 0,
            ExpiresAtUtc = null
        };
    }

    public void UpgradeToCloudPlus(long cloudAddonLimitBytes, DateTimeOffset expiresAtUtc)
    {
        if (cloudAddonLimitBytes <= 0)
            throw new DomainException("SUBSCRIPTION_INVALID_QUOTA", "Дополнительный облачный объём должен быть больше нуля.");

        if (expiresAtUtc <= DateTimeOffset.UtcNow)
            throw new DomainException("SUBSCRIPTION_INVALID_EXPIRY", "Дата окончания подписки должна быть в будущем.");

        Tier = SubscriptionTier.CloudPlus;
        CloudAddonLimitBytes = cloudAddonLimitBytes;
        ExpiresAtUtc = expiresAtUtc;
        MarkUpdated();
    }
    public bool IsCloudPlusActive(DateTimeOffset utcNow) =>
        Tier == SubscriptionTier.CloudPlus && ExpiresAtUtc.HasValue && ExpiresAtUtc.Value > utcNow;

}