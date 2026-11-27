using Microsoft.EntityFrameworkCore;
using SyncLocalCloud.Domain.Entities;
using SyncLocalCloud.Domain.Interfaces;

namespace SyncLocalCloud.Infrastructure.Persistence;

public sealed class SyncDbContext : DbContext, IUnitOfWork
{
    public DbSet<UserAccount> Users => Set<UserAccount>();
    public DbSet<UserSubspace> Subspaces => Set<UserSubspace>();
    public DbSet<ClientDevice> Devices => Set<ClientDevice>();
    public DbSet<SyncedFileEntry> FileEntries => Set<SyncedFileEntry>();
    public DbSet<SyncDeltaLog> DeltaLogs => Set<SyncDeltaLog>();
    public DbSet<SubscriptionPlan> Subscriptions => Set<SubscriptionPlan>();

    public SyncDbContext(DbContextOptions<SyncDbContext> options) : base(options)
    {
    }
    public void ClearTrackedChanges() => ChangeTracker.Clear();
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(SyncDbContext).Assembly);
    }
    public async Task ExecuteWithConcurrencyRetryAsync(
    Func<Task> action,
    int maxAttempts = 4,
    CancellationToken cancellationToken = default)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                await action();
                return;
            }
            catch (DbUpdateConcurrencyException) when (attempt < maxAttempts)
            {
                ChangeTracker.Clear();
                await Task.Delay(50 * attempt, cancellationToken);
            }
        }
    }
}
