using System.Buffers;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

namespace SyncLocalCloud.MobileClient.Services;

public sealed record AuthResponseDto(
    Guid UserId,
    Guid DeviceId,
    Guid SubspaceId,
    string Username,
    bool IsAdmin,
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAtUtc,
    string DeviceToken);

public sealed record DeltaItemDto(
    long SequenceNumber,
    Guid FileEntryId,
    string RelativePath,
    string Operation,
    long FileVersion,
    Guid? SourceDeviceId,
    DateTimeOffset OccurredAtUtc,
    string? Sha256Hash,
    long SizeBytes,
    bool IsDeleted);

public sealed record DeltaFeedDto(
    long CurrentMaxSequenceNumber,
    bool HasMore,
    List<DeltaItemDto> Items);

public sealed record CloudBrowserItemDto(
    string Name,
    string RelativePath,
    bool IsDirectory,
    long SizeBytes,
    DateTimeOffset LastModifiedUtc);

public sealed record BrowseSubspaceResponse(
    string CurrentPath,
    List<CloudBrowserItemDto> Items);

public sealed class SyncApiClient(SecureAuthStore authStore)
{
    private const int ChunkSizeBytes = 2 * 1024 * 1024;

    private readonly HttpClient _http = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        MaxConnectionsPerServer = 4
    })
    {
        Timeout = TimeSpan.FromMinutes(10)
    };

    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private string? _cachedActiveBaseUrl;
    private DateTimeOffset _routeCheckedAtUtc = DateTimeOffset.MinValue;
    public string ActiveRouteLabel { get; private set; } = "Не подключено";

    public async Task<string> ResolveActiveBaseUrlAsync(StoredSession session, CancellationToken ct = default)
    {
        if (!string.IsNullOrEmpty(_cachedActiveBaseUrl) &&
            DateTimeOffset.UtcNow - _routeCheckedAtUtc < TimeSpan.FromSeconds(15))
        {
            return _cachedActiveBaseUrl;
        }

        if (await IsEndpointReachableAsync(session.ServerBaseUrl, ct))
        {
            _cachedActiveBaseUrl = session.ServerBaseUrl;
            _routeCheckedAtUtc = DateTimeOffset.UtcNow;
            ActiveRouteLabel = "Домашний Wi-Fi (Локальная сеть)";
            return _cachedActiveBaseUrl;
        }

        if (!string.IsNullOrWhiteSpace(session.RemoteBaseUrl) &&
            await IsEndpointReachableAsync(session.RemoteBaseUrl, ct))
        {
            _cachedActiveBaseUrl = session.RemoteBaseUrl;
            _routeCheckedAtUtc = DateTimeOffset.UtcNow;
            ActiveRouteLabel = "Интернет (Защищённый HTTPS-туннель)";
            return _cachedActiveBaseUrl;
        }

        ActiveRouteLabel = "Нет связи с сервером";
        return session.ServerBaseUrl;
    }

    private async Task<bool> IsEndpointReachableAsync(string baseUrl, CancellationToken ct)
    {
        try
        {
            using var pingCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            pingCts.CancelAfter(TimeSpan.FromMilliseconds(1200));

            using var resp = await _http.GetAsync($"{baseUrl.TrimEnd('/')}/api/health", pingCts.Token);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    public async Task<bool> CheckHealthAsync(string serverBaseUrl, CancellationToken ct = default)
    {
        var url = $"{serverBaseUrl.TrimEnd('/')}/api/health";
        using var response = await _http.GetAsync(url, ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<StoredSession> LoginAsync(
        string serverBaseUrl,
        string username,
        string password,
        CancellationToken ct = default)
    {
        var cleanUrl = serverBaseUrl.TrimEnd('/');
        var platform = DeviceInfo.Current.Platform == DevicePlatform.iOS ? "iOS" : "Android";
        var deviceName = $"{DeviceInfo.Current.Manufacturer} {DeviceInfo.Current.Model}".Trim();

        var payload = new
        {
            Username = username,
            Password = password,
            DeviceName = string.IsNullOrWhiteSpace(deviceName) ? "Mobile Phone" : deviceName,
            Platform = platform
        };

        using var response = await _http.PostAsJsonAsync($"{cleanUrl}/api/auth/login", payload, JsonOptions, ct);
        if (!response.IsSuccessStatusCode)
        {
            var err = await response.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException($"Ошибка входа ({(int)response.StatusCode}): {err}");
        }

        var auth = await response.Content.ReadFromJsonAsync<AuthResponseDto>(JsonOptions, ct)
            ?? throw new InvalidOperationException("Пустой ответ от сервера при входе.");

        var session = new StoredSession(
            cleanUrl,
            null,
            auth.UserId,
            auth.DeviceId,
            auth.Username,
            auth.AccessToken,
            auth.AccessTokenExpiresAtUtc,
            auth.DeviceToken);

        _cachedActiveBaseUrl = cleanUrl;
        _routeCheckedAtUtc = DateTimeOffset.UtcNow;
        ActiveRouteLabel = "Домашний Wi-Fi (Локальная сеть)";

        await authStore.SaveSessionAsync(session);
        return session;
    }

    public async Task<StoredSession> PairByQrAsync(
        string localBaseUrl,
        string? remoteBaseUrl,
        string pairingCode,
        CancellationToken ct = default)
    {
        var cleanLocal = localBaseUrl.TrimEnd('/');
        var cleanRemote = string.IsNullOrWhiteSpace(remoteBaseUrl) ? null : remoteBaseUrl.TrimEnd('/');

        var targetUrl = await IsEndpointReachableAsync(cleanLocal, ct)
            ? cleanLocal
            : (cleanRemote ?? cleanLocal);

        var platform = DeviceInfo.Current.Platform == DevicePlatform.iOS ? "iOS" : "Android";
        var deviceName = $"{DeviceInfo.Current.Manufacturer} {DeviceInfo.Current.Model}".Trim();

        var payload = new
        {
            Code = pairingCode,
            DeviceName = string.IsNullOrWhiteSpace(deviceName) ? "Mobile Phone" : deviceName,
            Platform = platform
        };

        using var response = await _http.PostAsJsonAsync($"{targetUrl}/api/auth/pair-qr", payload, JsonOptions, ct);
        if (!response.IsSuccessStatusCode)
        {
            var err = await response.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException($"Ошибка привязки по QR ({(int)response.StatusCode}): {err}");
        }

        var auth = await response.Content.ReadFromJsonAsync<AuthResponseDto>(JsonOptions, ct)
            ?? throw new InvalidOperationException("Пустой ответ от сервера при привязке QR.");

        var session = new StoredSession(
            cleanLocal,
            cleanRemote,
            auth.UserId,
            auth.DeviceId,
            auth.Username,
            auth.AccessToken,
            auth.AccessTokenExpiresAtUtc,
            auth.DeviceToken);

        _cachedActiveBaseUrl = targetUrl;
        _routeCheckedAtUtc = DateTimeOffset.UtcNow;
        ActiveRouteLabel = targetUrl == cleanLocal
            ? "Домашний Wi-Fi (Локальная сеть)"
            : "Интернет (Защищённый HTTPS-туннель)";

        await authStore.SaveSessionAsync(session);
        return session;
    }

    public async Task UploadFileAsync(
        string localFilePath,
        string remoteRelativePath,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        var fileInfo = new FileInfo(localFilePath);
        if (!fileInfo.Exists)
            throw new FileNotFoundException("Локальный файл не найден.", localFilePath);

        var session = await EnsureValidSessionAsync(ct);
        var activeBaseUrl = await ResolveActiveBaseUrlAsync(session, ct);
        var encodedPath = Uri.EscapeDataString(remoteRelativePath);

        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(ChunkSizeBytes);

        try
        {
            await using var fs = new FileStream(
                localFilePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 81920,
                useAsync: true);

            long offset = 0;
            long totalBytes = fs.Length;

            do
            {
                int bytesRead = await fs.ReadAsync(buffer.AsMemory(0, ChunkSizeBytes), ct);
                if (bytesRead == 0 && offset > 0)
                    break;

                if (bytesRead > 0)
                {
                    hasher.AppendData(buffer.AsSpan(0, bytesRead));
                }

                using var chunkResponse = await SendWithAuthRetryAsync(token =>
                {
                    var req = new HttpRequestMessage(
                        HttpMethod.Put,
                        $"{activeBaseUrl}/api/files/chunk?path={encodedPath}&offset={offset}");
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    req.Content = new ByteArrayContent(buffer, 0, bytesRead);
                    req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                    return Task.FromResult(req);
                }, ct);

                offset += bytesRead;
                if (totalBytes > 0)
                {
                    progress?.Report((double)offset / totalBytes);
                }
            }
            while (offset < totalBytes);

            Span<byte> hashBytes = stackalloc byte[32];
            hasher.GetHashAndReset(hashBytes);
            var sha256Hex = Convert.ToHexStringLower(hashBytes);

            var commitBody = new
            {
                RelativePath = remoteRelativePath,
                ExpectedSha256Hash = sha256Hex,
                LastModifiedUtc = new DateTimeOffset(fileInfo.LastWriteTimeUtc, TimeSpan.Zero)
            };

            using var commitResponse = await SendWithAuthRetryAsync(token =>
            {
                var req = new HttpRequestMessage(HttpMethod.Post, $"{activeBaseUrl}/api/files/commit");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                req.Content = JsonContent.Create(commitBody, options: JsonOptions);
                return Task.FromResult(req);
            }, ct);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public async Task<DeltaFeedDto> GetDeltasAsync(long afterSeq, int limit = 200, CancellationToken ct = default)
    {
        var session = await EnsureValidSessionAsync(ct);
        var activeBaseUrl = await ResolveActiveBaseUrlAsync(session, ct);

        using var response = await SendWithAuthRetryAsync(token =>
        {
            var req = new HttpRequestMessage(
                HttpMethod.Get,
                $"{activeBaseUrl}/api/sync/deltas?afterSeq={afterSeq}&limit={limit}");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return Task.FromResult(req);
        }, ct);

        return await response.Content.ReadFromJsonAsync<DeltaFeedDto>(JsonOptions, ct)
            ?? new DeltaFeedDto(afterSeq, false, []);
    }

    public async Task DownloadFileAsync(string remoteRelativePath, string destinationLocalPath, CancellationToken ct = default)
    {
        var session = await EnsureValidSessionAsync(ct);
        var activeBaseUrl = await ResolveActiveBaseUrlAsync(session, ct);
        var encodedPath = Uri.EscapeDataString(remoteRelativePath);

        using var response = await SendWithAuthRetryAsync(token =>
        {
            var req = new HttpRequestMessage(
                HttpMethod.Get,
                $"{activeBaseUrl}/api/files/download?path={encodedPath}");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return Task.FromResult(req);
        }, ct);

        var dir = Path.GetDirectoryName(destinationLocalPath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        await using var remoteStream = await response.Content.ReadAsStreamAsync(ct);
        await using var localStream = new FileStream(destinationLocalPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
        await remoteStream.CopyToAsync(localStream, ct);
    }

    public async Task EnsureRemoteFoldersAsync(IEnumerable<string> remoteFolders, CancellationToken ct = default)
    {
        var folderList = remoteFolders.Where(f => !string.IsNullOrWhiteSpace(f)).Distinct().ToList();
        if (folderList.Count == 0)
            return;

        var session = await EnsureValidSessionAsync(ct);
        var activeBaseUrl = await ResolveActiveBaseUrlAsync(session, ct);

        using var foldersResponse = await SendWithAuthRetryAsync(token =>
        {
            var req = new HttpRequestMessage(HttpMethod.Post, $"{activeBaseUrl}/api/subspace/folders");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            req.Content = JsonContent.Create(new { Folders = folderList }, options: JsonOptions);
            return Task.FromResult(req);
        }, ct);
    }

    public async Task<BrowseSubspaceResponse> BrowseSubspaceAsync(string? relativePath = null, CancellationToken ct = default)
    {
        var session = await EnsureValidSessionAsync(ct);
        var activeBaseUrl = await ResolveActiveBaseUrlAsync(session, ct);
        var query = string.IsNullOrWhiteSpace(relativePath)
            ? string.Empty
            : $"?path={Uri.EscapeDataString(relativePath)}";

        using var response = await SendWithAuthRetryAsync(token =>
        {
            var req = new HttpRequestMessage(HttpMethod.Get, $"{activeBaseUrl}/api/subspace/browse{query}");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return Task.FromResult(req);
        }, ct);

        return await response.Content.ReadFromJsonAsync<BrowseSubspaceResponse>(JsonOptions, ct)
            ?? new BrowseSubspaceResponse(relativePath ?? string.Empty, []);
    }

    public async Task<StoredSession> EnsureValidSessionAsync(CancellationToken ct = default)
    {
        var session = await authStore.GetSessionAsync()
            ?? throw new InvalidOperationException("Пользователь не авторизован.");

        if (session.AccessTokenExpiresAtUtc > DateTimeOffset.UtcNow.AddMinutes(2) &&
            !string.IsNullOrWhiteSpace(session.AccessToken))
        {
            return session;
        }

        return await RefreshSessionAsync(session, ct);
    }

    private async Task<StoredSession> RefreshSessionAsync(StoredSession current, CancellationToken ct)
    {
        await _refreshLock.WaitAsync(ct);
        try
        {
            var latest = await authStore.GetSessionAsync() ?? current;
            if (latest.AccessTokenExpiresAtUtc > DateTimeOffset.UtcNow.AddMinutes(2))
                return latest;

            var activeBaseUrl = await ResolveActiveBaseUrlAsync(latest, ct);

            using var response = await _http.PostAsJsonAsync(
                $"{activeBaseUrl}/api/auth/refresh",
                new { DeviceToken = latest.RawDeviceToken },
                JsonOptions,
                ct);

            if (!response.IsSuccessStatusCode)
            {
                authStore.ClearSession();
                throw new UnauthorizedAccessException("Доступ устройства отозван или сессия истекла. Войдите снова.");
            }

            var refreshed = await response.Content.ReadFromJsonAsync<AuthResponseDto>(JsonOptions, ct)!;
            var updatedSession = latest with
            {
                AccessToken = refreshed!.AccessToken,
                AccessTokenExpiresAtUtc = refreshed.AccessTokenExpiresAtUtc
            };

            await authStore.SaveSessionAsync(updatedSession);
            return updatedSession;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private async Task<HttpResponseMessage> SendWithAuthRetryAsync(
        Func<string, Task<HttpRequestMessage>> requestFactory,
        CancellationToken ct)
    {
        var session = await EnsureValidSessionAsync(ct);
        var request = await requestFactory(session.AccessToken);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(60));

        var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            response.Dispose();
            session = await RefreshSessionAsync(session, ct);
            var retryRequest = await requestFactory(session.AccessToken);
            response = await _http.SendAsync(retryRequest, HttpCompletionOption.ResponseHeadersRead, ct);
        }

        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            response.Dispose();
            throw new InvalidOperationException($"Ошибка API ({(int)response.StatusCode}): {body}");
        }

        return response;
    }
}
