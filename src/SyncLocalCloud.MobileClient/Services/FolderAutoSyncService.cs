namespace SyncLocalCloud.MobileClient.Services;

public sealed class FolderAutoSyncService(
    LocalSyncPreferencesStore prefsStore,
    SyncApiClient apiClient)
{
    private readonly SemaphoreSlim _syncLock = new(1, 1);

    public async Task<int> SyncEnabledFoldersAsync(
        Action<string>? onStatusChanged = null,
        CancellationToken ct = default)
    {
        if (!await _syncLock.WaitAsync(0, ct))
            return 0;

        int completedCount = 0;
        int totalFiles = 0;

        void Report(string msg)
        {
            onStatusChanged?.Invoke(msg);
            SyncStatusBus.Publish(completedCount, totalFiles, msg);
        }

        try
        {
            var hasPermission = await EnsureAllFilesPermissionAsync(Report);
            if (!hasPermission)
                return 0;

            var rules = await prefsStore.GetFolderRulesAsync();
            var enabledRules = rules.Where(r => r.IsEnabled).ToList();
            if (enabledRules.Count == 0)
            {
                Report("Нет выбранных папок для синхронизации");
                return 0;
            }

            // 1. Собираем полный список файлов для точного счётчика (синхронизировано / всего)
            var queue = new List<(string LocalPath, string RemotePath, string FileName, long Size, long Ticks, bool AlreadyDone)>();

            foreach (var rule in enabledRules)
            {
                ct.ThrowIfCancellationRequested();
                if (!Directory.Exists(rule.LocalDevicePath))
                    continue;

                IEnumerable<string> files;
                try
                {
                    files = Directory.EnumerateFiles(rule.LocalDevicePath, "*.*", SearchOption.AllDirectories)
                        .OrderBy(f => f);
                }
                catch
                {
                    continue;
                }

                foreach (var localFile in files)
                {
                    ct.ThrowIfCancellationRequested();
                    var fileName = Path.GetFileName(localFile);
                    if (string.IsNullOrWhiteSpace(fileName) ||
                        fileName.StartsWith('.') ||
                        fileName.StartsWith(".trashed", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    FileInfo info;
                    try
                    {
                        info = new FileInfo(localFile);
                        if (!info.Exists || info.Length == 0)
                            continue;
                    }
                    catch
                    {
                        continue;
                    }

                    var ticks = info.LastWriteTimeUtc.Ticks;
                    var isDone = await prefsStore.IsAlreadyUploadedAsync(localFile, info.Length, ticks);
                    if (isDone) completedCount++;

                    var relSubPath = Path.GetRelativePath(rule.LocalDevicePath, localFile).Replace('\\', '/');
                    var remotePath = $"{rule.RemoteSubspaceFolder.TrimEnd('/')}/{relSubPath}";

                    queue.Add((localFile, remotePath, fileName, info.Length, ticks, isDone));
                }
            }

            totalFiles = queue.Count;
            Report(completedCount == totalFiles
                ? "Все файлы синхронизированы"
                : $"Синхронизация: {completedCount} из {totalFiles}...");

            int newlyUploaded = 0;

            foreach (var item in queue.Where(q => !q.AlreadyDone))
            {
                ct.ThrowIfCancellationRequested();

                var ok = await TryUploadWithRetryAsync(item.LocalPath, item.RemotePath, item.FileName, Report, ct);
                if (ok)
                {
                    await prefsStore.MarkAsUploadedAsync(item.LocalPath, item.Size, item.Ticks);
                    completedCount++;
                    newlyUploaded++;
                    Report($"Загружено: {item.FileName}");
                }
            }

            Report("Все файлы синхронизированы");
            return newlyUploaded;
        }
        catch (Exception ex)
        {
            Report($"Ошибка: {ex.Message}");
            return 0;
        }
        finally
        {
            _syncLock.Release();
        }
    }

    private async Task<bool> TryUploadWithRetryAsync(
        string localFile,
        string remotePath,
        string fileName,
        Action<string> report,
        CancellationToken ct)
    {
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                report(attempt == 1
                    ? $"Загрузка: {fileName}..."
                    : $"Повтор ({attempt}/3): {fileName}...");

                await apiClient.UploadFileAsync(localFile, remotePath, progress: null, ct);
                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                report($"Сбой на {fileName}: {ex.Message}");
                if (attempt < 3)
                    await Task.Delay(TimeSpan.FromSeconds(attempt * 2), ct);
            }
        }

        return false;
    }

    private static Task<bool> EnsureAllFilesPermissionAsync(Action<string> report)
    {
#if ANDROID
        if (OperatingSystem.IsAndroidVersionAtLeast(30) && !Android.OS.Environment.IsExternalStorageManager)
        {
            report("Требуется разрешение «Доступ ко всем файлам»");
            MainThread.BeginInvokeOnMainThread(() =>
            {
                try
                {
                    var context = Android.App.Application.Context;
                    var uri = Android.Net.Uri.Parse($"package:{context.PackageName}");
                    var intent = new Android.Content.Intent(
                        Android.Provider.Settings.ActionManageAppAllFilesAccessPermission,
                        uri);
                    intent.AddFlags(Android.Content.ActivityFlags.NewTask);
                    context.StartActivity(intent);
                }
                catch
                {
                    var fallback = new Android.Content.Intent(Android.Provider.Settings.ActionManageAllFilesAccessPermission);
                    fallback.AddFlags(Android.Content.ActivityFlags.NewTask);
                    Android.App.Application.Context.StartActivity(fallback);
                }
            });
            return Task.FromResult(false);
        }
#endif
        return Task.FromResult(true);
    }
}
