using Miko.Native;
using Miko.Native.StatusBar;
using OpenHarmony;

namespace Miko.HarmonyOS.Native;

internal sealed class HarmonyStatusBarService : NativeServiceBase, IStatusBarService
{
    public Task SetStyleAsync(StatusBarStyleOptions options) =>
        PlatformServices.SetStatusBarColorAsync(options.Style == StatusBarStyle.Light ? "#FFFFFF" : "#000000", true);
    public Task SetBackgroundColorAsync(BackgroundColorOptions options) => PlatformServices.SetStatusBarColorAsync(options.Color, false);
    public Task ShowAsync(AnimationOptions? options = null) => PlatformServices.SetStatusBarVisibleAsync(true);
    public Task HideAsync(AnimationOptions? options = null) => PlatformServices.SetStatusBarVisibleAsync(false);
    public Task<StatusBarInfo> GetInfoAsync() => UnsupportedAsync<StatusBarInfo>();
    public Task SetOverlaysWebViewAsync(SetOverlaysWebViewOptions options) => UnsupportedAsync();
    public event Action<StatusBarInfo>? OnVisibilityChanged { add { } remove { } }
    public event Action<StatusBarInfo>? OnOverlayChanged { add { } remove { } }
}
