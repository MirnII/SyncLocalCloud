using System.Collections.ObjectModel;
using SyncLocalCloud.MobileClient.Services;
#if ANDROID
using SyncLocalCloud.MobileClient.Platforms.Android;
#endif

namespace SyncLocalCloud.MobileClient;

public partial class MainPage : ContentPage
{
    private readonly SecureAuthStore _authStore;
    private readonly LocalSyncPreferencesStore _prefsStore;
    private readonly SyncApiClient _apiClient;
    private readonly RealtimeSyncListener _realtimeListener;
    private readonly FolderAutoSyncService _folderSyncService;
    private readonly IServiceProvider _serviceProvider;

    private bool _autoQrPromptShown;
    private string _currentCloudPath = string.Empty;
    private readonly ObservableCollection<ExplorerItemViewModel> _explorerItems = [];

    public MainPage(
        SecureAuthStore authStore,
        LocalSyncPreferencesStore prefsStore,
        SyncApiClient apiClient,
        RealtimeSyncListener realtimeListener,
        FolderAutoSyncService folderSyncService,
        IServiceProvider serviceProvider)
    {
        InitializeComponent();
        _authStore = authStore;
        _prefsStore = prefsStore;
        _apiClient = apiClient;
        _realtimeListener = realtimeListener;
        _folderSyncService = folderSyncService;
        _serviceProvider = serviceProvider;

        CloudItemsCollectionView.ItemsSource = _explorerItems;

        SyncStatusBus.ProgressChanged += snapshot =>
        {
            MainThread.BeginInvokeOnMainThread(() => ApplySyncSnapshot(snapshot));
        };

        _realtimeListener.OnConnectionStateChanged += state =>
        {
            MainThread.BeginInvokeOnMainThread(() => ConnectionStatusLabel.Text = $"Статус: {state}");
        };

        _realtimeListener.OnRemoteChangesDetected += async _ =>
        {
            await MainThread.InvokeOnMainThreadAsync(() => LoadFolderAsync(_currentCloudPath));
        };
    }

    private void ApplySyncSnapshot(SyncProgressSnapshot snapshot)
    {
        SyncCounterLabel.Text = $"Синхронизировано файлов: {snapshot.SyncedCount} / {snapshot.TotalCount}";
        SyncProgressBar.Progress = snapshot.TotalCount > 0
            ? (double)snapshot.SyncedCount / snapshot.TotalCount
            : 0;
        SubStatusLabel.Text = snapshot.StatusText;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        ApplySyncSnapshot(SyncStatusBus.Latest);

        var existingSession = await _authStore.GetSessionAsync();
        if (existingSession is not null)
        {
            ServerUrlEntry.Text = existingSession.ServerBaseUrl;
            await ActivateAuthenticatedStateAsync(existingSession);

            var state = await _prefsStore.GetStateAsync();
            if (!state.IsInitialFolderSetupDone)
            {
                var folderPage = _serviceProvider.GetRequiredService<FolderSelectionPage>();
                await Navigation.PushModalAsync(folderPage);
            }
            else
            {
                TriggerFolderSync();
            }
        }
        else if (!_autoQrPromptShown)
        {
            _autoQrPromptShown = true;
            var scannerPage = _serviceProvider.GetRequiredService<QrScannerPage>();
            await Navigation.PushModalAsync(scannerPage);
        }
    }

    private void TriggerFolderSync()
    {
#if ANDROID
        AndroidSyncForegroundService.StartSyncInBackground();
#else
        _ = _folderSyncService.SyncEnabledFoldersAsync();
#endif
    }

    private async Task ActivateAuthenticatedStateAsync(StoredSession session)
    {
        LoginCard.IsVisible = false;
        ExplorerCard.IsVisible = true;
        LogoutButton.IsVisible = true;

        try
        {
            if (!_realtimeListener.IsConnected)
            {
                await _realtimeListener.StartAsync();
            }
        }
        catch (Exception ex)
        {
            SubStatusLabel.Text = $"Предупреждение SignalR: {ex.Message}";
        }

        await LoadFolderAsync(_currentCloudPath);
    }

    private async Task LoadFolderAsync(string relativePath)
    {
        try
        {
            var response = await _apiClient.BrowseSubspaceAsync(relativePath);
            _currentCloudPath = response.CurrentPath;

            BackFolderButton.IsEnabled = !string.IsNullOrEmpty(_currentCloudPath);
            CurrentPathLabel.Text = string.IsNullOrEmpty(_currentCloudPath)
                ? "📁 Облако (Корень)"
                : $"📁 {_currentCloudPath}";

            _explorerItems.Clear();
            foreach (var item in response.Items)
            {
                var icon = item.IsDirectory ? "📁" : GetFileIcon(item.Name);
                var subtitle = item.IsDirectory
                    ? "Папка"
                    : $"{FormatBytes(item.SizeBytes)} • {item.LastModifiedUtc.LocalDateTime:dd.MM.yyyy HH:mm}";
                var hint = item.IsDirectory ? "›" : "⬇";

                _explorerItems.Add(new ExplorerItemViewModel(
                    item.Name,
                    item.RelativePath,
                    item.IsDirectory,
                    icon,
                    subtitle,
                    hint));
            }
        }
        catch (Exception ex)
        {
            SubStatusLabel.Text = $"Ошибка загрузки папки: {ex.Message}";
        }
        finally
        {
            ExplorerRefreshView.IsRefreshing = false;
        }
    }

