using SyncLocalCloud.Domain.Common;

namespace SyncLocalCloud.Domain.Entities;

public sealed class UserAccount : BaseEntity
{
    private readonly List<ClientDevice> _devices = [];

    public string Username { get; private set; } = string.Empty;
    public string PasswordHash { get; private set; } = string.Empty;
    public bool IsAdmin { get; private set; }
    public bool IsActive { get; private set; } = true;

    public UserSubspace Subspace { get; private set; } = null!;
    public SubscriptionPlan Subscription { get; private set; } = null!;
    public IReadOnlyCollection<ClientDevice> Devices => _devices.AsReadOnly();

    private UserAccount() { }

    public static UserAccount Create(string username, string passwordHash, long initialQuotaBytes, bool isAdmin = false)
    {
        if (string.IsNullOrWhiteSpace(username) || username.Trim().Length < 3)
            throw new DomainException("USER_INVALID_USERNAME", "Имя пользователя должно содержать минимум 3 символа.");

        if (string.IsNullOrWhiteSpace(passwordHash))
            throw new DomainException("USER_INVALID_PASSWORD_HASH", "Хеш пароля не может быть пустым.");

        var normalizedUsername = username.Trim();
        var account = new UserAccount
        {
            Username = normalizedUsername,
            PasswordHash = passwordHash,
            IsAdmin = isAdmin,
            IsActive = true
        };

        account.Subspace = UserSubspace.CreateForUser(account.Id, initialQuotaBytes);
        account.Subscription = SubscriptionPlan.CreateFree(account.Id);

        return account;
    }

    public void ChangePasswordHash(string newPasswordHash)
    {
        if (string.IsNullOrWhiteSpace(newPasswordHash))
            throw new DomainException("USER_INVALID_PASSWORD_HASH", "Новый хеш пароля не может быть пустым.");

        PasswordHash = newPasswordHash;
        MarkUpdated();
    }

    public void Deactivate()
    {
        IsActive = false;
        foreach (var device in _devices)
        {
            device.Revoke();
        }
        MarkUpdated();
    }
}
