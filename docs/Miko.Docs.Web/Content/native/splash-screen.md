# SplashScreenService

Request a startup screen while the app initializes. Only the simulator currently implements this contract, by logging calls.

Inject `ISplashScreenService` from `Miko.Native.SplashScreen`. See [Setup](./index.md#setup) for registration.

## Methods

### ShowAsync

`Task ShowAsync(ShowSplashOptions? options = null)`

`AutoHide` defaults to false. Set it to true to hide after `ShowDuration`. `FadeInDuration` and `FadeOutDuration` control transitions.

### HideAsync

`Task HideAsync(HideSplashOptions? options = null)`

Dismiss explicitly with an optional `FadeOutDuration`.

## Timing and availability

Durations are integers in milliseconds and default to zero in the option records.
For manual control, call `HideAsync` in a `finally` block so failed initialization
also releases the screen. The simulator records requests without drawing a splash.
Production hosts throw `PlatformNotSupportedException`. Configure the actual launch
screen in the platform project.

## Trace manual dismissal in the simulator

```csharp
using Miko.Native.SplashScreen;

public static class Startup
{
    public static async Task InitializeAsync(ISplashScreenService splash, Func<Task> load)
    {
        await splash.ShowAsync(new ShowSplashOptions { AutoHide = false });
        try
        {
            await load();
        }
        finally
        {
            await splash.HideAsync(new HideSplashOptions { FadeOutDuration = 200 });
        }
    }
}
```
