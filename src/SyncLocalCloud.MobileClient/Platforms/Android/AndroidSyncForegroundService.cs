using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.App;
using SyncLocalCloud.MobileClient.Services;

namespace SyncLocalCloud.MobileClient.Platforms.Android;

[Service(
    Name = "com.companyname.synclocalcloud.mobileclient.AndroidSyncForegroundService",
    Exported = false,
    ForegroundServiceType = ForegroundService.TypeDataSync)]
public sealed class AndroidSyncForegroundService : Service
{
    public const string ChannelId = "synclocalcloud_sync_channel";
    public const int NotificationId = 1001;

    private PowerManager.WakeLock? _wakeLock;
    private CancellationTokenSource? _cts;
    private static int _isRunning;
    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        CreateNotificationChannel();

        var notification = BuildNotification("Синхронизация файлов с ПК...");
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            StartForeground(NotificationId, notification, ForegroundService.TypeDataSync);
        }
        else
        {
            StartForeground(NotificationId, notification);
        }

        // Если фоновая выгрузка уже идёт — не отменяем её!
        if (Interlocked.CompareExchange(ref _isRunning, 1, 0) != 0)
        {
            return StartCommandResult.NotSticky;
        }

        AcquireWakeLock();

        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                var syncService = IPlatformApplication.Current?.Services.GetService<FolderAutoSyncService>();
                if (syncService is not null)
                {
                    await syncService.SyncEnabledFoldersAsync(status =>
                    {
                        UpdateNotification(status);
                        SyncStatusBus.Publish(SyncStatusBus.Latest.SyncedCount, SyncStatusBus.Latest.TotalCount, status);
                    }, token);
                }
            }
            catch (System.OperationCanceledException)
            {
                // Штатная остановка службы
            }
            catch (Exception ex)
            {
                SyncStatusBus.Publish(SyncStatusBus.Latest.SyncedCount, SyncStatusBus.Latest.TotalCount, $"Ошибка фоновой службы: {ex.Message}");

            }
            finally
            {
                Interlocked.Exchange(ref _isRunning, 0);
                ReleaseWakeLock();
                StopForeground(StopForegroundFlags.Remove);
                StopSelf(startId);
            }
        }, token);

        return StartCommandResult.NotSticky;
    }

    public override void OnDestroy()
    {
        Interlocked.Exchange(ref _isRunning, 0);
        _cts?.Cancel();
        ReleaseWakeLock();
        base.OnDestroy();
    }

    private void AcquireWakeLock()
    {
        if (_wakeLock is { IsHeld: true })
            return;

        var pm = (PowerManager?)GetSystemService(PowerService);
        _wakeLock = pm?.NewWakeLock(WakeLockFlags.Partial, "SyncLocalCloud::BackgroundSyncWakeLock");
        _wakeLock?.Acquire(30 * 60 * 1000L); // Максимум 30 минут защиты от сна
    }

    private void ReleaseWakeLock()
    {
        if (_wakeLock is { IsHeld: true })
        {
            _wakeLock.Release();
        }
        _wakeLock = null;
    }

    private void CreateNotificationChannel()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26))
            return;

        var channel = new NotificationChannel(
            ChannelId,
            "Синхронизация SyncLocalCloud",
            NotificationImportance.Low)
        {
            Description = "Фоновая выгрузка файлов на домашний ПК"
        };

        var manager = (NotificationManager?)GetSystemService(NotificationService);
        manager?.CreateNotificationChannel(channel);
    }

    private Notification BuildNotification(string text)
    {
        return new NotificationCompat.Builder(this, ChannelId)
            .SetContentTitle("SyncLocalCloud")
            .SetContentText(text)
            .SetSmallIcon(global::Android.Resource.Drawable.StatSysUpload)
            .SetOngoing(true)
            .SetOnlyAlertOnce(true)
            .Build();
    }

    private void UpdateNotification(string text)
    {
        var manager = (NotificationManager?)GetSystemService(NotificationService);
        manager?.Notify(NotificationId, BuildNotification(text));
    }

    public static void StartSyncInBackground()
    {
        var context = global::Android.App.Application.Context;
        var intent = new Intent(context, typeof(AndroidSyncForegroundService));
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            context.StartForegroundService(intent);
        }
        else
        {
            context.StartService(intent);
        }
    }
}
