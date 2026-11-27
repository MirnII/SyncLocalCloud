namespace SyncLocalCloud.MobileClient.Services;

public sealed record SyncProgressSnapshot(
    int SyncedCount,
    int TotalCount,
    string StatusText);

public static class SyncStatusBus
{
    public static SyncProgressSnapshot Latest { get; private set; } = new(0, 0, "Ожидание синхронизации");

    public static event Action<SyncProgressSnapshot>? ProgressChanged;

    public static void Publish(int syncedCount, int totalCount, string statusText)
    {
        var snapshot = new SyncProgressSnapshot(syncedCount, totalCount, statusText);
        Latest = snapshot;
        ProgressChanged?.Invoke(snapshot);
    }
}
