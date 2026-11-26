using System.Security.Claims;
using SyncLocalCloud.Domain.Entities;

namespace SyncLocalCloud.Application.Interfaces.Security;

public sealed record TokenPair(
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAtUtc,
    string RawDeviceToken);

public interface ITokenService
{
    (string Token, DateTimeOffset ExpiresAtUtc) GenerateAccessToken(UserAccount user, ClientDevice device);

    string GenerateOpaqueDeviceToken();

    ClaimsPrincipal? ValidateAccessToken(string token);
}
