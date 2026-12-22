using Microsoft.Extensions.DependencyInjection;
using Miko.Browser.Native;
using Miko.Hosting;
using Miko.Native.App;
using Miko.Native.Browser;
using Miko.Native.Camera;
using Miko.Native.Clipboard;
using Miko.Native.Device;
using Miko.Native.Filesystem;
using Miko.Native.Geolocation;
using Miko.Native.Haptics;
using Miko.Native.Keyboard;
using Miko.Native.Network;
using Miko.Native.ScreenReader;
using Miko.Platform;
using Shouldly;

namespace Miko.Browser.Tests;

public class BrowserNativeRegistrationTests
{
    [Fact]
    public void Should_register_only_browser_backed_capability_implementations()
    {
        var context = MikoAppBuilder.CreateDefault().UseBrowserNative().Build();
        var services = context.Services;

        services.GetRequiredService<IAppService>().ShouldBeOfType<BrowserAppService>();
        services.GetRequiredService<IBrowserService>().ShouldBeOfType<BrowserBrowserService>();
        services.GetRequiredService<IClipboardService>().ShouldBeOfType<BrowserClipboardService>();
        services.GetRequiredService<IDeviceService>().ShouldBeOfType<BrowserDeviceService>();
        services.GetRequiredService<IGeolocationService>().ShouldBeOfType<BrowserGeolocationService>();
        services.GetRequiredService<IHapticsService>().ShouldBeOfType<BrowserHapticsService>();
        services.GetRequiredService<IKeyboardService>().ShouldBeOfType<BrowserKeyboardService>();
        services.GetRequiredService<INetworkService>().ShouldBeOfType<BrowserNetworkService>();
        services.GetRequiredService<IScreenReaderService>().ShouldBeOfType<BrowserScreenReaderService>();
        services.GetRequiredService<IHapticFeedback>().ShouldBeOfType<BrowserHapticFeedback>();

        services.GetRequiredService<Miko.Native.FilePicker.IFilePickerService>().ShouldBeOfType<BrowserFilePickerService>();
        services.GetRequiredService<Miko.Native.Motion.IMotionService>().ShouldBeOfType<BrowserMotionService>();
        services.GetRequiredService<Miko.Native.LocalNotifications.ILocalNotificationService>().ShouldBeOfType<BrowserLocalNotificationService>();
        services.GetRequiredService<ICameraService>().ShouldBeOfType<BrowserCameraService>();
        services.GetRequiredService<IFilesystemService>().ShouldBeOfType<BrowserFilesystemService>();
    }

    [Fact]
    public void Reject_paths_outside_web_storage_before_opening_files()
    {
        if (System.OperatingSystem.IsWindows()) return;
        Should.Throw<UnauthorizedAccessException>(() =>
            BrowserFilesystemService.Resolve("../outside", Miko.Native.Filesystem.Directory.Cache));
        Should.Throw<UnauthorizedAccessException>(() => BrowserFilesystemService.Resolve("file:///tmp/outside", null));
    }

    [Fact]
    public async Task Browser_service_should_reject_non_http_urls_before_calling_javascript()
    {
        var service = new BrowserBrowserService();
        await Should.ThrowAsync<ArgumentException>(() => service.OpenAsync(new OpenOptions { Url = "javascript:alert(1)" }));
        await Should.ThrowAsync<ArgumentException>(() => service.OpenAsync(new OpenOptions { Url = "/relative" }));
    }

    [Fact]
    public void Disposing_an_app_detaches_its_browser_events_without_stopping_other_apps()
    {
        using var first = MikoAppBuilder.CreateDefault().UseBrowserNative().Build();
        using var second = MikoAppBuilder.CreateDefault().UseBrowserNative().Build();
        var events = new List<string>();
        first.Services.GetRequiredService<IAppService>().OnPause += () => events.Add("first");
        first.Services.GetRequiredService<IKeyboardService>().OnKeyboardDidShow += _ => events.Add("keyboard");
        second.Services.GetRequiredService<IAppService>().OnPause += () => events.Add("second");
        BrowserNativeEvents.OnVisibilityChanged(false);
        BrowserNativeEvents.OnKeyboardInsetChanged(0, 100);
        events.ShouldBe(new[] { "first", "second", "keyboard" });
        events.Clear();
        first.Dispose();
        BrowserNativeEvents.OnVisibilityChanged(false);
        BrowserNativeEvents.OnKeyboardInsetChanged(0, 100);
        events.ShouldBe(new[] { "second" });
    }

    [Fact]
    public async Task Position_watches_report_specific_errors_and_release_only_owned_ids()
    {
        int id = 0;
        var cleared = new List<string>();
        using var service = new BrowserGeolocationService(_ => (++id).ToString(), cleared.Add);
        var errors = new List<Exception?>();
        var first = await service.WatchPositionAsync(new(), (_, e) => errors.Add(e));
        var second = await service.WatchPositionAsync(new(), (_, e) => errors.Add(e));
        BrowserNativeEvents.OnPositionChanged(first, null, "denied");
        BrowserNativeEvents.OnPositionChanged(second, null, "timeout");
        await service.ClearWatchAsync(first);
        await service.ClearWatchAsync(first);
        await service.ClearWatchAsync("another-app");
        BrowserNativeEvents.OnPositionChanged(first, null, "timeout");
        service.Dispose();
        BrowserNativeEvents.OnPositionChanged(second, null, "denied");
        errors.Count.ShouldBe(2);
        errors[0].ShouldBeOfType<UnauthorizedAccessException>();
        errors[1].ShouldBeOfType<TimeoutException>();
        cleared.ShouldBe(new[] { first, second });
    }

    [Fact]
    public void Clipboard_failures_have_portable_exception_types()
    {
        Should.Throw<UnauthorizedAccessException>(() => BrowserClipboardService.CheckAccess("denied"));
        Should.Throw<PlatformNotSupportedException>(() => BrowserClipboardService.CheckAccess("unsupported"));
        Should.Throw<OperationCanceledException>(() => BrowserClipboardService.CheckAccess("cancelled"));
        BrowserClipboardService.CheckAccess("ok");
    }
}
