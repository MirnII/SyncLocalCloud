using SQLite;

namespace SyncLocalCloud.MobileClient.Services;

[Table("sync_folder_rules")]
public sealed class SyncFolderRule
{
    [PrimaryKey]
    public string CategoryKey { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string LocalDevicePath { get; set; } = string.Empty;
    public string RemoteSubspaceFolder { get; set; } = string.Empty;
    public bool IsEnabled { get; set; }
}

[Table("sync_state")]
public sealed class LocalSyncState
{
    [PrimaryKey]
    public int Id { get; set; } = 1;
    public long LastSyncedSequenceNumber { get; set; }
    public bool IsInitialFolderSetupDone { get; set; }
}

[Table("uploaded_local_files")]
public sealed class UploadedLocalFileRecord
{
    [PrimaryKey]
    public string LocalFullPath { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public long LastWriteTicksUtc { get; set; }
}


public sealed class LocalSyncPreferencesStore
{
    private SQLiteAsyncConnection? _db;

    public string ComputerFilesLocalDirectory { get; } = EnsureComputerFolder();

    private static string EnsureComputerFolder()
    {
        string baseDir;
#if ANDROID
        var publicDownloads = Android.OS.Environment.GetExternalStoragePublicDirectory(
            Android.OS.Environment.DirectoryDownloads)?.AbsolutePath;
        baseDir = !string.IsNullOrWhiteSpace(publicDownloads)
            ? publicDownloads
            : FileSystem.AppDataDirectory;
#else
        baseDir = FileSystem.AppDataDirectory;
#endif
        var computerDir = Path.Combine(baseDir, "SyncLocalCloud — Компьютер");
        try
        {
            Directory.CreateDirectory(computerDir);
            return computerDir;
        }
        catch
        {
            var fallback = Path.Combine(FileSystem.AppDataDirectory, "Компьютер");
            Directory.CreateDirectory(fallback);
            return fallback;
        }
    }

    private async Task<SQLiteAsyncConnection> GetDbAsync()
    {
        if (_db is not null)
            return _db;

        var dbPath = Path.Combine(FileSystem.AppDataDirectory, "mobile_sync_prefs.db3");
        _db = new SQLiteAsyncConnection(dbPath);
        await _db.CreateTableAsync<SyncFolderRule>();
        await _db.CreateTableAsync<LocalSyncState>();
        await _db.CreateTableAsync<UploadedLocalFileRecord>();


        if (await _db.Table<SyncFolderRule>().CountAsync() == 0)
        {
            await _db.InsertAllAsync(BuildDefaultRules());
        }

        return _db;
    }

    public async Task<List<SyncFolderRule>> GetFolderRulesAsync()
    {
        var db = await GetDbAsync();
        return await db.Table<SyncFolderRule>().ToListAsync();
    }

    public async Task<bool> IsAlreadyUploadedAsync(string localFullPath, long sizeBytes, long lastWriteTicksUtc)
    {
        var db = await GetDbAsync();
        var existing = await db.FindAsync<UploadedLocalFileRecord>(localFullPath);
        return existing is not null
            && existing.SizeBytes == sizeBytes
            && existing.LastWriteTicksUtc == lastWriteTicksUtc;
    }

    public async Task MarkAsUploadedAsync(string localFullPath, long sizeBytes, long lastWriteTicksUtc)
    {
        var db = await GetDbAsync();
        await db.InsertOrReplaceAsync(new UploadedLocalFileRecord
        {
            LocalFullPath = localFullPath,
            SizeBytes = sizeBytes,
            LastWriteTicksUtc = lastWriteTicksUtc
        });
    }

    public async Task SaveFolderRulesAsync(IEnumerable<SyncFolderRule> rules)
    {
        var db = await GetDbAsync();
        foreach (var rule in rules)
        {
            await db.InsertOrReplaceAsync(rule);
        }

        var state = await GetStateAsync();
        state.IsInitialFolderSetupDone = true;
        await db.InsertOrReplaceAsync(state);
    }

    public async Task<LocalSyncState> GetStateAsync()
    {
        var db = await GetDbAsync();
        return await db.FindAsync<LocalSyncState>(1) ?? new LocalSyncState { Id = 1 };
    }

    public async Task UpdateLastSequenceAsync(long sequenceNumber)
    {
        var db = await GetDbAsync();
        var state = await GetStateAsync();
        state.LastSyncedSequenceNumber = sequenceNumber;
        await db.InsertOrReplaceAsync(state);
    }

    private static List<SyncFolderRule> BuildDefaultRules()
    {
        string GetAndroidPublicDir(string type, string fallbackSub)
        {
#if ANDROID
            var dir = Android.OS.Environment.GetExternalStoragePublicDirectory(type)?.AbsolutePath;
            if (!string.IsNullOrWhiteSpace(dir))
                return dir;
#endif
            return Path.Combine(FileSystem.AppDataDirectory, fallbackSub);
        }

#if ANDROID
        var dcimCamera = Path.Combine(
            GetAndroidPublicDir(Android.OS.Environment.DirectoryDcim!, "DCIM"),
            "Camera");
        var screenshots = Path.Combine(
            GetAndroidPublicDir(Android.OS.Environment.DirectoryPictures!, "Pictures"),
            "Screenshots");
        var downloads = GetAndroidPublicDir(Android.OS.Environment.DirectoryDownloads!, "Download");
        var documents = GetAndroidPublicDir(Android.OS.Environment.DirectoryDocuments!, "Documents");
        var music = GetAndroidPublicDir(Android.OS.Environment.DirectoryMusic!, "Music");
#else
        var dcimCamera = Path.Combine(FileSystem.AppDataDirectory, "Camera");
        var screenshots = Path.Combine(FileSystem.AppDataDirectory, "Screenshots");
        var downloads = Path.Combine(FileSystem.AppDataDirectory, "Downloads");
        var documents = Path.Combine(FileSystem.AppDataDirectory, "Documents");
        var music = Path.Combine(FileSystem.AppDataDirectory, "Music");
#endif

        return
        [
            new SyncFolderRule
            {
                CategoryKey = "camera",
                DisplayName = "Фото и видео камеры",
                LocalDevicePath = dcimCamera,
                RemoteSubspaceFolder = "Телефон/Фото и видео",
                IsEnabled = true
            },
            new SyncFolderRule
            {
                CategoryKey = "screenshots",
                DisplayName = "Скриншоты",
                LocalDevicePath = screenshots,
                RemoteSubspaceFolder = "Телефон/Скриншоты",
                IsEnabled = false
            },
            new SyncFolderRule
            {
                CategoryKey = "downloads",
                DisplayName = "Загрузки",
                LocalDevicePath = downloads,
                RemoteSubspaceFolder = "Телефон/Загрузки",
                IsEnabled = false
            },
            new SyncFolderRule
            {
                CategoryKey = "documents",
                DisplayName = "Документы",
                LocalDevicePath = documents,
                RemoteSubspaceFolder = "Телефон/Документы",
                IsEnabled = false
            },
            new SyncFolderRule
            {
                CategoryKey = "music",
                DisplayName = "Музыка и аудио",
                LocalDevicePath = music,
                RemoteSubspaceFolder = "Телефон/Музыка",
                IsEnabled = false
            }
        ];
    }
}
