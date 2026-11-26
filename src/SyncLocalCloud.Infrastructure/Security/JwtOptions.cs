namespace SyncLocalCloud.Infrastructure.Security;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Issuer { get; init; } = "SyncLocalCloud.Host";
    public string Audience { get; init; } = "SyncLocalCloud.Clients";
   
    public string SigningKeyBase64 { get; init; } = string.Empty;
    public int AccessTokenLifetimeMinutes { get; init; } = 30;
}
