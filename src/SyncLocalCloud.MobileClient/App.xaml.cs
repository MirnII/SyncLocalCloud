using Microsoft.Extensions.DependencyInjection;
#if ANDROID
using SyncLocalCloud.MobileClient.Platforms.Android;
#endif
namespace SyncLocalCloud.MobileClient;

public partial class App : Application
{
	public App()
	{
		InitializeComponent();
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		return new Window(new AppShell());
	}
    protected override void OnResume()
    {
        base.OnResume();
#if ANDROID
        if (OperatingSystem.IsAndroidVersionAtLeast(30) && Android.OS.Environment.IsExternalStorageManager)
        {
           AndroidSyncForegroundService.StartSyncInBackground();
        }
#endif
    }

}