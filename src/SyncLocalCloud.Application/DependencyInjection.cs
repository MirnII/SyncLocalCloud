using Microsoft.Extensions.DependencyInjection;
using SyncLocalCloud.Application.Features.Auth;
using SyncLocalCloud.Application.Features.Sync;
using SyncLocalCloud.Application.Interfaces.Sync;

namespace SyncLocalCloud.Application;

public static class ApplicationServiceCollectionExtensions
{
    public static IServiceCollection AddSyncApplication(this IServiceCollection services)
    {
        services.AddScoped<AuthService>();
        services.AddScoped<FileSyncService>();
        services.AddScoped<IDiskChangeHandler, DiskChangeEventHandler>();
        services.AddScoped<QrPairingService>();

        return services;
    }
}
