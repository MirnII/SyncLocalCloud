using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using SyncLocalCloud.Application;
using SyncLocalCloud.Application.Interfaces.Sync;
using SyncLocalCloud.DesktopHost.Api;
using SyncLocalCloud.DesktopHost.Configuration;
using SyncLocalCloud.DesktopHost.Tray;
using SyncLocalCloud.Infrastructure;
using SyncLocalCloud.Infrastructure.Persistence;
using SyncLocalCloud.Infrastructure.Security;
using System.IO;
using System.Text;
using System.Text.Json.Serialization;
using System.Windows;
namespace SyncLocalCloud.DesktopHost;

public partial class App : System.Windows.Application
{
    private WebApplication? _webApp;

    private TrayIconManager? _trayManager;
    private MainWindow? _mainWindow;
    public IServiceProvider Services => _webApp?.Services
        ?? throw new InvalidOperationException("Сервер приложения ещё не инициализирован.");

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        try
        {
            var appDataRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SyncLocalCloud");

            var sqliteDbPath = Path.Combine(appDataRoot, "synclocalcloud.db");
            var jwtSigningKey = HostBootstrapHelper.EnsureJwtSigningKey(appDataRoot);

            var builder = WebApplication.CreateBuilder(e.Args);

            // Подставляем сгенерированный секретный ключ JWT в конфигурацию
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{JwtOptions.SectionName}:SigningKeyBase64"] = jwtSigningKey
            });

            // Настройка Kestrel: слушаем все сетевые интерфейсы (LAN + WAN через проброс порта/DDNS)
            builder.WebHost.ConfigureKestrel(kestrel =>
            {
                kestrel.Limits.MaxRequestBodySize = 64L * 1024 * 1024; // 64 МБ на чанк
                kestrel.ListenAnyIP(5080);
            });

            // Регистрация слоёв Clean Architecture
            builder.Services.AddSyncApplication();
            builder.Services.AddSyncInfrastructure(builder.Configuration, sqliteDbPath);

            // Регистрация SignalR и уведомлений
            builder.Services.AddSignalR();
            builder.Services.AddSingleton<ISyncNotifier, SignalRSyncNotifier>();
            builder.Services.AddSingleton<Services.InternetTunnelService>();

            // Глобальная обработка DomainException -> ProblemDetails
            builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
            builder.Services.AddProblemDetails();

            // JWT-аутентификация (включая поддержку SignalR WebSockets через ?access_token=...)
            var keyBytes = Convert.FromBase64String(jwtSigningKey);
            builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                .AddJwtBearer(options =>
                {
                    options.MapInboundClaims = false;
                    options.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateIssuer = true,
                        ValidIssuer = "SyncLocalCloud.Host",
                        ValidateAudience = true,
                        ValidAudience = "SyncLocalCloud.Clients",
                        ValidateIssuerSigningKey = true,
                        IssuerSigningKey = new SymmetricSecurityKey(keyBytes),
                        ValidateLifetime = true,
                        ClockSkew = TimeSpan.FromSeconds(30)
                    };

                    options.Events = new JwtBearerEvents
                    {
                        OnMessageReceived = context =>
                        {
                            var accessToken = context.Request.Query["access_token"];
                            var path = context.HttpContext.Request.Path;
                            if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs/sync"))
                            {
                                context.Token = accessToken;
                            }
                            return Task.CompletedTask;
                        }
                    };
                });

            builder.Services.AddAuthorization();
            builder.Services.ConfigureHttpJsonOptions(options =>
            {
                options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
            });
            builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Warning);
            var app = builder.Build();

            // Автоматическое создание БД и применение миграций SQLite при старте
            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<SyncDbContext>();
                await db.Database.MigrateAsync();
            }

            app.UseExceptionHandler();
            app.UseAuthentication();
            app.UseAuthorization();

            app.MapSyncApi();
            app.MapHub<SyncHub>("/hubs/sync");

            _webApp = app;
            await _webApp.StartAsync();
            var storageOptions = _webApp.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<SyncLocalCloud.Infrastructure.Storage.LocalStorageOptions>>().Value;
            _mainWindow = new MainWindow();
            _trayManager = new TrayIconManager(
                _mainWindow,
                storageOptions.StorageRootPath,
                onExitRequested: () =>
                {
                    _mainWindow.AllowClose = true;
                    Shutdown();
                });

            _mainWindow.Show();
            _trayManager.ShowBalloonNotification(
                "SyncLocalCloud запущен",
                "Сервер синхронизации работает в фоне (порт 5080).");
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                $"Критическая ошибка запуска SyncLocalCloud Host:\n{ex.Message}",
                "SyncLocalCloud — Ошибка запуска",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        _trayManager?.Dispose();
        if (_webApp is not null)
        {
            await _webApp.StopAsync(TimeSpan.FromSeconds(5));
            await _webApp.DisposeAsync();
        }

        base.OnExit(e);
    }
}
