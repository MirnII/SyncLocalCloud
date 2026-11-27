using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using SyncLocalCloud.Infrastructure.Persistence;
using System.IO;

namespace SyncLocalCloud.DesktopHost.Persistence;

public sealed class DesignTimeSyncDbContextFactory : IDesignTimeDbContextFactory<SyncDbContext>
{
    public SyncDbContext CreateDbContext(string[] args)
    {
        var tempDbPath = Path.Combine(Path.GetTempPath(), "synclocalcloud_design.db");
        var optionsBuilder = new DbContextOptionsBuilder<SyncDbContext>();
        optionsBuilder.UseSqlite($"Data Source={tempDbPath}", sqliteOptions =>
        {
            sqliteOptions.MigrationsAssembly(typeof(SyncDbContext).Assembly.FullName);
        });

        return new SyncDbContext(optionsBuilder.Options);
    }
}
