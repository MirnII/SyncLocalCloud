namespace SyncLocalCloud.Infrastructure.Watcher;

public sealed class FileWatcherOptions
{
    public const string SectionName = "FileWatcher";

   
    public int DebounceMilliseconds { get; init; } = 750;

    
    public int InternalBufferSizeBytes { get; init; } = 65536;
}
