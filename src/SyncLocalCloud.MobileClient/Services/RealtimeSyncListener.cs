using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;

namespace SyncLocalCloud.MobileClient.Services;

public sealed record SubspaceUpdateNotification(
    long LatestSequenceNumber,
    Guid? ExcludeDeviceId);

public sealed class RealtimeSyncListener(SyncApiClient apiClient) : IAsyncDisposable
{
    private HubConnection? _connection;
    private Guid _currentDeviceId;

    public event Func<long, Task>? OnRemoteChangesDetected;
    public event Action<string>? OnConnectionStateChanged;

    public bool IsConnected => _connection?.State == HubConnectionState.Connected;

    public async Task StartAsync(CancellationToken ct = default)
    {
        await StopAsync();

        var session = await apiClient.EnsureValidSessionAsync(ct);
        _currentDeviceId = session.DeviceId;

        var hubUrl = $"{session.ServerBaseUrl}/hubs/sync";

        _connection = new HubConnectionBuilder()
            .WithUrl(hubUrl, options =>
            {
                // Передаём свежий JWT при каждом подключении или реконнекте
                options.AccessTokenProvider = async () =>
                {
                    var valid = await apiClient.EnsureValidSessionAsync();
                    return valid.AccessToken;
                };
            })
            .WithAutomaticReconnect([
                TimeSpan.Zero,
                TimeSpan.FromSeconds(2),
                TimeSpan.FromSeconds(5),
                TimeSpan.FromSeconds(15),
                TimeSpan.FromSeconds(30)
            ])
            .Build();

        _connection.On<JsonElement>("SubspaceUpdated", async payload =>
        {
            long latestSeq = 0;
            Guid? excludeDeviceId = null;

            if (payload.TryGetProperty("latestSequenceNumber", out var seqProp))
                latestSeq = seqProp.GetInt64();

            if (payload.TryGetProperty("excludeDeviceId", out var devProp) &&
                devProp.ValueKind == JsonValueKind.String &&
                Guid.TryParse(devProp.GetString(), out var parsedDev))
            {
                excludeDeviceId = parsedDev;
            }

            // Игнорируем уведомление, если его инициировал этот же телефон
            if (excludeDeviceId.HasValue && excludeDeviceId.Value == _currentDeviceId)
                return;

            if (OnRemoteChangesDetected is not null)
                await OnRemoteChangesDetected.Invoke(latestSeq);
        });

        _connection.Reconnecting += _ =>
        {
            OnConnectionStateChanged?.Invoke("Переподключение к ПК...");
            return Task.CompletedTask;
        };

        _connection.Reconnected += async _ =>
        {
            OnConnectionStateChanged?.Invoke("Подключено (Real-time)");
            // После восстановления связи досинхронизируем пропущенные дельты
            if (OnRemoteChangesDetected is not null)
                await OnRemoteChangesDetected.Invoke(0);
        };

        _connection.Closed += _ =>
        {
            OnConnectionStateChanged?.Invoke("Отключено");
            return Task.CompletedTask;
        };

        await _connection.StartAsync(ct);
        OnConnectionStateChanged?.Invoke("Подключено (Real-time)");
    }

    public async Task StopAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
            _connection = null;
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
