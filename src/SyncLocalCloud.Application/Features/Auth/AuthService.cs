using SyncLocalCloud.Application.Interfaces.Persistence;
using SyncLocalCloud.Application.Interfaces.Security;
using SyncLocalCloud.Domain.Common;
using SyncLocalCloud.Domain.Entities;
using SyncLocalCloud.Domain.Enums;
using SyncLocalCloud.Domain.Interfaces;

namespace SyncLocalCloud.Application.Features.Auth;

public sealed record RegisterUserRequest(
    string Username,
    string Password,
    long InitialQuotaBytes = 50L * 1024 * 1024 * 1024); // 50 ГБ по умолчанию

public sealed record LoginDeviceRequest(
    string Username,
    string Password,
    string DeviceName,
    DevicePlatform Platform);

public sealed record AuthResult(
    Guid UserId,
    Guid DeviceId,
    Guid SubspaceId,
    string Username,
    bool IsAdmin,
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAtUtc,
    string DeviceToken);

public sealed class AuthService(
    IUserRepository userRepository,
    IPasswordHasher passwordHasher,
    IFileHasher fileHasher,
    ITokenService tokenService,
    IUnitOfWork unitOfWork,
    IStorageProvider storageProvider)
{
    public async Task<UserAccount> RegisterAsync(RegisterUserRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 8)
            throw new DomainException("AUTH_WEAK_PASSWORD", "Пароль должен содержать минимум 8 символов.");

        var normalizedUsername = request.Username.Trim();
        if (await userRepository.ExistsByUsernameAsync(normalizedUsername, cancellationToken))
            throw new DomainException("AUTH_USERNAME_TAKEN", $"Имя пользователя '{normalizedUsername}' уже занято.");

        var isFirstUser = !await userRepository.ExistsAnyAsync(cancellationToken);
        var passwordHash = passwordHasher.HashPassword(request.Password);

        var user = UserAccount.Create(normalizedUsername, passwordHash, request.InitialQuotaBytes, isAdmin: isFirstUser);

        await userRepository.AddAsync(user, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await storageProvider.EnsureSubspaceExistsAsync(user.Subspace.RootRelativePath, cancellationToken);

        return user;
    }

    public async Task<AuthResult> LoginAndPairDeviceAsync(LoginDeviceRequest request, CancellationToken cancellationToken = default)
    {
        var normalizedUsername = request.Username.Trim();
        var user = await userRepository.GetByUsernameWithDetailsAsync(normalizedUsername, cancellationToken);

        
        if (user is null || !passwordHasher.VerifyPassword(request.Password, user.PasswordHash))
            throw new DomainException("AUTH_INVALID_CREDENTIALS", "Неверное имя пользователя или пароль.");

        if (!user.IsActive)
            throw new DomainException("AUTH_USER_DEACTIVATED", "Учётная запись отключена администратором.");

        var rawDeviceToken = tokenService.GenerateOpaqueDeviceToken();
        var deviceTokenHash = fileHasher.ComputeStringSha256(rawDeviceToken);

        var device = ClientDevice.Register(user.Id, request.DeviceName, request.Platform, deviceTokenHash);
        device.RecordSync(DateTimeOffset.UtcNow);

        await userRepository.AddDeviceAsync(device, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var (accessToken, expiresAtUtc) = tokenService.GenerateAccessToken(user, device);

        return new AuthResult(
            user.Id,
            device.Id,
            user.Subspace.Id,
            user.Username,
            user.IsAdmin,
            accessToken,
            expiresAtUtc,
            rawDeviceToken);
    }

    public async Task<AuthResult> RefreshTokenAsync(string rawDeviceToken, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(rawDeviceToken))
            throw new DomainException("AUTH_INVALID_DEVICE_TOKEN", "Токен устройства не передан.");

        var tokenHash = fileHasher.ComputeStringSha256(rawDeviceToken);
        var device = await userRepository.GetDeviceByTokenHashAsync(tokenHash, cancellationToken)
            ?? throw new DomainException("AUTH_INVALID_DEVICE_TOKEN", "Устройство не найдено или токен недействителен.");

        device.EnsureActive();

        var user = await userRepository.GetByIdWithDetailsAsync(device.UserId, cancellationToken)
            ?? throw new DomainException("AUTH_USER_NOT_FOUND", "Пользователь не найден.");

        if (!user.IsActive)
            throw new DomainException("AUTH_USER_DEACTIVATED", "Учётная запись отключена администратором.");

        device.RecordSync(DateTimeOffset.UtcNow);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var (accessToken, expiresAtUtc) = tokenService.GenerateAccessToken(user, device);

        return new AuthResult(
            user.Id,
            device.Id,
            user.Subspace.Id,
            user.Username,
            user.IsAdmin,
            accessToken,
            expiresAtUtc,
            rawDeviceToken);
    }
}
