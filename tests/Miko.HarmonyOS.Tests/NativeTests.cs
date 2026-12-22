using Microsoft.Extensions.DependencyInjection;
using Miko.HarmonyOS.Native;
using Miko.Hosting;
using Miko.Native;
using Miko.Native.App;
using Miko.Native.FilePicker;
using Miko.Native.Filesystem;
using Shouldly;

namespace Miko.HarmonyOS.Tests;

public class NativeTests
{
    [Fact]
    public async Task Location_watches_stop_before_inflight_fixes_arrive()
    {
        var pending = new TaskCompletionSource<OpenHarmony.LocationFix>();
        using var service = new HarmonyGeolocationService((_, _) => pending.Task);
        var calls = 0;
        var id = await service.WatchPositionAsync(new(), (_, _) => calls++);
        await service.ClearWatchAsync(id);
        await service.ClearWatchAsync(id);
        await service.WatchPositionAsync(new(), (_, _) => calls++);
        service.Dispose();
        pending.SetResult(new(123, 1, 2, 3));
        calls.ShouldBe(0);
        await Should.ThrowAsync<ObjectDisposedException>(() => service.WatchPositionAsync(new(), (_, _) => { }));
    }

    [Fact]
    public async Task Location_permission_requests_never_expand_a_coarse_only_request()
    {
        using var service = new HarmonyGeolocationService();
        await Should.ThrowAsync<ArgumentException>(() => service.RequestPermissionsAsync(new() { Permissions = ["unknown"] }));
        await Should.ThrowAsync<PlatformNotSupportedException>(() =>
            service.RequestPermissionsAsync(new() { Permissions = ["coarseLocation"] }));
    }

    [Fact]
    public void Shared_storage_requires_a_user_selection()
    {
        Should.Throw<PlatformNotSupportedException>(() =>
            HarmonyFilesystemService.Resolve("image.png", Miko.Native.Filesystem.Directory.ExternalStorage));
        Should.Throw<UnauthorizedAccessException>(() =>
            HarmonyFilesystemService.Resolve("../escape", Miko.Native.Filesystem.Directory.Cache));
    }

    [Fact]
    public void Lifecycle_ignores_duplicate_signals_and_registration_survives_defaults()
    {
        using var app = MikoAppBuilder.CreateDefault().AddMikoNative().UseHarmonyNative().AddMikoNative().Build();
        var service = app.Services.GetRequiredService<IAppService>().ShouldBeOfType<HarmonyAppService>();
        var changes = new List<bool>();
        service.OnAppStateChange += state => changes.Add(state.IsActive);
        service.SetActive(false);
        service.SetActive(false);
        service.SetActive(true);
        changes.ShouldBe(new[] { false, true });
        app.Services.GetRequiredService<IFilesystemService>().ShouldBeOfType<HarmonyFilesystemService>();
        app.Services.GetRequiredService<IFilePickerService>().ShouldBeOfType<HarmonyFilePickerService>();
    }
}
