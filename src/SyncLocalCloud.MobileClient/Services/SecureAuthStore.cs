using System.Globalization;

namespace SyncLocalCloud.MobileClient.Services;

public sealed record StoredSession(
    string ServerBaseUrl,
    string? RemoteBaseUrl,
    Guid UserId,
    Guid DeviceId,
    string Username,
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAtUtc,
    string RawDeviceToken);

public sealed class SecureAuthStore
{
    private const string KeyServerUrl = "slc_server_url";
    private const string KeyRemoteUrl = "slc_remote_url";
    private const string KeyUserId = "slc_user_id";
    private const string KeyDeviceId = "slc_device_id";
    private const string KeyUsername = "slc_username";
    private const string KeyAccessToken = "slc_access_token";
    private const string KeyAccessExpires = "slc_access_expires";
    private const string KeyDeviceToken = "slc_device_token";

    public async Task SaveSessionAsync(StoredSession session)
    {
        await SecureStorage.Default.SetAsync(KeyServerUrl, session.ServerBaseUrl.TrimEnd('/'));
        if (!string.IsNullOrWhiteSpace(session.RemoteBaseUrl))
            await SecureStorage.Default.SetAsync(KeyRemoteUrl, session.RemoteBaseUrl.TrimEnd('/'));
        else
            SecureStorage.Default.Remove(KeyRemoteUrl);

        await SecureStorage.Default.SetAsync(KeyUserId, session.UserId.ToString("N"));
        await SecureStorage.Default.SetAsync(KeyDeviceId, session.DeviceId.ToString("N"));
        await SecureStorage.Default.SetAsync(KeyUsername, session.Username);
        await SecureStorage.Default.SetAsync(KeyAccessToken, session.AccessToken);
        await SecureStorage.Default.SetAsync(KeyAccessExpires, session.AccessTokenExpiresAtUtc.ToString("O", CultureInfo.InvariantCulture));
        await SecureStorage.Default.SetAsync(KeyDeviceToken, session.RawDeviceToken);
    }

    public async Task<StoredSession?> GetSessionAsync()
    {
        var serverUrl = await SecureStorage.Default.GetAsync(KeyServerUrl);
        var remoteUrl = await SecureStorage.Default.GetAsync(KeyRemoteUrl);
        var userIdRaw = await SecureStorage.Default.GetAsync(KeyUserId);
        var deviceIdRaw = await SecureStorage.Default.GetAsync(KeyDeviceId);
        var username = await SecureStorage.Default.GetAsync(KeyUsername);
        var accessToken = await SecureStorage.Default.GetAsync(KeyAccessToken);
        var expiresRaw = await SecureStorage.Default.GetAsync(KeyAccessExpires);
        var deviceToken = await SecureStorage.Default.GetAsync(KeyDeviceToken);

        if (string.IsNullOrWhiteSpace(serverUrl) ||
            string.IsNullOrWhiteSpace(deviceToken) ||
            !Guid.TryParse(userIdRaw, out var userId) ||
            !Guid.TryParse(deviceIdRaw, out var deviceId))
        {
            return null;
        }

        DateTimeOffset.TryParse(expiresRaw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var expiresAt);

        return new StoredSession(
            serverUrl,
            remoteUrl,
            userId,
            deviceId,
            username ?? "User",
            accessToken ?? string.Empty,
            expiresAt,
            deviceToken);
    }

    public void ClearSession()
    {
        SecureStorage.Default.Remove(KeyServerUrl);
        SecureStorage.Default.Remove(KeyRemoteUrl);
        SecureStorage.Default.Remove(KeyUserId);
        SecureStorage.Default.Remove(KeyDeviceId);
        SecureStorage.Default.Remove(KeyUsername);
        SecureStorage.Default.Remove(KeyAccessToken);
        SecureStorage.Default.Remove(KeyAccessExpires);
        SecureStorage.Default.Remove(KeyDeviceToken);
    }
}
