using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Miko.Hosting;
using Miko.Native;
using Miko.Native.App;
using Miko.Native.Browser;
using Miko.Native.Clipboard;
using Miko.Native.Device;
using Miko.Native.Geolocation;
using Miko.Native.Haptics;
using Miko.Native.Keyboard;
using Miko.Native.Network;
using Miko.Native.ScreenReader;
using Miko.Platform;

namespace Miko.Browser.Native;

internal sealed class BrowserAppService : NativeServiceBase, IAppService, IDisposable
{
    private readonly MikoAppOptions _options;
    private Action<AppState>? _stateChanged;
    private Action? _pause;
    private Action? _resume;

    public BrowserAppService(IOptions<MikoAppOptions> options)
    {
        _options = options.Value;
        BrowserNativeEvents.VisibilityChanged += OnVisibility;
    }

    public Task ExitAppAsync() => UnsupportedAsync();

    public Task<AppInfo> GetInfoAsync()
    {
        var assembly = Assembly.GetEntryAssembly()?.GetName();
        var version = assembly?.Version ?? new Version(1, 0, 0);
        return Task.FromResult(new AppInfo(
            _options.Title, assembly?.Name ?? "Miko.Browser", version.Build.ToString(), version.ToString()));
    }

    public Task<AppState> GetStateAsync() => Task.FromResult(new AppState(BrowserNativeInterop.IsAppActive()));
    public Task<AppLaunchUrl?> GetLaunchUrlAsync()
        => Task.FromResult<AppLaunchUrl?>(new(BrowserNativeInterop.GetLaunchUrl()));
    public Task MinimizeAppAsync() => UnsupportedAsync();

    public Task<AppLanguageCode> GetAppLanguageAsync()
    {
        var language = BrowserNativeInterop.GetLanguage();
        return Task.FromResult(new AppLanguageCode(language.Split('-', 2)[0]));
    }

    public Task ToggleBackButtonHandlerAsync(ToggleBackButtonHandlerOptions options) => UnsupportedAsync();

    public event Action<AppState>? OnAppStateChange { add => _stateChanged += value; remove => _stateChanged -= value; }
    public event Action? OnPause { add => _pause += value; remove => _pause -= value; }
    public event Action? OnResume { add => _resume += value; remove => _resume -= value; }
    public event Action<UrlOpenEvent>? OnAppUrlOpen { add { } remove { } }
    public event Action<RestoredResultEvent>? OnAppRestoredResult { add { } remove { } }
    public event Action<BackButtonEvent>? OnBackButton { add { } remove { } }

    public void Dispose() => BrowserNativeEvents.VisibilityChanged -= OnVisibility;

    private void OnVisibility(bool visible)
    {
        _stateChanged?.Invoke(new AppState(visible));
        if (visible) _resume?.Invoke();
        else _pause?.Invoke();
    }
}

internal sealed class BrowserBrowserService : NativeServiceBase, IBrowserService
{
    public Task OpenAsync(OpenOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!Uri.TryCreate(options.Url, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https"))
            throw new ArgumentException("The browser requires an absolute HTTP(S) URL.", nameof(options));
        if (!BrowserNativeInterop.OpenBrowser(uri.AbsoluteUri, options.WindowName ?? "_blank"))
            throw new InvalidOperationException("The browser blocked the new window. Open it from a user gesture or allow pop-ups.");
        return Task.CompletedTask;
    }

    public Task CloseAsync() => BrowserNativeInterop.CloseBrowser()
        ? Task.CompletedTask
        : UnsupportedAsync();

    // A cross-origin popup's load and close notifications are not available to the opener.
    public event Action? OnBrowserFinished { add { } remove { } }
    public event Action? OnBrowserPageLoaded { add { } remove { } }
}

internal sealed class BrowserClipboardService : IClipboardService
{
    public async Task WriteAsync(ClipboardWriteOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var result = options switch
        {
            { String: { } text } => await BrowserNativeInterop.WriteClipboardText(text),
            { Image: { } image } => await BrowserNativeInterop.WriteClipboardImage(image),
            { Url: { } url } => await BrowserNativeInterop.WriteClipboardText(url),
            _ => throw new ArgumentException("ClipboardWriteOptions must set String, Image, or Url.", nameof(options))
        };
        CheckAccess(result);
    }