    private async void OnCloudItemSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.FirstOrDefault() is not ExplorerItemViewModel selected)
            return;

        CloudItemsCollectionView.SelectedItem = null;

        if (selected.IsDirectory)
        {
            await LoadFolderAsync(selected.RelativePath);
            return;
        }

        try
        {
            SubStatusLabel.Text = $"Скачивание: {selected.Name}...";
            var safeSubPath = selected.RelativePath.Replace('/', Path.DirectorySeparatorChar);
            var localCachePath = Path.Combine(FileSystem.CacheDirectory, "CloudPreview", safeSubPath);

            await _apiClient.DownloadFileAsync(selected.RelativePath, localCachePath);
            SubStatusLabel.Text = $"Открытие: {selected.Name}";

            await Launcher.Default.OpenAsync(new OpenFileRequest
            {
                File = new ReadOnlyFile(localCachePath)
            });
        }
        catch (Exception ex)
        {
            SubStatusLabel.Text = $"Ошибка открытия файла: {ex.Message}";
        }
    }

    private async void OnNavigateUpClicked(object? sender, EventArgs e)
    {
        if (string.IsNullOrEmpty(_currentCloudPath))
            return;

        var lastSlash = _currentCloudPath.LastIndexOf('/');
        var parentPath = lastSlash > 0 ? _currentCloudPath[..lastSlash] : string.Empty;
        await LoadFolderAsync(parentPath);
    }

    private async void OnExplorerRefreshing(object? sender, EventArgs e)
    {
        await LoadFolderAsync(_currentCloudPath);
    }

    private async void OnOpenQrScannerClicked(object? sender, EventArgs e)
    {
        var scannerPage = _serviceProvider.GetRequiredService<QrScannerPage>();
        await Navigation.PushModalAsync(scannerPage);
    }

    private async void OnConfigureFoldersClicked(object? sender, EventArgs e)
    {
        var folderPage = _serviceProvider.GetRequiredService<FolderSelectionPage>();
        await Navigation.PushModalAsync(folderPage);
    }

    private async void OnLoginClicked(object? sender, EventArgs e)
    {
        try
        {
            var url = ServerUrlEntry.Text?.Trim() ?? string.Empty;
            var username = UsernameEntry.Text?.Trim() ?? string.Empty;
            var password = PasswordEntry.Text ?? string.Empty;

            if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            {
                await DisplayAlertAsync("Ошибка", "Заполните адрес сервера, логин и пароль.", "ОК");
                return;
            }

            ConnectionStatusLabel.Text = "Статус: Подключение к серверу...";
            var session = await _apiClient.LoginAsync(url, username, password);
            await ActivateAuthenticatedStateAsync(session);

            var state = await _prefsStore.GetStateAsync();
            if (!state.IsInitialFolderSetupDone)
            {
                var folderPage = _serviceProvider.GetRequiredService<FolderSelectionPage>();
                await Navigation.PushModalAsync(folderPage);
            }
            else
            {
                TriggerFolderSync();
            }
        }
        catch (Exception ex)
        {
            ConnectionStatusLabel.Text = "Статус: Ошибка подключения";
            await DisplayAlertAsync("Ошибка входа", ex.Message, "ОК");
        }
    }

    private async void OnLogoutClicked(object? sender, EventArgs e)
    {
        await _realtimeListener.StopAsync();
        _authStore.ClearSession();
        _explorerItems.Clear();
        _currentCloudPath = string.Empty;

        ExplorerCard.IsVisible = false;
        LogoutButton.IsVisible = false;
        LoginCard.IsVisible = true;
        ConnectionStatusLabel.Text = "Статус: Отключено";
    }

    private static string GetFileIcon(string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext switch
        {
            ".jpg" or ".jpeg" or ".png" or ".webp" or ".gif" => "🖼️",
            ".mp4" or ".mov" or ".avi" or ".mkv" => "🎬",
            ".mp3" or ".wav" or ".flac" or ".ogg" => "🎵",
            ".pdf" or ".doc" or ".docx" or ".txt" => "📄",
            _ => "📦"
        };
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["Б", "КБ", "МБ", "ГБ"];
        double val = bytes;
        int i = 0;
        while (val >= 1024 && i < units.Length - 1)
        {
            val /= 1024;
            i++;
        }
        return $"{val:0.#} {units[i]}";
    }
    private sealed record ExplorerItemViewModel(
    string Name,
    string RelativePath,
    bool IsDirectory,
    string Icon,
    string Subtitle,
    string ActionHint);
}