using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SyncLocalCloud.Application.Interfaces.Persistence;
using SyncLocalCloud.Application.Interfaces.Security;
using SyncLocalCloud.Application.Interfaces.Sync;
using SyncLocalCloud.Domain.Interfaces;
using SyncLocalCloud.Infrastructure.Persistence;
using SyncLocalCloud.Infrastructure.Persistence.Repositories;
using SyncLocalCloud.Infrastructure.Security;
using SyncLocalCloud.Infrastructure.Storage;
using SyncLocalCloud.Infrastructure.Watcher;

namespace SyncLocalCloud.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddSyncInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        string sqliteDatabasePath)
    {
        // 1. Options
        services.Configure<LocalStorageOptions>(configuration.GetSection(LocalStorageOptions.SectionName));
        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));
        services.Configure<FileWatcherOptions>(configuration.GetSection(FileWatcherOptions.SectionName));

        // 2. Persistence (EF Core + SQLite WAL + Repositories)
        var dbDirectory = Path.GetDirectoryName(sqliteDatabasePath);
        if (!string.IsNullOrWhiteSpace(dbDirectory))
        {
            Directory.CreateDirectory(dbDirectory);
        }

        var connectionString = $"Data Source={sqliteDatabasePath};Cache=Shared;Pooling=True";
        services.AddSingleton<SqlitePragmaInterceptor>();
        services.AddDbContext<SyncDbContext>((sp, options) =>
        {
            var interceptor = sp.GetRequiredService<SqlitePragmaInterceptor>();
            options.UseSqlite(connectionString, sqliteOptions => sqliteOptions.CommandTimeout(30))
                   .AddInterceptors(interceptor);
        });
        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<SyncDbContext>());
        services.AddScoped<IUserRepository, EfUserRepository>();
        services.AddScoped<IFileIndexRepository, EfFileIndexRepository>();

        // 3. Storage
        services.AddSingleton<IStorageProvider>(sp =>
        {
            var options = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<LocalStorageOptions>>().Value;
            return new LocalSubspaceStorageProvider(options);
        });
        // 4. Security
        services.AddSingleton<IFileHasher, Sha256FileHasher>();
        services.AddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();
        services.AddSingleton<ITokenService, JwtTokenService>();

        // 5. FileSystemWatcher & Suppression
        services.AddSingleton<IFileSyncSuppressionTracker, FileSyncSuppressionTracker>();
        services.AddHostedService<SubspaceFileWatcherService>();

        return services;
    }
}