    internal static void CheckAccess(string result)
    {
        if (result == "unsupported") throw new PlatformNotSupportedException("Clipboard API unavailable.");
        if (result == "denied") throw new UnauthorizedAccessException("Clipboard access denied.");
        if (result == "cancelled") throw new OperationCanceledException();
    }

    public async Task<ClipboardReadResult> ReadAsync()
    {
        var json = await BrowserNativeInterop.ReadClipboard().ConfigureAwait(false);
        CheckAccess(json);
        var value = JsonSerializer.Deserialize(json, BrowserJsonContext.Default.ClipboardJson)
            ?? throw new InvalidOperationException("The browser returned an empty clipboard response.");
        return new ClipboardReadResult(value.Value, value.Type);
    }
}

internal sealed class BrowserDeviceService : NativeServiceBase, IDeviceService
{
    public Task<DeviceId> GetIdAsync() => Task.FromResult(new DeviceId(BrowserNativeInterop.GetDeviceId()));

    public Task<DeviceInfo> GetInfoAsync()
    {
        var json = BrowserNativeInterop.GetDeviceInfo();
        var value = JsonSerializer.Deserialize(json, BrowserJsonContext.Default.DeviceJson)
            ?? throw new InvalidOperationException("The browser returned empty device information.");
        return Task.FromResult(BrowserJsonContext.ToDeviceInfo(value));
    }

    public async Task<BatteryInfo> GetBatteryInfoAsync()
    {
        var json = await BrowserNativeInterop.GetBatteryInfo().ConfigureAwait(false);
        if (string.IsNullOrEmpty(json) || json == "null") throw Unsupported();
        var value = JsonSerializer.Deserialize(json, BrowserJsonContext.Default.BatteryJson)!;
        return new BatteryInfo(value.Level, value.Charging);
    }

    public Task<LanguageCode> GetLanguageCodeAsync()
        => Task.FromResult(new LanguageCode(BrowserNativeInterop.GetLanguage().Split('-', 2)[0]));
    public Task<LanguageTag> GetLanguageTagAsync()
        => Task.FromResult(new LanguageTag(BrowserNativeInterop.GetLanguage()));
}

internal sealed class BrowserNetworkService : INetworkService, IDisposable
{
    private Action<ConnectionStatus>? _changed;
    public Task<ConnectionStatus> GetStatusAsync()
    {
        var json = BrowserNativeInterop.GetNetworkStatus();
        var value = JsonSerializer.Deserialize(json, BrowserJsonContext.Default.NetworkJson)!;
        return Task.FromResult(BrowserJsonContext.ToConnectionStatus(value));
    }

    public event Action<ConnectionStatus>? OnNetworkStatusChange
    {
        add
        {
            if (value is null) return;
            if (_changed == null)
            {
                BrowserNativeInterop.SubscribeNetwork();
                BrowserNativeEvents.NetworkChanged += OnNetworkChanged;
            }
            _changed += value;
        }
        remove
        {
            if (_changed == null) return;
            _changed -= value;
            if (_changed == null) Unsubscribe();
        }
    }

    private void Unsubscribe()
    {
        BrowserNativeEvents.NetworkChanged -= OnNetworkChanged;
        BrowserNativeInterop.UnsubscribeNetwork();
    }

    public void Dispose()
    {
        if (_changed == null) return;
        _changed = null;
        Unsubscribe();
    }

    private void OnNetworkChanged(string json)
    {
        var value = JsonSerializer.Deserialize(json, BrowserJsonContext.Default.NetworkJson)!;
        _changed?.Invoke(BrowserJsonContext.ToConnectionStatus(value));
    }
}

internal sealed class BrowserScreenReaderService : NativeServiceBase, IScreenReaderService
{
    // The web platform intentionally exposes no screen-reader detection API.
    public Task<ScreenReaderState> IsEnabledAsync() => UnsupportedAsync<ScreenReaderState>();

    public Task SpeakAsync(SpeakOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return BrowserNativeInterop.Speak(options.Value, options.Language)
            ? Task.CompletedTask
            : UnsupportedAsync();
    }

