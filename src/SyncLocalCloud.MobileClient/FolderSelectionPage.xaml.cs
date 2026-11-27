using SyncLocalCloud.MobileClient.Services;

namespace SyncLocalCloud.MobileClient;

public partial class FolderSelectionPage : ContentPage
{
    private readonly LocalSyncPreferencesStore _prefsStore;
    private readonly SyncApiClient _apiClient;
    private readonly FolderAutoSyncService _folderSyncService;
    private List<SyncFolderRule> _rules = [];

    public FolderSelectionPage(
        LocalSyncPreferencesStore prefsStore, 
        SyncApiClient apiClient, 
        FolderAutoSyncService folderSyncService)
    {
        InitializeComponent();
        _prefsStore = prefsStore;
        _apiClient = apiClient;
        _folderSyncService = folderSyncService;
        ComputerFolderPathLabel.Text = $"Папка на телефоне: {_prefsStore.ComputerFilesLocalDirectory}";
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _rules = await _prefsStore.GetFolderRulesAsync();
        FoldersCollectionView.ItemsSource = _rules;
    }

    private async void OnSaveFoldersClicked(object? sender, EventArgs e)
    {
        try
        {
            SaveFoldersButton.IsEnabled = false;
            SaveFoldersButton.Text = "Создание папок на ПК...";

            await _prefsStore.SaveFolderRulesAsync(_rules);

            var enabledRemoteFolders = _rules
                .Where(r => r.IsEnabled)
                .Select(r => r.RemoteSubspaceFolder)
                .ToList();

            await _apiClient.EnsureRemoteFoldersAsync(enabledRemoteFolders);
            _ = _folderSyncService.SyncEnabledFoldersAsync(status =>
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    // Если MainPage подписана или просто обновляем лог при возврате
                });
            });
            await Navigation.PopModalAsync();
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync("Ошибка", $"Не удалось создать папки на сервере: {ex.Message}", "ОК");
        }
        finally
        {
            SaveFoldersButton.IsEnabled = true;
            SaveFoldersButton.Text = "Сохранить и создать папки на ПК";
        }
    }
}
