# Native Capabilities

`Miko.Native` defines cross-platform interfaces for device capabilities — camera, clipboard,
filesystem, geolocation, notifications, and more. Your app depends only on the interfaces;
each platform host supplies the implementation.

The interfaces follow the [Ionic Capacitor v8](https://ionicframework.com/docs/v8/native) API
surface, mapped to C#: `Promise<T>` becomes `Task<T>`, `number` becomes `double`, `any` becomes
`object?`, `Date` becomes `DateTimeOffset`, and JavaScript listeners become C# `event`s.

The 1.0 API keeps all 18 service interfaces asynchronous. Use `await` even when a
particular host returns an already completed task. Blocking on `.Result` or `.Wait()`
can prevent the browser from delivering a Promise or a system dialog from completing.
The [service directory](#capability-support) lists platform support for each interface.
A stable signature does not guarantee that every device implements every operation.

## Setup

Register the interfaces once in your shared app assembly:

```csharp
using Miko.Hosting;
using Miko.Native;

var builder = MikoAppBuilder.CreateDefault();
builder.AddMikoNative();
```

Install the matching implementation in each platform project. Import the namespace
in the comment for that host. These examples use the `App.CreateContext` configuration
callback from the multiplatform template.

```csharp
// Desktop head (Miko.Windowing.Native)
App.CreateContext(b => b.UseDesktopNative()).RunDesktop();

// Simulator head (Miko.Simulator.Native)
App.CreateContext(b => b.UseSimulatorNative()).RunSimulator();

// Browser head (Miko.Browser.Native)
App.CreateContext(b => b.UseBrowserNative()).RunBrowser();

// HarmonyOS entry (Miko.HarmonyOS.Native)
MikoHarmonyApp.Initialize(() => App.CreateContext(b => b.UseHarmonyNative()));

// Android Activity (Miko.Android.Native)
MikoAndroidApp.CreateView(this, () => App.CreateContext(b => b.UseAndroidNative()));

// iOS AppDelegate (Miko.iOS.Native)
new MikoViewController(App.CreateContext(b => b.UseIosNative()));
```

Order does not matter. `AddMikoNative()` registers defaults with `TryAdd` and the platform
packages override with `Replace`, so the real implementation always wins whether you call it
before or after.

## Pick and read a file

Run IonicDemo on any host and open **Native capabilities** (route `/native`). The first two
buttons demonstrate single selection and filtered multi-selection. The same page exercises
all 18 interfaces, including a temporary file round trip and a motion subscription with cleanup.
See `examples/Ionic/IonicDemo/Pages/NativePage.razor` in the repository.

```razor
@using Miko.Native.FilePicker

<button @onclick="ChooseAsync">Choose text files</button>
<p>@_result</p>

@code {
    [Inject] public IFilePickerService Picker { get; set; } = default!;
    private string _result = "";

    private async Task ChooseAsync()
    {
        try
        {
            var files = await Picker.PickAsync(new FilePickerOptions
            {
                AllowMultiple = true,
                Extensions = [".txt", ".md"]
            });
            foreach (var file in files)
            {
                await using var stream = await file.OpenReadAsync();
                var buffer = new byte[256];
                var count = await stream.ReadAsync(buffer);
                _result = $"{file.Name} · read {count} bytes";
            }
        }
        catch (OperationCanceledException) { _result = "Cancelled"; }
        catch (InvalidDataException) { _result = "Choose a text file."; }
        catch (PlatformNotSupportedException) { _result = "No picker here."; }
    }
}
```

`await Picker.PickAsync()` selects one file of any type. The result is a list even for a
single selection. Filters accept simple extensions with or without a leading dot. Native
filters can be advisory, so a mismatched selection also fails validation on return.
Validate the actual contents before processing them. Treat `Name` as display text, `Size`
as optional and `LocalPath` as temporary. Open a new stream for each read. Browser streams
require asynchronous reads and do not seek. Android uses the content resolver, iOS imports
a copy and HarmonyOS imports into app cache. Copy data you want to keep into your own storage
before the application loses access. Cancellation throws `OperationCanceledException`.

## Using a capability

Inject the interface into any component:

```razor
@using Miko.Native.Camera

<button @onclick="TakePhotoAsync">Take a photo</button>
<p>@_imagePath</p>

@code {
    [Inject] public ICameraService CameraService { get; set; } = default!;

    private string? _imagePath;

    private async Task TakePhotoAsync()
    {
        var result = await CameraService.TakePhotoAsync(new TakePhotoOptions
        {
            Quality = 90,
            EncodingType = EncodingType.Jpeg,
        });

        _imagePath = result.WebPath ?? result.Uri;
        if (_imagePath == null && result.Thumbnail.Length > 0)
            _imagePath = "data:image/jpeg;base64," + result.Thumbnail;
    }
}
```

## When a capability is unavailable

After `AddMikoNative()`, every service resolves through dependency injection.
An unsupported method throws `PlatformNotSupportedException`. An unsupported event
can accept a subscription without sending any callbacks.

```csharp
try
{
    var photo = await CameraService.TakePhotoAsync(new TakePhotoOptions());
}
catch (PlatformNotSupportedException)
{
    // Offer file selection if capture is unavailable.
}
```

Permission queries and requests return a status. Check it before using a protected
operation. An operation can still lose access after the check. Handle
`UnauthorizedAccessException` for known permission failures, `OperationCanceledException`
when the user dismisses a picker, and `TimeoutException` for a location deadline.
Other failures, such as I/O errors or unexpected platform errors, can propagate to the
caller. Keep the call and the `await` inside the same `try` block.

Dispose the app context created by `Build()` at the end of its lifetime. This releases its
service provider, including active watches and browser media URLs. Components should
still unsubscribe when they leave the page. A host that creates the context through an
external container owns that container's lifetime.

## Capability support

Select an interface for its methods, options, events and a C# example. The examples use
the service instance injected into your component. They assume the standard .NET implicit
usings. For permission checks, `Miko.Native.PermissionState` has four values. `Prompt`
means you can ask, `PromptWithRationale` means explain why before asking again,
`Granted` allows access and `Denied` may require a change in system settings.

| Interface | Android | iOS | Desktop | Browser | HarmonyOS¹ | Simulator |
| --- | :-: | :-: | :-: | :-: | :-: | :-: |
| [`IAppService`](./app.md) | ◐ | ◐ | ◐ | ◐ | ◐ | ◐ |
| [`IBrowserService`](./browser.md) | ◐ | ● | ◐ | ◐ | ◐ | ◐ |
| [`ICameraService`](./camera.md) | ◐ | ◐ | ◐ | ◐ | ◐ | ◑ |
| [`IClipboardService`](./clipboard.md) | ◐ | ◐ | ◐ | ◐ | ◐ | ◐ |
| [`IDeviceService`](./device.md) | ● | ● | ◐ | ◐ | ◐ | ◑ |
| [`IFilePickerService`](./file-picker.md) | ● | ● | ● | ● | ● | ● |
| [`IFilesystemService`](./filesystem.md) | ● | ● | ● | ◐ | ◐ | ● |
| [`IGeolocationService`](./geolocation.md) | ● | ● | — | ● | ◐ | ◑ |
| [`IHapticsService`](./haptics.md) | ● | ● | — | ◐ | ◐ | ◑ |
| [`IKeyboardService`](./keyboard.md) | ◐ | ◐ | ◐ | ◐ | ◐ | ◐ |
| [`ILocalNotificationService`](./local-notification.md) | ◐ | ◐ | — | ◐ | ◐ | ◑ |
| [`IMotionService`](./motion.md) | ● | ● | — | ◐ | ◐ | — |
| [`INetworkService`](./network.md) | ● | ● | ● | ● | ◐ | ● |
| [`IPushNotificationService`](./push-notification.md) | ◐ | ◐ | — | — | — | ◑ |
| [`IScreenReaderService`](./screen-reader.md) | ◐ | ● | ◐ | ◐ | ◐ | ◑ |
| [`ISplashScreenService`](./splash-screen.md) | — | — | — | — | — | ◑ |
| [`IStatusBarService`](./status-bar.md) | ◐ | ◐ | — | — | ◐ | ◑ |
| [`IToastService`](./toast.md) | ● | ● | — | — | ◐ | ◑ |

● supported · ◐ partial · ◑ simulated · — unavailable. Individual operations still depend
on device hardware, permissions, app configuration and optional desktop tools.

- **Desktop** uses the Windows common dialog, macOS `osascript` or Linux `zenity` with
  a graphical session. Gallery selection uses that dialog. Capture requires a separate
  camera backend. Text clipboard uses Win32, `pbcopy`/`pbpaste`, `wl-clipboard` on Wayland
  or `xclip` on X11. Speech uses the default voice via Windows PowerShell/System.Speech,
  macOS `say` or Linux `spd-say`. Screen-reader detection is Windows-only.
- **Browser** opens an HTML file input directly from a user gesture. Its capture attribute
  is a hint, so desktop browsers can offer a file dialog. Media results are session blob
  URLs. Camera permission uses getUserMedia separately. Private filesystem operations use
  the WebAssembly in-memory volume under `/miko` and disappear on reload. Motion requires
  device events and may require permission from the host page. Clipboard, geolocation,
  notification permission, popups and vibration depend on browser policy. Use HTTPS or
  localhost. See [Browser Apps](../guide/publishing-browser.md).
- **HarmonyOS¹** requires the matching OpenHarmony.Framework, native libraries and Stage
  shell with PlatformServices and DocumentViewPicker. See `src/Miko.HarmonyOS/README.md`
  for local packaging. The picker uses DocumentViewPicker (up to 100 files), gallery and
  capture use system pickers. The app can open external HTTP(S) links, use text pasteboard,
  check the screen reader, announce text, show toast, vibrate, show/hide the attached IME,
  update the status bar and read device, network and location data. Network and location
  watches poll while subscribed. Motion reports accelerometer samples including gravity
  and orientation when hardware is available. Set the app project property
  `OpenHarmonyLocationReason` to a user-facing reason to declare foreground location.
  Pasteboard writes work without read access. The system can reject installation if
  the signing profile lacks READ_PASTEBOARD. Only set `OpenHarmonyPasteboardReason`
  in apps provisioned for this permission. The sample leaves it unset and handles denial.
- Browser and HarmonyOS local notifications support immediate delivery only. Request
  permission first and omit `Schedule`. Background scheduling, push provider registration,
  splash control, photo editing and native video playback via ICameraService are unavailable
  on these heads. Use the video component for playback. Capture and gallery results do not
  apply requested image transformations or provide complete EXIF metadata.

## Simulator behaviour

The simulator answers supported mobile-only capabilities with recognisable sample data and logs every call,
so you can exercise the whole chain — tap button, call camera, render result — on the desktop
instead of deferring it to a device. Sample URIs are prefixed `miko-simulator://` and
`IDeviceService` reports `IsVirtual = true`, so simulated values can never be mistaken for real
device data. `IDeviceService` tracks the device you pick in the simulator panel, which makes it
useful for checking platform-dependent UI.

Capabilities that already work on a desktop — filesystem, clipboard, network, browser — use the
real desktop implementations rather than simulated ones.

## Platform configuration

Permissions, manifests, and notification setup remain the app's responsibility; the interfaces
expose only permission state and business parameters.

- **Android** — declare permissions needed by your app in `AndroidManifest.xml`.
  IonicDemo delegates capture to the system camera without declaring `CAMERA`. If your app
  declares `CAMERA` for direct access, request it before capture. Location and notifications
  may require `ACCESS_COARSE_LOCATION`, `ACCESS_FINE_LOCATION` or `POST_NOTIFICATIONS`.
  Apps using the file picker or camera must forward
  activity results. Runtime camera, location and notification requests also need the permission callback.

  ```csharp
  protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
  {
      if (MikoAndroidApp.HandleActivityResult(_view, requestCode, resultCode, data)) return;
      base.OnActivityResult(requestCode, resultCode, data);
  }
  ```

  ```csharp
  public override void OnRequestPermissionsResult(int requestCode, string[] permissions,
      global::Android.Content.PM.Permission[] grantResults)
  {
      if (_view != null && MikoAndroidApp.HandlePermissionResult(_view, requestCode, grantResults)) return;
      base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
  }
  ```

  Without forwarding, Android delivers the result to the Activity and the caller keeps waiting.
  The document picker itself does not require broad storage permission.

- **iOS** — declare usage descriptions in `Info.plist` (`NSCameraUsageDescription`,
  `NSLocationWhenInUseUsageDescription`, `NSPhotoLibraryUsageDescription`,
  `NSPhotoLibraryAddUsageDescription` for saving and `NSMicrophoneUsageDescription` for recording).
  Calling a capability without its description can terminate the app.

- **Push notifications** — APNS certificates and FCM configuration, plus the corresponding
  `AppDelegate` / `FirebaseMessagingService` wiring, live in your app. Miko.Native does not
  bundle Firebase.

## Unsubscribing from events

Subscribe to [AppService](./app.md) events in `OnInitialized` and detach the same
handler in [`OnDispose`](../guide/async.md#component-lifecycle) when the component
leaves the page.

```razor
@using Miko.Native.App

@code {
    [Inject] public IAppService AppService { get; set; } = default!;

    protected override void OnInitialized()
    {
        AppService.OnAppStateChange += ReportState;
    }

    private void ReportState(AppState state) =>
        Console.WriteLine(state.IsActive ? "Active" : "Inactive");

    protected override void OnDispose()
    {
        AppService.OnAppStateChange -= ReportState;
    }
}
```

For a location watch, keep the ID returned by `WatchPositionAsync` and await
`ClearWatchAsync` in a `finally` block. See [GeolocationService](./geolocation.md)
for a cancellable watch.

Low-level native subscriptions implement `INativeListener`; call `RemoveAsync()` to detach. It is
idempotent, so calling it from both an explicit teardown and `Dispose` is safe.
