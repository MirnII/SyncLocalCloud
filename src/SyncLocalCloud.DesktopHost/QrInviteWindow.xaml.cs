using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;
using QRCoder;

namespace SyncLocalCloud.DesktopHost;

public partial class QrInviteWindow : Window
{
    public QrInviteWindow(
        string username,
        string localServerUrl,
        string? remoteHttpsUrl,
        string pairingCode,
        DateTimeOffset expiresAtUtc)
    {
        InitializeComponent();

        var cleanLocal = localServerUrl.TrimEnd('/');
        var cleanRemote = string.IsNullOrWhiteSpace(remoteHttpsUrl) ? null : remoteHttpsUrl.TrimEnd('/');

        TitleLabel.Text = $"Подключение для: {username}";
        ServerUrlLabel.Text = cleanRemote is not null
            ? $"Wi-Fi: {cleanLocal}\nИнтернет: {cleanRemote}"
            : $"Wi-Fi: {cleanLocal} (только локальная сеть)";
        ExpiryLabel.Text = $"Действителен до {expiresAtUtc.LocalDateTime:HH:mm:ss} (одноразовый)";

        var payloadJson = JsonSerializer.Serialize(new
        {
            url = cleanLocal,
            localUrl = cleanLocal,
            remoteUrl = cleanRemote,
            code = pairingCode
        });

        using var qrGenerator = new QRCodeGenerator();
        using var qrData = qrGenerator.CreateQrCode(payloadJson, QRCodeGenerator.ECCLevel.M);
        var pngQr = new PngByteQRCode(qrData);
        var pngBytes = pngQr.GetGraphic(pixelsPerModule: 10);

        using var ms = new MemoryStream(pngBytes);
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = ms;
        bitmap.EndInit();
        bitmap.Freeze();

        QrImage.Source = bitmap;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
