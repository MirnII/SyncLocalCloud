using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SyncLocalCloud.Application.Features.Auth;
using SyncLocalCloud.Infrastructure.Persistence;
using SyncLocalCloud.Infrastructure.Storage;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;

namespace SyncLocalCloud.DesktopHost;

public partial class MainWindow : Window
{
    public bool AllowClose { get; set; }

    public MainWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) => await LoadDashboardAsync();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        base.OnClosing(e);
    }

    private async Task LoadDashboardAsync()
    {
        try
        {
            var app = (App)System.Windows.Application.Current;
            using var scope = app.Services.CreateScope();

            var storageOptions = scope.ServiceProvider.GetRequiredService<IOptions<LocalStorageOptions>>().Value;
            var db = scope.ServiceProvider.GetRequiredService<SyncDbContext>();

            var localIp = GetLocalLanIpAddress();
            ServerEndpointsText.Text = $"API и SignalR: http://localhost:5080  |  В локальной сети (Wi-Fi): http://{localIp}:5080";
            StoragePathText.Text = $"Корневая папка хранилища: {storageOptions.StorageRootPath}";

            var users = (await db.Users
    .Include(u => u.Subspace)
    .Include(u => u.Devices)
    .ToListAsync())
    .OrderBy(u => u.CreatedAtUtc)
    .ToList();

            var viewModels = users.Select(u => new UserRowViewModel(
                u.Id,
                u.Username,
                u.IsAdmin ? "Admin" : "User",
                u.Subspace is not null
                    ? $"{FormatBytes(u.Subspace.UsedBytes)} / {FormatBytes(u.Subspace.AllocatedQuotaBytes)}"
                    : "0 Б / —",
                u.Devices.Select(d => new DeviceRowViewModel(
                    d.Id,
                    d.DeviceName,
                    d.Platform.ToString(),
                    d.IsRevoked ? "Отозван" : "Активен",
                    !d.IsRevoked)).ToList()
            )).ToList();

            UsersGrid.ItemsSource = viewModels;
            if (viewModels.Count > 0 && UsersGrid.SelectedItem is null)
            {
                UsersGrid.SelectedIndex = 0;
            }
        }
        catch (Exception ex)
        {
            StatusFooterText.Text = $"Ошибка загрузки данных: {ex.Message}";
        }
    }

    private void OnUserSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (UsersGrid.SelectedItem is UserRowViewModel selectedUser)
        {
            DevicesGrid.ItemsSource = selectedUser.Devices;
        }
        else
        {
            DevicesGrid.ItemsSource = null;
        }
    }

    private async void OnCreateUserClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var username = NewUsernameBox.Text.Trim();
            var password = NewPasswordBox.Password;
            if (!long.TryParse(QuotaGbBox.Text.Trim(), out var quotaGb) || quotaGb <= 0)
            {
                StatusFooterText.Text = "Укажите корректную квоту в гигабайтах (целое число > 0).";
                return;
            }

            var app = (App)System.Windows.Application.Current;
            using var scope = app.Services.CreateScope();
            var authService = scope.ServiceProvider.GetRequiredService<AuthService>();

            await authService.RegisterAsync(new RegisterUserRequest(
                username,
                password,
                quotaGb * 1024L * 1024L * 1024L));

            NewUsernameBox.Clear();
            NewPasswordBox.Clear();
            StatusFooterText.Text = $"Пользователь '{username}' успешно создан.";

            await LoadDashboardAsync();
        }
        catch (Exception ex)
        {
            StatusFooterText.Text = $"Ошибка создания пользователя: {ex.Message}";
        }
    }

    private async void OnRevokeDeviceClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: Guid deviceId })
            return;

        try
        {
            var app = (App)System.Windows.Application.Current;
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<SyncDbContext>();

            var device = await db.Devices.FirstOrDefaultAsync(d => d.Id == deviceId);
            if (device is not null)
            {
                var deviceName = device.DeviceName;
                db.Devices.Remove(device);
                await db.SaveChangesAsync();

                StatusFooterText.Text = $"Устройство '{deviceName}' отозвано и удалено из списка.";
                await LoadDashboardAsync();
            }
        }
        catch (Exception ex)
        {
            StatusFooterText.Text = $"Ошибка удаления устройства: {ex.Message}";
        }
    }


    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await LoadDashboardAsync();

    private void OnOpenStorageFolderClick(object sender, RoutedEventArgs e)
    {
        var app = (App)System.Windows.Application.Current;
        var options = app.Services.GetRequiredService<IOptions<LocalStorageOptions>>().Value;
        Directory.CreateDirectory(options.StorageRootPath);

        Process.Start(new ProcessStartInfo
        {
            FileName = options.StorageRootPath,
            UseShellExecute = true
        });
    }

    private static string GetLocalLanIpAddress()
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0);
            socket.Connect("8.8.8.8", 65530);
            if (socket.LocalEndPoint is IPEndPoint endPoint)
                return endPoint.Address.ToString();
        }
        catch
        {
            // Fallback если нет активного сетевого шлюза
        }

        return "127.0.0.1";
    }
    private async void OnToggleInternetAccessClick(object sender, RoutedEventArgs e)
    {
        var app = (App)System.Windows.Application.Current;
        var tunnel = app.Services.GetRequiredService<SyncLocalCloud.DesktopHost.Services.InternetTunnelService>();

        InternetAccessButton.IsEnabled = false;
        try
        {
            if (tunnel.IsRunning)
            {
                await tunnel.StopAsync();
                InternetAccessButton.Content = "🌐 Включить доступ из интернета";
                InternetAccessButton.Background = new System.Windows.Media.SolidColorBrush(
                    (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#334155"));
                StatusFooterText.Text = "Внешний доступ через интернет отключён.";
            }
            else
            {
                InternetAccessButton.Content = "⏳ Запуск туннеля...";
                StatusFooterText.Text = "Запуск защищённого HTTPS-туннеля...";
                await tunnel.StartAsync(localPort: 5080);

                InternetAccessButton.Content = "🟢 Интернет-доступ активен";
                InternetAccessButton.Background = new System.Windows.Media.SolidColorBrush(
                    (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#16A34A"));
                StatusFooterText.Text = $"Внешний адрес: {tunnel.PublicHttpsUrl} — теперь можно сгенерировать QR-код!";
            }
        }
        catch (Exception ex)
        {
            InternetAccessButton.Content = "🌐 Включить доступ из интернета";
            StatusFooterText.Text = $"Ошибка запуска туннеля: {ex.Message}";
        }
        finally
        {
            InternetAccessButton.IsEnabled = true;
        }
    }

    private async void OnShowQrInviteClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: Guid userId })
            return;

        try
        {
            var app = (App)System.Windows.Application.Current;
            using var scope = app.Services.CreateScope();
            var pairingService = scope.ServiceProvider.GetRequiredService<QrPairingService>();

            var ticket = await pairingService.CreateTicketAsync(userId);
            var localIp = GetLocalLanIpAddress();
            var serverUrl = $"http://{localIp}:5080";

            var tunnel = app.Services.GetRequiredService<SyncLocalCloud.DesktopHost.Services.InternetTunnelService>();
            var qrWindow = new QrInviteWindow(
                ticket.Username,
                serverUrl,
                tunnel.PublicHttpsUrl,
                ticket.Code,
                ticket.ExpiresAtUtc)
            {
                Owner = this
            };
            qrWindow.ShowDialog();

            // После закрытия окна обновляем список устройств (если телефон уже отсканировал код)
            await LoadDashboardAsync();
        }
        catch (Exception ex)
        {
            StatusFooterText.Text = $"Ошибка генерации QR: {ex.Message}";
        }
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["Б", "КБ", "МБ", "ГБ", "ТБ"];
        double value = bytes;
        int idx = 0;
        while (value >= 1024 && idx < units.Length - 1)
        {
            value /= 1024;
            idx++;
        }
        return $"{value:0.##} {units[idx]}";
    }

    private sealed record UserRowViewModel(
        Guid UserId,
        string Username,
        string Role,
        string QuotaDisplay,
        List<DeviceRowViewModel> Devices);

    private sealed record DeviceRowViewModel(
        Guid DeviceId,
        string DeviceName,
        string Platform,
        string Status,
        bool CanRevoke);
}
