using System.Security.Cryptography;
using SyncLocalCloud.Application.Interfaces.Security;

namespace SyncLocalCloud.Infrastructure.Security;

/// <summary>
/// Криптостойкое хеширование паролей на базе PBKDF2-HMAC-SHA512 с уникальной солью 128 бит
/// и сравнением за константное время (защита от Timing Attacks).
/// Формат хранения: v1.{iterations}.{saltBase64}.{hashBase64}
/// </summary>
public sealed class Pbkdf2PasswordHasher : IPasswordHasher
{
    private const int SaltSize = 16; // 128 бит
    private const int HashSize = 32; // 256 бит
    private const int Iterations = 310_000; // Рекомендация OWASP для PBKDF2-SHA512
    private static readonly HashAlgorithmName Algorithm = HashAlgorithmName.SHA512;

    public string HashPassword(string password)
    {
        if (string.IsNullOrWhiteSpace(password))
            throw new ArgumentException("Пароль не может быть пустым.", nameof(password));

        Span<byte> salt = stackalloc byte[SaltSize];
        RandomNumberGenerator.Fill(salt);

        Span<byte> hash = stackalloc byte[HashSize];
        Rfc2898DeriveBytes.Pbkdf2(password, salt, hash, Iterations, Algorithm);

        return $"v1.{Iterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(hash)}";
    }

    public bool VerifyPassword(string password, string storedHash)
    {
        if (string.IsNullOrWhiteSpace(password) || string.IsNullOrWhiteSpace(storedHash))
            return false;

        var parts = storedHash.Split('.');
        if (parts.Length != 4 || parts[0] != "v1")
            return false;

        if (!int.TryParse(parts[1], out var iterations) || iterations < 10_000)
            return false;

        byte[] salt;
        byte[] expectedHash;
        try
        {
            salt = Convert.FromBase64String(parts[2]);
            expectedHash = Convert.FromBase64String(parts[3]);
        }
        catch (FormatException)
        {
            return false;
        }

        var actualHash = new byte[expectedHash.Length];
        Rfc2898DeriveBytes.Pbkdf2(password, salt, actualHash, iterations, Algorithm);

        return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
    }
}
