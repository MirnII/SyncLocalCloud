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

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(SyncDbContext).Assembly);
    }
}