    public event Action<ScreenReaderState>? OnStateChange { add { } remove { } }
}

internal sealed class BrowserHapticsService : NativeServiceBase, IHapticsService
{
    public Task ImpactAsync(ImpactOptions? options = null) => Vibrate((options?.Style ?? ImpactStyle.Medium) switch
    {
        ImpactStyle.Heavy => 40,
        ImpactStyle.Light => 10,
        _ => 20,
    });

    public Task NotificationAsync(NotificationOptions? options = null) => (options?.Type ?? NotificationType.Success) switch
    {
        NotificationType.Warning => Vibrate("30,40,30"),
        NotificationType.Error => Vibrate("50,40,50"),
        _ => Vibrate("15,30,15"),
    };

    public Task VibrateAsync(VibrateOptions? options = null) => Vibrate(Math.Max(0, options?.Duration ?? 300));
    public Task SelectionStartAsync() => Vibrate(5);
    public Task SelectionChangedAsync() => Vibrate(5);
    public Task SelectionEndAsync() => Task.CompletedTask;

    private Task Vibrate(int milliseconds) => Vibrate(milliseconds.ToString());

    private Task Vibrate(string pattern)
    {
        if (!BrowserNativeInterop.SupportsVibration()) return UnsupportedAsync();
        return BrowserNativeInterop.Vibrate(pattern)
            ? Task.CompletedTask
            : Task.FromException(new InvalidOperationException("The browser rejected the vibration request."));
    }
}

/// <summary>Component-facing haptics are deliberately silent where vibration is unavailable.</summary>
internal sealed class BrowserHapticFeedback : IHapticFeedback
{
    public void SelectionStart() => Vibrate("5");
    public void SelectionChanged() => Vibrate("5");
    public void SelectionEnd() { }
    public void Impact(HapticImpactStyle style = HapticImpactStyle.Medium) => Vibrate(style switch
    {
        HapticImpactStyle.Heavy => "40",
        HapticImpactStyle.Light => "10",
        _ => "20",
    });

    private static void Vibrate(string pattern)
    {
        if (BrowserNativeInterop.SupportsVibration()) BrowserNativeInterop.Vibrate(pattern);
    }
}

internal sealed class BrowserGeolocationService : NativeServiceBase, IGeolocationService, IDisposable
{
    private readonly Dictionary<string, Action<Position?, Exception?>> _watches = new();

    private readonly Func<string, string> _watch;
    private readonly Action<string> _clear;
    private bool _disposed;

    public BrowserGeolocationService() : this(BrowserNativeInterop.WatchPosition, BrowserNativeInterop.ClearPositionWatch) { }

    internal BrowserGeolocationService(Func<string, string> watch, Action<string> clear)
    {
        _watch = watch;
        _clear = clear;
    }

    public async Task<Position> GetCurrentPositionAsync(PositionOptions? options = null)
    {
        if (!BrowserNativeInterop.SupportsGeolocation()) throw Unsupported();
        var json = await BrowserNativeInterop.GetCurrentPosition(SerializeOptions(options)).ConfigureAwait(false);
        if (json is "denied" or "timeout" or "unavailable") throw PositionError(json);
        return ParsePosition(json);
    }

    public Task<string> WatchPositionAsync(PositionOptions options, Action<Position?, Exception?> callback)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(callback);
        ObjectDisposedException.ThrowIf(_disposed, this);
        var id = _watch(SerializeOptions(options));
        if (id == "unsupported") return UnsupportedAsync<string>();
        _watches.Add(id, callback);
        if (_watches.Count == 1) BrowserNativeEvents.PositionChanged += OnPositionChanged;
        return Task.FromResult(id);
    }

    public Task ClearWatchAsync(string watchId)
    {
        if (!_watches.Remove(watchId)) return Task.CompletedTask;
        if (_watches.Count == 0) BrowserNativeEvents.PositionChanged -= OnPositionChanged;
        _clear(watchId);
        return Task.CompletedTask;
    }

    public async Task<GeolocationPermissionStatus> CheckPermissionsAsync()
    {
        if (!BrowserNativeInterop.SupportsGeolocation()) throw Unsupported();
        var state = await BrowserNativeInterop.CheckGeolocationPermission().ConfigureAwait(false);
        var permission = BrowserJsonContext.ToPermissionState(state);
        return new GeolocationPermissionStatus(permission, permission);
    }

