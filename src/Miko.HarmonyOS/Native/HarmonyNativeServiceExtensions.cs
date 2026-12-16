using Miko.Hosting;
using Miko.Native;
using Miko.Native.App;
using Miko.Native.Browser;
using Miko.Native.Camera;
using Miko.Native.Clipboard;
using Miko.Native.Device;
using Miko.Native.FilePicker;
using Miko.Native.Filesystem;
using Miko.Native.Geolocation;
using Miko.Native.Haptics;
using Miko.Native.Keyboard;
using Miko.Native.LocalNotifications;
using Miko.Native.Motion;
using Miko.Native.Network;
using Miko.Native.ScreenReader;
using Miko.Native.StatusBar;
using Miko.Native.Toast;

namespace Miko.HarmonyOS.Native;

public static class HarmonyNativeServiceExtensions
{
    public static MikoAppBuilder UseHarmonyNative(this MikoAppBuilder builder)
    {
        var services = builder.Services;
        services.AddMikoNative();
        services.ReplaceNative<IAppService, HarmonyAppService>();
        services.ReplaceNative<IFilesystemService, HarmonyFilesystemService>();
        services.ReplaceNative<IBrowserService, HarmonyBrowserService>();
        services.ReplaceNative<ICameraService, HarmonyCameraService>();
        services.ReplaceNative<IClipboardService, HarmonyClipboardService>();
        services.ReplaceNative<IDeviceService, HarmonyDeviceService>();
        services.ReplaceNative<IFilePickerService, HarmonyFilePickerService>();
        services.ReplaceNative<IGeolocationService, HarmonyGeolocationService>();
        services.ReplaceNative<IHapticsService, HarmonyHapticsService>();
        services.ReplaceNative<IKeyboardService, HarmonyKeyboardService>();
        services.ReplaceNative<ILocalNotificationService, HarmonyLocalNotificationService>();
        services.ReplaceNative<IMotionService, HarmonyMotionService>();
        services.ReplaceNative<INetworkService, HarmonyNetworkService>();
        services.ReplaceNative<IScreenReaderService, HarmonyScreenReaderService>();
        services.ReplaceNative<IStatusBarService, HarmonyStatusBarService>();
        services.ReplaceNative<IToastService, HarmonyToastService>();
        return builder;
    }
}
