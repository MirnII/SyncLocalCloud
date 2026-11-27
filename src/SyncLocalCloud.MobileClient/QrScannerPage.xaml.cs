using System.Text.Json;
using SyncLocalCloud.MobileClient.Services;
using ZXing.Net.Maui;
using ZXing.Net.Maui.Controls;

namespace SyncLocalCloud.MobileClient;

public partial class QrScannerPage : ContentPage
{
    private readonly SyncApiClient _apiClient;
    private CameraBarcodeReaderView? _readerView;
    private CancellationTokenSource? _laserCts;
    private int _isProcessing;
    private bool _isTorchOn;

    public QrScannerPage(SyncApiClient apiClient)
    {
        InitializeComponent();
        _apiClient = apiClient;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        var status = await Permissions.CheckStatusAsync<Permissions.Camera>();
        if (status != PermissionStatus.Granted)
        {
            status = await Permissions.RequestAsync<Permissions.Camera>();
        }

        if (status != PermissionStatus.Granted)
        {
            ScannerStatusLabel.Text = "Нет доступа к камере. Введите данные вручную.";
            return;
        }

        ScannerStatusLabel.Text = "Ожидание QR-кода...";

        // Создаём камеру строго после получения разрешения Android/iOS
        if (_readerView is null)
        {
            _readerView = new CameraBarcodeReaderView
            {
                Options = new BarcodeReaderOptions
                {
                    Formats = BarcodeFormat.QrCode,
                    AutoRotate = true,
                    Multiple = false
                },
                IsDetecting = true,
                HorizontalOptions = LayoutOptions.Fill,
                VerticalOptions = LayoutOptions.Fill
            };
            _readerView.BarcodesDetected += OnBarcodesDetected;
            CameraHost.Content = _readerView;
        }
        else
        {
            _readerView.IsDetecting = true;
        }

        StartLaserAnimation();
    }

    protected override void OnDisappearing()
    {
        _laserCts?.Cancel();
        if (_readerView is not null)
        {
            _readerView.IsDetecting = false;
            _readerView.IsTorchOn = false;
        }
        base.OnDisappearing();
    }

    private void StartLaserAnimation()
    {
        _laserCts?.Cancel();
        _laserCts = new CancellationTokenSource();
        var token = _laserCts.Token;

        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    await LaserLine.TranslateToAsync(0, 248, 1400, Easing.SinInOut);
                    if (token.IsCancellationRequested) break;
                    await LaserLine.TranslateToAsync(0, 6, 1400, Easing.SinInOut);
                }
            }
            catch
            {
                // Игнорируем отмену анимации при закрытии экрана
            }
        });
    }

    private void OnToggleTorchClicked(object? sender, EventArgs e)
    {
        if (_readerView is null)
            return;

        _isTorchOn = !_isTorchOn;
        _readerView.IsTorchOn = _isTorchOn;
        TorchButton.BackgroundColor = _isTorchOn ? Color.FromArgb("#2563EB") : Color.FromArgb("#334155");
        TorchButton.Text = _isTorchOn ? "🔦 Вкл" : "🔦 Фонарик";
    }

    private void OnBarcodesDetected(object? sender, BarcodeDetectionEventArgs e)
    {
        var first = e.Results?.FirstOrDefault();
        if (first is null || string.IsNullOrWhiteSpace(first.Value))
            return;

        if (Interlocked.Exchange(ref _isProcessing, 1) != 0)
            return;

        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try
            {
                if (_readerView is not null)
                {
                    _readerView.IsDetecting = false;
                    _readerView.IsTorchOn = false;
                }

                ScannerStatusLabel.Text = "QR-код распознан! Подключение к ПК...";

                using var doc = JsonDocument.Parse(first.Value);
                var root = doc.RootElement;

                var localUrl = root.TryGetProperty("localUrl", out var locProp) && locProp.ValueKind == JsonValueKind.String
                    ? locProp.GetString()
                    : root.GetProperty("url").GetString();

                var remoteUrl = root.TryGetProperty("remoteUrl", out var remProp) && remProp.ValueKind == JsonValueKind.String
                    ? remProp.GetString()
                    : null;

                var code = root.GetProperty("code").GetString();

                if (string.IsNullOrWhiteSpace(localUrl) || string.IsNullOrWhiteSpace(code))
                    throw new InvalidOperationException("QR-код не относится к SyncLocalCloud.");

                await _apiClient.PairByQrAsync(localUrl, remoteUrl, code);
                ScannerStatusLabel.Text = "Устройство успешно привязано!";
                await Navigation.PopModalAsync();
            }
            catch (Exception ex)
            {
                ScannerStatusLabel.Text = $"Ошибка: {ex.Message}";
                await Task.Delay(1500);
                Interlocked.Exchange(ref _isProcessing, 0);
                if (_readerView is not null)
                    _readerView.IsDetecting = true;
            }
        });
    }

    private async void OnManualEntryClicked(object? sender, EventArgs e)
    {
        if (_readerView is not null)
        {
            _readerView.IsDetecting = false;
            _readerView.IsTorchOn = false;
        }

        await Navigation.PopModalAsync();
    }
}
