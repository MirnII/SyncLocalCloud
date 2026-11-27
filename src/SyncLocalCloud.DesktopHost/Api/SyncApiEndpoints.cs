using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SyncLocalCloud.Application.Features.Auth;
using SyncLocalCloud.Application.Features.Sync;
using SyncLocalCloud.Application.Interfaces.Persistence;
using SyncLocalCloud.Domain.Common;
using SyncLocalCloud.Infrastructure.Security;
using System.IO;
using System.Security.Claims;


namespace SyncLocalCloud.DesktopHost.Api;

public static class SyncApiEndpoints
{
    public sealed record RefreshTokenRequest(string DeviceToken);

    public static IEndpointRouteBuilder MapSyncApi(this IEndpointRouteBuilder app)
    {
        // Healthcheck (доступен без авторизации для проверки доступности ПК из интернета)
        app.MapGet("/api/health", () => Results.Ok(new
        {
            Status = "Healthy",
            Service = "SyncLocalCloud.DesktopHost",
            TimestampUtc = DateTimeOffset.UtcNow
        }));

        // 1. Аутентификация и привязка устройств
        var authGroup = app.MapGroup("/api/auth");

        authGroup.MapPost("/register", async (
            [FromBody] RegisterUserRequest request,
            AuthService authService,
            CancellationToken ct) =>
        {
            var user = await authService.RegisterAsync(request, ct);
            return Results.Created($"/api/users/{user.Id}", new
            {
                user.Id,
                user.Username,
                user.IsAdmin,
                SubspaceId = user.Subspace.Id,
                user.Subspace.AllocatedQuotaBytes
            });
        });

        authGroup.MapPost("/login", async (
            [FromBody] LoginDeviceRequest request,
            AuthService authService,
            CancellationToken ct) =>
        {
            var result = await authService.LoginAndPairDeviceAsync(request, ct);
            return Results.Ok(result);
        });

        authGroup.MapPost("/pair-qr", async (
            [FromBody] PairByQrRequest request,
            QrPairingService pairingService,
            CancellationToken ct) =>
        {
            var result = await pairingService.RedeemTicketAsync(request, ct);
            return Results.Ok(result);
        });

        authGroup.MapPost("/refresh", async (
            [FromBody] RefreshTokenRequest request,
            AuthService authService,
            CancellationToken ct) =>
        {
            var result = await authService.RefreshTokenAsync(request.DeviceToken, ct);
            return Results.Ok(result);
        });

        // 2. Синхронизация и передача файлов (требуется валидный JWT)
        var syncGroup = app.MapGroup("/api").RequireAuthorization();
        syncGroup.MapPost("/subspace/folders", async (
            [FromBody] CreateFoldersBody body,
            ClaimsPrincipal user,
            IUserRepository userRepository,
            Microsoft.Extensions.Options.IOptions<SyncLocalCloud.Infrastructure.Storage.LocalStorageOptions> storageOptions,
            CancellationToken ct) =>
        {
            var (userId, _) = ExtractUserAndDeviceIds(user);
            var account = await userRepository.GetByIdWithDetailsAsync(userId, ct)
                ?? throw new DomainException("USER_NOT_FOUND", "Пользователь не найден.");

            var userRoot = Path.Combine(
                Path.GetFullPath(storageOptions.Value.StorageRootPath),
                account.Subspace.RootRelativePath.Replace('/', Path.DirectorySeparatorChar));

            Directory.CreateDirectory(userRoot);

            foreach (var rawFolder in body.Folders ?? [])
            {
                var safeRel = account.Subspace.NormalizeAndValidateRelativePath(rawFolder);
                var fullFolder = Path.Combine(userRoot, safeRel.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(fullFolder);
            }

            return Results.NoContent();
        });
        // Потоковая запись чанка файла по смещению (лимит 64 МБ на один чанк)
        syncGroup.MapPut("/files/chunk", async (
            HttpRequest httpRequest,
            [FromQuery] string path,
            [FromQuery] long offset,
            ClaimsPrincipal user,
            FileSyncService fileSyncService,
            CancellationToken ct) =>
        {
            var (userId, _) = ExtractUserAndDeviceIds(user);
            await fileSyncService.WriteChunkAsync(
                new UploadChunkCommand(userId, path, offset, httpRequest.Body),
                ct);

            return Results.NoContent();
        })
        .WithMetadata(new RequestSizeLimitAttribute(64L * 1024 * 1024));

        // Финализация загруженного файла (проверка SHA-256 + фиксация в индексе)
        syncGroup.MapPost("/files/commit", async (
            [FromBody] CommitUploadBody body,
            ClaimsPrincipal user,
            FileSyncService fileSyncService,
            CancellationToken ct) =>
        {
            var (userId, deviceId) = ExtractUserAndDeviceIds(user);
            var result = await fileSyncService.CommitUploadAsync(
                new CommitUploadCommand(userId, deviceId, body.RelativePath, body.ExpectedSha256Hash, body.LastModifiedUtc),
                ct);

            return Results.Ok(result);
        });

        // Потоковое скачивание файла с поддержкой HTTP Range (докачка при обрыве связи)
        syncGroup.MapGet("/files/download", async (
            [FromQuery] string path,
            ClaimsPrincipal user,
            FileSyncService fileSyncService,
            CancellationToken ct) =>
        {
            var (userId, _) = ExtractUserAndDeviceIds(user);
            var descriptor = await fileSyncService.OpenDownloadAsync(userId, path, ct);


            var fileName = Path.GetFileName(descriptor.NormalizedRelativePath);
            return Results.File(
                descriptor.ContentStream,
                contentType: "application/octet-stream",
                fileDownloadName: fileName,
                lastModified: descriptor.LastModifiedUtc,
                enableRangeProcessing: true);
        });

        // Удаление файла (Tombstone + возврат квоты)
        syncGroup.MapDelete("/files", async (
            [FromQuery] string path,
            ClaimsPrincipal user,
            FileSyncService fileSyncService,
            CancellationToken ct) =>
        {
            var (userId, deviceId) = ExtractUserAndDeviceIds(user);
            var latestSeq = await fileSyncService.DeleteFileAsync(
                new DeleteFileCommand(userId, deviceId, path),
                ct);

            return Results.Ok(new { SequenceNumber = latestSeq });
        });

        // Инкрементальная лента изменений (Delta Feed)
        syncGroup.MapGet("/sync/deltas", async (
            [FromQuery] long afterSeq,
            [FromQuery] int? limit,
            ClaimsPrincipal user,
            FileSyncService fileSyncService,
            CancellationToken ct) =>
        {
            var (userId, _) = ExtractUserAndDeviceIds(user);
            var feed = await fileSyncService.GetDeltaFeedAsync(userId, afterSeq, limit ?? 200, ct);
            return Results.Ok(feed);
        });

        syncGroup.MapGet("/subspace/browse", async (
    [FromQuery] string? path,
    ClaimsPrincipal user,
    IUserRepository userRepository,
    Microsoft.Extensions.Options.IOptions<SyncLocalCloud.Infrastructure.Storage.LocalStorageOptions> storageOptions,
    CancellationToken ct) =>
        {
            var (userId, _) = ExtractUserAndDeviceIds(user);
            var account = await userRepository.GetByIdWithDetailsAsync(userId, ct)
                ?? throw new DomainException("USER_NOT_FOUND", "Пользователь не найден.");

            var userRoot = Path.GetFullPath(Path.Combine(
                Path.GetFullPath(storageOptions.Value.StorageRootPath),
                account.Subspace.RootRelativePath.Replace('/', Path.DirectorySeparatorChar)));

            Directory.CreateDirectory(userRoot);

            var cleanRelative = string.Empty;
            var targetPhysicalDir = userRoot;

            if (!string.IsNullOrWhiteSpace(path))
            {
                cleanRelative = account.Subspace.NormalizeAndValidateRelativePath(path);
                targetPhysicalDir = Path.GetFullPath(Path.Combine(
                    userRoot,
                    cleanRelative.Replace('/', Path.DirectorySeparatorChar)));

                if (!targetPhysicalDir.StartsWith(userRoot, StringComparison.OrdinalIgnoreCase))
                    throw new DomainException("PATH_TRAVERSAL_DENIED", "Выход за пределы подпространства запрещён.");
            }

            if (!Directory.Exists(targetPhysicalDir))
            {
                return Results.Ok(new BrowseSubspaceResponse(cleanRelative, []));
            }

            var items = new List<CloudBrowserItemDto>();

            foreach (var dir in Directory.GetDirectories(targetPhysicalDir).OrderBy(d => Path.GetFileName(d), StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(dir);
                if (name.StartsWith('.')) continue;

                var relPath = string.IsNullOrEmpty(cleanRelative) ? name : $"{cleanRelative}/{name}";
                var info = new DirectoryInfo(dir);
                items.Add(new CloudBrowserItemDto(
                    Name: name,
                    RelativePath: relPath,
                    IsDirectory: true,
                    SizeBytes: 0,
                    LastModifiedUtc: new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero)));
            }

            foreach (var file in Directory.GetFiles(targetPhysicalDir).OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(file);
                if (name.StartsWith('.') || name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) || name.Equals("thumbs.db", StringComparison.OrdinalIgnoreCase))
                    continue;

                var relPath = string.IsNullOrEmpty(cleanRelative) ? name : $"{cleanRelative}/{name}";
                var info = new FileInfo(file);
                items.Add(new CloudBrowserItemDto(
                    Name: name,
                    RelativePath: relPath,
                    IsDirectory: false,
                    SizeBytes: info.Length,
                    LastModifiedUtc: new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero)));
            }

            return Results.Ok(new BrowseSubspaceResponse(cleanRelative, items));
        });
        return app;
    }

    private static (Guid UserId, Guid DeviceId) ExtractUserAndDeviceIds(ClaimsPrincipal principal)
    {
        var userIdRaw = principal.FindFirstValue(JwtTokenService.ClaimUserId)
                     ?? principal.FindFirstValue(ClaimTypes.NameIdentifier);
        var deviceIdRaw = principal.FindFirstValue(JwtTokenService.ClaimDeviceId);

        if (!Guid.TryParse(userIdRaw, out var userId) || !Guid.TryParse(deviceIdRaw, out var deviceId))
            throw new DomainException("AUTH_INVALID_CLAIMS", "Некорректные утверждения (claims) в JWT-токене.");

        return (userId, deviceId);
    }

    public sealed record CommitUploadBody(
        string RelativePath,
        string ExpectedSha256Hash,
        DateTimeOffset LastModifiedUtc);
    public sealed record CloudBrowserItemDto(
    string Name,
    string RelativePath,
    bool IsDirectory,
    long SizeBytes,
    DateTimeOffset LastModifiedUtc);

    public sealed record BrowseSubspaceResponse(
        string CurrentPath,
        List<CloudBrowserItemDto> Items);

    public sealed record CreateFoldersBody(List<string> Folders);
}
