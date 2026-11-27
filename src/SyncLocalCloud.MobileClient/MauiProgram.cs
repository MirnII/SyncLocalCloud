using Microsoft.Extensions.Logging;
using SyncLocalCloud.MobileClient.Services;
using ZXing.Net.Maui.Controls;
namespace SyncLocalCloud.MobileClient;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
		var builder = MauiApp.CreateBuilder();
		builder
			.UseMauiApp<App>()
            .UseBarcodeReader()
            .ConfigureFonts(fonts =>
			{
				fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
				fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
			});

#if DEBUG
		builder.Logging.AddDebug();
#endif
        builder.Services.AddSingleton<SecureAuthStore>();
        builder.Services.AddSingleton<LocalSyncPreferencesStore>();
        builder.Services.AddSingleton<SyncApiClient>();
        builder.Services.AddSingleton<RealtimeSyncListener>();
        builder.Services.AddSingleton<FolderAutoSyncService>();
        builder.Services.AddTransient<MainPage>();
        builder.Services.AddTransient<QrScannerPage>();
        builder.Services.AddTransient<FolderSelectionPage>();
        return builder.Build();
	}
}
