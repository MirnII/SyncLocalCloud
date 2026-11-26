using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SyncLocalCloud.Application.Interfaces.Sync;
using SyncLocalCloud.Infrastructure.Storage;

namespace SyncLocalCloud.Infrastructure.Watcher;

public sealed class SubspaceFileWatcherService : BackgroundService
{
    private static readonly HashSet<string> IgnoredExactFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "desktop.ini",
        "thumbs.db",
        ".ds_store"
    };

    private static readonly string[] IgnoredPrefixes = ["~$", ".~"];
    private static readonly string[] IgnoredExtensions = [".tmp", ".crdownload", ".part", ".partial"];

    private readonly LocalStorageOptions _storageOptions;
    private readonly FileWatcherOptions _watcherOptions;
    private readonly IFileSyncSuppressionTracker _suppressionTracker;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<SubspaceFileWatcherService> _logger;

    private readonly ConcurrentDictionary<string, PendingDiskEvent> _pendingEvents = new(StringComparer.OrdinalIgnoreCase);
    private FileSystemWatcher? _watcher;

    public SubspaceFileWatcherService(
        IOptions<LocalStorageOptions> storageOptions,
        IOptions<FileWatcherOptions> watcherOptions,
        IFileSyncSuppressionTracker suppressionTracker,
        IServiceScopeFactory scopeFactory,
        ILogger<SubspaceFileWatcherService> logger)
    {
        _storageOptions = storageOptions.Value;
        _watcherOptions = watcherOptions.Value;
        _suppressionTracker = suppressionTracker;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var usersRootPath = Path.Combine(Path.GetFullPath(_storageOptions.StorageRootPath), "users");
        Directory.CreateDirectory(usersRootPath);

        _watcher = new FileSystemWatcher(usersRootPath)
        {
            IncludeSubdirectories = true,
            InternalBufferSize = _watcherOptions.InternalBufferSizeBytes,
            NotifyFilter = NotifyFilters.FileName
                         | NotifyFilters.DirectoryName
                         | NotifyFilters.LastWrite
                         | NotifyFilters.Size
        };

        _watcher.Created += OnChangedOrCreated;
        _watcher.Changed += OnChangedOrCreated;
        _watcher.Deleted += OnDeleted;
        _watcher.Renamed += OnRenamed;
        _watcher.Error += OnWatcherError;

        _watcher.EnableRaisingEvents = true;
        _logger.LogInformation("SubspaceFileWatcherService запущен. Отслеживаемая директория: {Path}", usersRootPath);

        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await FlushReadyEventsAsync(usersRootPath, stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Штатная остановка приложения
        }
        finally
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Dispose();
        }
    }

    private void OnChangedOrCreated(object sender, FileSystemEventArgs e)
    {
        EnqueueRawEvent(e.FullPath, DiskChangeKind.CreatedOrModified);
    }

    private void OnDeleted(object sender, FileSystemEventArgs e)
    {
        EnqueueRawEvent(e.FullPath, DiskChangeKind.Deleted);
    }

    private void OnRenamed(object sender, RenamedEventArgs e)
    {
        // Переименование моделируем атомарно как удаление старого пути + создание нового
        EnqueueRawEvent(e.OldFullPath, DiskChangeKind.Deleted);
        EnqueueRawEvent(e.FullPath, DiskChangeKind.CreatedOrModified);
    }

    private void OnWatcherError(object sender, ErrorEventArgs e)
    {
        _logger.LogError(e.GetException(), "Ошибка внутреннего буфера FileSystemWatcher. Возможна потеря событий при пиковой нагрузке.");
    }

    private void EnqueueRawEvent(string fullPath, DiskChangeKind kind)
    {
        if (!TryParseUserAndRelativePath(fullPath, out var userId, out var relativePath))
            return;

        if (IsSystemOrTemporaryFile(relativePath))
            return;

        if (_suppressionTracker.IsSuppressed(userId, relativePath))
            return;

        var key = $"{userId:N}:{relativePath}";
        var now = DateTimeOffset.UtcNow;

        _pendingEvents.AddOrUpdate(
            key,
            _ => new PendingDiskEvent(userId, relativePath, fullPath, kind, now),
            (_, existing) => existing with { Kind = kind, LastTouchedUtc = now });
    }

    private async Task FlushReadyEventsAsync(string usersRootPath, CancellationToken cancellationToken)
    {
        if (_pendingEvents.IsEmpty)
            return;

        var threshold = DateTimeOffset.UtcNow.AddMilliseconds(-_watcherOptions.DebounceMilliseconds);

        foreach (var (key, pending) in _pendingEvents)
        {
            if (pending.LastTouchedUtc > threshold)
                continue;

            // Игнорируем директории (отслеживаем только конкретные файлы)
            if (pending.Kind == DiskChangeKind.CreatedOrModified && Directory.Exists(pending.FullPath))
            {
                _pendingEvents.TryRemove(key, out _);
                continue;
            }

            // Если файл создан/изменён, но всё ещё заблокирован процессом (например, копируется в Проводнике) — ждём следующий тик
            if (pending.Kind == DiskChangeKind.CreatedOrModified && File.Exists(pending.FullPath) && IsFileLocked(pending.FullPath))
            {
                continue;
            }

            if (!_pendingEvents.TryRemove(key, out var readyEvent))
                continue;

            if (_suppressionTracker.IsSuppressed(readyEvent.UserId, readyEvent.NormalizedRelativePath))
                continue;

            try
            {
                using var scope = _scopeFactory.CreateScope();
                var handler = scope.ServiceProvider.GetService<IDiskChangeHandler>();
                if (handler is not null)
                {
                    await handler.HandleAsync(
                        new DiskFileChangedEvent(
                            readyEvent.UserId,
                            readyEvent.NormalizedRelativePath,
                            readyEvent.Kind,
                            readyEvent.LastTouchedUtc),
                        cancellationToken);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Ошибка обработки события диска для {UserId}/{Path}", readyEvent.UserId, readyEvent.NormalizedRelativePath);
            }
        }
    }

    private bool TryParseUserAndRelativePath(string fullPath, out Guid userId, out string normalizedRelativePath)
    {
        userId = Guid.Empty;
        normalizedRelativePath = string.Empty;

        var usersRoot = Path.GetFullPath(Path.Combine(_storageOptions.StorageRootPath, "users"))
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        var canonicalFull = Path.GetFullPath(fullPath);
        if (!canonicalFull.StartsWith(usersRoot, StringComparison.OrdinalIgnoreCase))
            return false;

        var subPath = canonicalFull[usersRoot.Length..].Replace('\\', '/');
        var firstSlash = subPath.IndexOf('/');
        if (firstSlash <= 0 || firstSlash == subPath.Length - 1)
            return false;

        var userIdSegment = subPath[..firstSlash];
        if (!Guid.TryParseExact(userIdSegment, "N", out userId))
            return false;

        normalizedRelativePath = subPath[(firstSlash + 1)..];
        return !string.IsNullOrWhiteSpace(normalizedRelativePath);
    }

    private static bool IsSystemOrTemporaryFile(string normalizedRelativePath)
    {
        var fileName = Path.GetFileName(normalizedRelativePath);
        if (string.IsNullOrWhiteSpace(fileName))
            return true;

        if (IgnoredExactFileNames.Contains(fileName))
            return true;

        foreach (var prefix in IgnoredPrefixes)
        {
            if (fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        var ext = Path.GetExtension(fileName);
        foreach (var ignoredExt in IgnoredExtensions)
        {
            if (ext.Equals(ignoredExt, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static bool IsFileLocked(string fullPath)
    {
        try
        {
            using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }

    private sealed record PendingDiskEvent(
        Guid UserId,
        string NormalizedRelativePath,
        string FullPath,
        DiskChangeKind Kind,
        DateTimeOffset LastTouchedUtc);
}
