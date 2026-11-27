using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace SyncLocalCloud.DesktopHost.Configuration;

public static class HostBootstrapHelper
{
    public static string EnsureJwtSigningKey(string appDataDirectory)
    {
        Directory.CreateDirectory(appDataDirectory);
        var secretsPath = Path.Combine(appDataDirectory, "host-secrets.json");

        if (File.Exists(secretsPath))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(secretsPath));
                if (doc.RootElement.TryGetProperty("JwtSigningKeyBase64", out var prop) &&
                    !string.IsNullOrWhiteSpace(prop.GetString()))
                {
                    return prop.GetString()!;
                }
            }
            catch
            {
                // Если файл повреждён — перегенерируем ключ ниже
            }
        }

        Span<byte> keyBytes = stackalloc byte[32]; // 256 бит энтропии
        RandomNumberGenerator.Fill(keyBytes);
        var base64Key = Convert.ToBase64String(keyBytes);

        var payload = JsonSerializer.Serialize(
            new { JwtSigningKeyBase64 = base64Key },
            new JsonSerializerOptions { WriteIndented = true });

        File.WriteAllText(secretsPath, payload);
        return base64Key;
    }
}
