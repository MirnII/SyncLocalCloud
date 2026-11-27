using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using SyncLocalCloud.Application.Interfaces.Security;
using SyncLocalCloud.Domain.Entities;

namespace SyncLocalCloud.Infrastructure.Security;

public sealed class JwtTokenService : ITokenService
{
    public const string ClaimUserId = "sub";
    public const string ClaimDeviceId = "dev_id";
    public const string ClaimSubspaceId = "subspace_id";
    public const string ClaimIsAdmin = "is_admin";

    private readonly JwtOptions _options;
    private readonly SymmetricSecurityKey _signingKey;
    private readonly SigningCredentials _signingCredentials;
    private readonly JwtSecurityTokenHandler _tokenHandler = new();

    public JwtTokenService(IOptions<JwtOptions> options)
    {
        _options = options.Value;

        if (string.IsNullOrWhiteSpace(_options.SigningKeyBase64))
            throw new InvalidOperationException("JWT SigningKeyBase64 не настроен в конфигурации.");

        var keyBytes = Convert.FromBase64String(_options.SigningKeyBase64);
        if (keyBytes.Length < 32)
            throw new InvalidOperationException("Длина ключа подписи JWT должна составлять минимум 256 бит (32 байта).");

        _signingKey = new SymmetricSecurityKey(keyBytes);
        _signingCredentials = new SigningCredentials(_signingKey, SecurityAlgorithms.HmacSha256);
    }

    public (string Token, DateTimeOffset ExpiresAtUtc) GenerateAccessToken(UserAccount user, ClientDevice device)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(device);

        device.EnsureActive();

        var now = DateTimeOffset.UtcNow;
        var expiresAt = now.AddMinutes(_options.AccessTokenLifetimeMinutes);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Jti, Guid.CreateVersion7().ToString()),
            new(ClaimUserId, user.Id.ToString()),
            new(ClaimDeviceId, device.Id.ToString()),
            new(ClaimSubspaceId, (user.Subspace?.Id ?? Guid.Empty).ToString()),
            new(ClaimTypes.Name, user.Username),
            new(ClaimIsAdmin, user.IsAdmin ? "true" : "false")
        };

        var tokenDescriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Expires = expiresAt.UtcDateTime,
            NotBefore = now.UtcDateTime,
            IssuedAt = now.UtcDateTime,
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            SigningCredentials = _signingCredentials
        };

        var securityToken = _tokenHandler.CreateToken(tokenDescriptor);
        return (_tokenHandler.WriteToken(securityToken), expiresAt);
    }

    public string GenerateOpaqueDeviceToken()
    {
        Span<byte> randomBytes = stackalloc byte[32]; // 256 бит криптографической энтропии
        RandomNumberGenerator.Fill(randomBytes);
        return Convert.ToBase64String(randomBytes)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('='); // Base64Url без символов дополнения
    }

    public ClaimsPrincipal? ValidateAccessToken(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
            return null;

        var validationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = _options.Issuer,
            ValidateAudience = true,
            ValidAudience = _options.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = _signingKey,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30)
        };

        try
        {
            var principal = _tokenHandler.ValidateToken(token, validationParameters, out var validatedToken);
            if (validatedToken is not JwtSecurityToken jwt ||
                !jwt.Header.Alg.Equals(SecurityAlgorithms.HmacSha256, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return principal;
        }
        catch
        {
            return null;
        }
    }
}
