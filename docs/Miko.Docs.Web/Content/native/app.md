# AppService

Read application metadata, check foreground state and react when the app pauses or resumes.

Inject `IAppService` from `Miko.Native.App`. See [Setup](./index.md#setup) for registration.

## Methods

### ExitAppAsync

`Task ExitAppAsync()`

On Android, finish the activity stack. Use only when the user chooses to exit.

### GetInfoAsync

`Task<AppInfo> GetInfoAsync()`

Read the display `Name`, package or bundle `Id`, internal `Build` number and user-facing `Version`. All four are strings.

### GetStateAsync

`Task<AppState> GetStateAsync()`

Read a snapshot. `IsActive` indicates whether the host considers the app active.

### GetLaunchUrlAsync

`Task<AppLaunchUrl?> GetLaunchUrlAsync()`

Read `Url` for the initial launch. A supported host can return `null` when there was no link.

### MinimizeAppAsync

`Task MinimizeAppAsync()`

Move the Android task to the background and keep its state.

### GetAppLanguageAsync

`Task<AppLanguageCode> GetAppLanguageAsync()`

Read `Value`, a language code such as `en` or `zh`.

### ToggleBackButtonHandlerAsync

`Task ToggleBackButtonHandlerAsync(ToggleBackButtonHandlerOptions options)`

`Enabled = true` selects default back handling. `false` delegates it to the app. The current Android host handles Back in the activity and throws `PlatformNotSupportedException` here.

## Events

### OnAppStateChange

`event Action<AppState>? OnAppStateChange`

Activity changes. Read `IsActive` to pause or restart work.

### OnPause

`event Action? OnPause`

The host suspends the app. No arguments.

### OnResume

`event Action? OnResume`

The host resumes the app. No arguments.

### OnAppUrlOpen

`event Action<UrlOpenEvent>? OnAppUrlOpen`

A running app receives a link. `Url` is the target, `IosSourceApplication` is the optional caller ID and `IosOpenInPlace` indicates in-place file access.

### OnAppRestoredResult

`event Action<RestoredResultEvent>? OnAppRestoredResult`

Android restores an external activity result. `PluginId` and `MethodName` identify the call. Inspect `Success` before reading `Data` or `ErrorMessage`.

### OnBackButton

`event Action<BackButtonEvent>? OnBackButton`

Android reports a back press. `CanGoBack` indicates whether navigation history is available.

## Host behavior

The Android activity intent supplies the launch URL and the browser supplies its page URL.
Desktop uses the first absolute URI in the command-line arguments.
iOS currently returns `null` and HarmonyOS throws `PlatformNotSupportedException` for this query.
The built-in hosts do not currently forward `OnAppUrlOpen`, `OnAppRestoredResult` or
`OnBackButton`. Handle those callbacks in the host if you need them.

On desktop, `GetStateAsync` reports active and lifecycle events are silent.
On Android the snapshot checks whether the activity exists and is finishing.
Use the pause and resume callbacks for transitions.

## Log version and activity during a session

```csharp
using Miko.Native.App;

public static class AppDiagnostics
{
    public static async Task ObserveAsync(IAppService app, Task sessionEnded)
    {
        var info = await app.GetInfoAsync();
        Console.WriteLine($"{info.Name} {info.Version} ({info.Build})");

        void Report(AppState state) =>
            Console.WriteLine(state.IsActive ? "Active" : "Inactive");

        app.OnAppStateChange += Report;
        try
        {
            Report(await app.GetStateAsync());
            await sessionEnded;
        }
        finally
        {
            app.OnAppStateChange -= Report;
        }
    }
}
```
