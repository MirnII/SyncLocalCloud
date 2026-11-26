using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SyncLocalCloud.Application.Interfaces.Security;
using SyncLocalCloud.Application.Interfaces.Sync;
using SyncLocalCloud.Domain.Interfaces;
using SyncLocalCloud.Infrastructure.Persistence;
using SyncLocalCloud.Infrastructure.Security;
using SyncLocalCloud.Infrastructure.Storage;
using SyncLocalCloud.Infrastructure.Watcher;

namespace SyncLocalCloud.Infrastructure;

public static class PersistenceServiceCollectionExtensions
{
    public static IServiceCollection AddSyncPersistence(
        this IServiceCollection services,
        IConfiguration configuration,
        string sqliteDatabasePath)
    {
        services.Configure<LocalStorageOptions>(configuration.GetSection(LocalStorageOptions.SectionName));
        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));
        services.Configure<FileWatcherOptions>(configuration.GetSection(FileWatcherOptions.SectionName));


        var directory = Path.GetDirectoryName(sqliteDatabasePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var connectionString = $"Data Source={sqliteDatabasePath};Cache=Shared;Pooling=True";

        services.AddSingleton<SqlitePragmaInterceptor>();

        services.AddDbContext<SyncDbContext>((sp, options) =>
        {
            var interceptor = sp.GetRequiredService<SqlitePragmaInterceptor>();
            options.UseSqlite(connectionString, sqliteOptions =>
            {
                sqliteOptions.CommandTimeout(30);
            })
            .AddInterceptors(interceptor);
        });

        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<SyncDbContext>());
        services.AddSingleton<IStorageProvider, LocalSubspaceStorageProvider>();
        services.AddSingleton<IFileHasher, Sha256FileHasher>();
        services.AddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();
        services.AddSingleton<ITokenService, JwtTokenService>();
        services.AddSingleton<IFileSyncSuppressionTracker, FileSyncSuppressionTracker>();
        services.AddHostedService<SubspaceFileWatcherService>();

        return services;
    }
}
