using Microsoft.Extensions.Options;
using Miko.Hosting;
using Miko.Native;
using Miko.Native.App;
using OpenHarmony;

namespace Miko.HarmonyOS.Native;

internal sealed class HarmonyAppService(IOptions<MikoAppOptions> options) : NativeServiceBase, IAppService
{
    private bool _active = true;
    internal void SetActive(bool active)
    {
        if (_active == active) return;
        _active = active;
        OnAppStateChange?.Invoke(new(active));
        if (active) OnResume?.Invoke();
        else OnPause?.Invoke();
    }

    public async Task<AppInfo> GetInfoAsync()
    {
        var info = await PlatformServices.GetBundleAsync();
        return new(options.Value.Title, info.Name, info.Build, info.Version);
    }
    public async Task<AppLanguageCode> GetAppLanguageAsync() => new((await PlatformServices.GetLanguageAsync()).Split('-')[0]);
    public Task<AppState> GetStateAsync() => Task.FromResult(new AppState(_active));
    public Task<AppLaunchUrl?> GetLaunchUrlAsync() => UnsupportedAsync<AppLaunchUrl?>();
    public Task ExitAppAsync() => UnsupportedAsync();
    public Task MinimizeAppAsync() => UnsupportedAsync();
    public Task ToggleBackButtonHandlerAsync(ToggleBackButtonHandlerOptions options) => UnsupportedAsync();
    public event Action<AppState>? OnAppStateChange;
    public event Action? OnPause;
    public event Action? OnResume;
    public event Action<UrlOpenEvent>? OnAppUrlOpen { add { } remove { } }
    public event Action<RestoredResultEvent>? OnAppRestoredResult { add { } remove { } }
    public event Action<BackButtonEvent>? OnBackButton { add { } remove { } }
}
