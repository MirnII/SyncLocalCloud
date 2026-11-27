namespace SyncLocalCloud.Domain.Interfaces;

public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
    void ClearTrackedChanges();
    Task ExecuteWithConcurrencyRetryAsync(Func<Task> action, int maxAttempts = 4, CancellationToken cancellationToken = default);
}
