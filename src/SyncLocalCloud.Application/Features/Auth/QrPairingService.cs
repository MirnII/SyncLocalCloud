using System.Collections.Concurrent;
using System.Security.Cryptography;
using SyncLocalCloud.Application.Interfaces.Persistence;
using SyncLocalCloud.Application.Interfaces.Security;
using SyncLocalCloud.Domain.Common;
using SyncLocalCloud.Domain.Entities;
using SyncLocalCloud.Domain.Enums;
using SyncLocalCloud.Domain.Interfaces;

namespace SyncLocalCloud.Application.Features.Auth;

public sealed record QrPairingTicket(
    string Code,
    Guid UserId,
    string Username,
    DateTimeOffset ExpiresAtUtc);

public sealed record PairByQrRequest(
    string Code,
    string DeviceName,
    DevicePlatform Platform);

public sealed class QrPairingService(
    IUserRepository userRepository,
    IFileHasher fileHasher,
    ITokenService tokenService,
    IUnitOfWork unitOfWork)
{
    private static readonly ConcurrentDictionary<string, QrPairingTicket> ActiveTickets = new(StringComparer.Ordinal);

    public async Task<QrPairingTicket> CreateTicketAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        CleanupExpiredTickets();

        var user = await userRepository.GetByIdWithDetailsAsync(userId, cancellationToken)
            ?? throw new DomainException("USER_NOT_FOUND", "Пользователь не найден.");

        if (!user.IsActive)
            throw new DomainException("AUTH_USER_DEACTIVATED", "Учётная запись отключена.");

        Span<byte> bytes = stackalloc byte[24];
        RandomNumberGenerator.Fill(bytes);
        var code = Convert.ToBase64String(bytes)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');

        var ticket = new QrPairingTicket(
            code,
            user.Id,
            user.Username,
            DateTimeOffset.UtcNow.AddMinutes(5));

        ActiveTickets[code] = ticket;
        return ticket;
    }

    public async Task<AuthResult> RedeemTicketAsync(PairByQrRequest request, CancellationToken cancellationToken = default)
    {
        CleanupExpiredTickets();

        if (string.IsNullOrWhiteSpace(request.Code) || !ActiveTickets.TryRemove(request.Code.Trim(), out var ticket))
            throw new DomainException("QR_CODE_INVALID", "QR-код приглашения недействителен или уже был использован.");

        if (ticket.ExpiresAtUtc <= DateTimeOffset.UtcNow)
            throw new DomainException("QR_CODE_EXPIRED", "Срок действия QR-кода истёк (5 минут). Сгенерируйте новый на ПК.");

        var user = await userRepository.GetByIdWithDetailsAsync(ticket.UserId, cancellationToken)
            ?? throw new DomainException("USER_NOT_FOUND", "Пользователь не найден.");

        if (!user.IsActive)
            throw new DomainException("AUTH_USER_DEACTIVATED", "Учётная запись отключена.");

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

    private static void CleanupExpiredTickets()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var (key, ticket) in ActiveTickets)
        {
            if (ticket.ExpiresAtUtc <= now)
                ActiveTickets.TryRemove(key, out _);
        }
    }
}
