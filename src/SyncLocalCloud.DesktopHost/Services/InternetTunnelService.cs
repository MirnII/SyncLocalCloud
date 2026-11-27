using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace SyncLocalCloud.DesktopHost.Services;

public sealed partial class InternetTunnelService : IDisposable
{
    private static readonly Uri CloudflaredWindowsReleaseUri =
        new("https://github.com");

    private readonly string _executablePath;
    private Process? _tunnelProcess;
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);

    public string? PublicHttpsUrl { get; private set; }
    public bool IsRunning => _tunnelProcess is { HasExited: false };

    public event Action<string>? StatusChanged;
    public event Action<string?>? PublicUrlChanged;

    public InternetTunnelService()
    {
        var toolsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SyncLocalCloud",
            "Tools");
        Directory.CreateDirectory(toolsDir);
        _executablePath = Path.Combine(toolsDir, "cloudflared.exe");
    }

    public async Task StartAsync(int localPort = 5080, CancellationToken ct = default)
    {
        await _lifecycleLock.WaitAsync(ct);
        try
        {
            if (IsRunning && !string.IsNullOrEmpty(PublicHttpsUrl))
                return;

            await StopInternalAsync();

            if (!File.Exists(_executablePath))
            {
                StatusChanged?.Invoke("Скачивание агента туннеля (первый запуск)...");
                await DownloadAgentAsync(ct);
            }

            StatusChanged?.Invoke("Подключение защищённого HTTPS-туннеля...");

            var psi = new ProcessStartInfo
            {
                FileName = _executablePath,
                Arguments = $"tunnel --url http://127.0.0.1:{localPort} --no-autoupdate",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
            var urlReadyTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

            void HandleLine(string? line)
            {
                if (string.IsNullOrWhiteSpace(line))
                    return;

                var match = TryCloudflareUrlRegex().Match(line);
                if (match.Success)
                {
                    var url = match.Value.TrimEnd('/');
                    PublicHttpsUrl = url;
                    PublicUrlChanged?.Invoke(url);
                    StatusChanged?.Invoke($"Доступ из интернета активен: {url}");
                    urlReadyTcs.TrySetResult(url);
                }
            }

            process.OutputDataReceived += (_, e) => HandleLine(e.Data);
            process.ErrorDataReceived += (_, e) => HandleLine(e.Data);
            process.Exited += (_, _) =>
            {
                PublicHttpsUrl = null;
                PublicUrlChanged?.Invoke(null);
                StatusChanged?.Invoke("Доступ из интернета отключён");
                urlReadyTcs.TrySetException(new InvalidOperationException("Процесс туннеля завершился неожиданно."));
            };

            if (!process.Start())
                throw new InvalidOperationException("Не удалось запустить процесс туннеля.");

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            _tunnelProcess = process;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(25));
            using var reg = timeoutCts.Token.Register(() =>
                urlReadyTcs.TrySetException(new TimeoutException("Таймаут получения внешнего HTTPS-адреса (25 сек).")));

            await urlReadyTcs.Task;
        }
        catch
        {
            await StopInternalAsync();
            throw;
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async Task StopAsync()
    {
        await _lifecycleLock.WaitAsync();
        try
        {
            await StopInternalAsync();
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    private async Task StopInternalAsync()
    {
        if (_tunnelProcess is not null)
        {
            try
            {
                if (!_tunnelProcess.HasExited)
                {
                    _tunnelProcess.Kill(entireProcessTree: true);
                    await _tunnelProcess.WaitForExitAsync();
                }
            }
            catch
            {
                // Игнорируем ошибки при завершении уже закрытого процесса
            }
            finally
            {
                _tunnelProcess.Dispose();
                _tunnelProcess = null;
            }
        }

        PublicHttpsUrl = null;
        PublicUrlChanged?.Invoke(null);
        StatusChanged?.Invoke("Доступ из интернета отключён");
    }

    private async Task DownloadAgentAsync(CancellationToken ct)
    {
        var tempFile = $"{_executablePath}.download";
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SyncLocalCloud/1.0");

        using var response = await http.GetAsync(CloudflaredWindowsReleaseUri, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();

        await using (var remoteStream = await response.Content.ReadAsStreamAsync(ct))
        await using (var localStream = new FileStream(tempFile, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            await remoteStream.CopyToAsync(localStream, ct);
        }

        var fileInfo = new FileInfo(tempFile);
        if (!fileInfo.Exists || fileInfo.Length < 10 * 1024 * 1024)
        {
            File.Delete(tempFile);
            throw new InvalidOperationException("Скачанный файл агента повреждён (размер меньше 10 МБ). Проверьте доступ к GitHub.");
        }

        File.Move(tempFile, _executablePath, overwrite: true);

        // Снимаем метку загрузки из интернета (Zone.Identifier), если она есть
        try { File.Delete($"{_executablePath}:Zone.Identifier"); } catch { }
    }

    [GeneratedRegex(@"https://[a-z0-9-]+\.trycloudflare\.com", RegexOptions.IgnoreCase)]
    private static partial Regex TryCloudflareUrlRegex();

    public void Dispose()
    {
        StopInternalAsync().GetAwaiter().GetResult();
        _lifecycleLock.Dispose();
    }
}
