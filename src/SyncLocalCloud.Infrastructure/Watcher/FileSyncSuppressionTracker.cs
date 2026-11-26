using System.Collections.Concurrent;
using SyncLocalCloud.Application.Interfaces.Sync;

namespace SyncLocalCloud.Infrastructure.Watcher;

public sealed class FileSyncSuppressionTracker : IFileSyncSuppressionTracker
{
    private readonly ConcurrentDictionary<string, int> _suppressedCounts = new(StringComparer.OrdinalIgnoreCase);

    public IDisposable Suppress(Guid userId, string normalizedRelativePath)
    {
        var key = BuildKey(userId, normalizedRelativePath);
        _suppressedCounts.AddOrUpdate(key, 1, static (_, current) => current + 1);
        return new SuppressionScope(this, key);
    }

    public bool IsSuppressed(Guid userId, string normalizedRelativePath)
    {
        var key = BuildKey(userId, normalizedRelativePath);
        return _suppressedCounts.TryGetValue(key, out var count) && count > 0;
    }

    private void Release(string key)
    {
        _suppressedCounts.AddOrUpdate(key, 0, static (_, current) => current > 1 ? current - 1 : 0);
        if (_suppressedCounts.TryGetValue(key, out var remaining) && remaining <= 0)
        {
            _suppressedCounts.TryRemove(new KeyValuePair<string, int>(key, 0));
        }
    }

    private static string BuildKey(Guid userId, string normalizedRelativePath) =>
        $"{userId:N}:{normalizedRelativePath}";

    private sealed class SuppressionScope(FileSyncSuppressionTracker tracker, string key) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                tracker.Release(key);
            }
        }
    }
}