    public async Task<GeolocationPermissionStatus> RequestPermissionsAsync(GeolocationPermissions? permissions = null)
    {
        if (!BrowserNativeInterop.SupportsGeolocation()) throw Unsupported();
        if (permissions?.Permissions.Any(p => p is not ("location" or "coarseLocation")) == true)
            throw new ArgumentException("Expected location or coarseLocation.", nameof(permissions));
        var state = await BrowserNativeInterop.RequestGeolocationPermission().ConfigureAwait(false);
        var permission = BrowserJsonContext.ToPermissionState(state);
        return new GeolocationPermissionStatus(permission, permission);
    }

    public void Dispose()
    {
        _disposed = true;
        foreach (var id in _watches.Keys.ToArray()) _ = ClearWatchAsync(id);
    }

    private static Exception PositionError(string error) => error switch
    {
        "denied" => new UnauthorizedAccessException("Location access denied."),
        "timeout" => new TimeoutException("Location request timed out."),
        _ => new InvalidOperationException("Location unavailable.")
    };

    private void OnPositionChanged(string id, string? json, string? error)
    {
        if (!_watches.TryGetValue(id, out var callback)) return;
        if (error != null) callback(null, PositionError(error));
        else if (json != null) callback(ParsePosition(json), null);
    }

    private static string SerializeOptions(PositionOptions? options)
        => JsonSerializer.Serialize(options ?? new PositionOptions(), BrowserJsonContext.Default.PositionOptions);

    private static Position ParsePosition(string json)
    {
        var value = JsonSerializer.Deserialize(json, BrowserJsonContext.Default.PositionJson)
            ?? throw new InvalidOperationException("The browser returned an empty position.");
        return BrowserJsonContext.ToPosition(value);
    }
}

internal sealed class BrowserKeyboardService : NativeServiceBase, IKeyboardService, IDisposable
{
    private Action<KeyboardInfo>? _willShow;
    private Action<KeyboardInfo>? _didShow;
    private Action? _willHide;
    private Action? _didHide;

    public BrowserKeyboardService() => BrowserNativeEvents.KeyboardInsetChanged += OnKeyboardInsetChanged;

    public Task ShowAsync()
    {
        BrowserInterop.ShowKeyboard();
        return Task.CompletedTask;
    }

    public Task HideAsync()
    {
        BrowserInterop.HideKeyboard();
        return Task.CompletedTask;
    }

    public Task SetAccessoryBarVisibleAsync(bool isVisible) => UnsupportedAsync();
    public Task SetScrollAsync(bool isDisabled) => UnsupportedAsync();
    public Task SetStyleAsync(KeyboardStyleOptions options) => UnsupportedAsync();
    public Task SetResizeModeAsync(KeyboardResizeOptions options) => options.Mode == KeyboardResize.Native
        ? Task.CompletedTask
        : UnsupportedAsync();
    public Task<KeyboardResizeOptions> GetResizeModeAsync()
        => Task.FromResult(new KeyboardResizeOptions { Mode = KeyboardResize.Native });

    public event Action<KeyboardInfo>? OnKeyboardWillShow { add => _willShow += value; remove => _willShow -= value; }
    public event Action<KeyboardInfo>? OnKeyboardDidShow { add => _didShow += value; remove => _didShow -= value; }
    public event Action? OnKeyboardWillHide { add => _willHide += value; remove => _willHide -= value; }
    public event Action? OnKeyboardDidHide { add => _didHide += value; remove => _didHide -= value; }

    public void Dispose() => BrowserNativeEvents.KeyboardInsetChanged -= OnKeyboardInsetChanged;

    private void OnKeyboardInsetChanged(double previous, double current)
    {
        if (previous <= 0 && current > 0)
        {
            var info = new KeyboardInfo(current);
            _willShow?.Invoke(info);
            _didShow?.Invoke(info);
        }
        else if (previous > 0 && current <= 0)
        {
            _willHide?.Invoke();
            _didHide?.Invoke();
        }
    }
}
