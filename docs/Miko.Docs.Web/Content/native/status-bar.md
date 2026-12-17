# StatusBarService

Control the system status bar above your content and inspect its reported layout.

Inject `IStatusBarService` from `Miko.Native.StatusBar`. See [Setup](./index.md#setup) for registration.

## Methods

### SetStyleAsync

`Task SetStyleAsync(StatusBarStyleOptions options)`

Set `Style` to `StatusBarStyle.Dark` for dark icons on light backgrounds, `Light` for light icons or `Default` for system styling.

### SetBackgroundColorAsync

`Task SetBackgroundColorAsync(BackgroundColorOptions options)`

Set the required `Color` to a hex string such as `"#ffffff"`.

### ShowAsync

`Task ShowAsync(AnimationOptions? options = null)`

Show the bar. `Animation` accepts `None` (default), `Slide` or `Fade` where supported.

### HideAsync

`Task HideAsync(AnimationOptions? options = null)`

Hide the bar with the same optional `Animation` choices.

### GetInfoAsync

`Task<StatusBarInfo> GetInfoAsync()`

Read the current `StatusBarInfo` snapshot.

### SetOverlaysWebViewAsync

`Task SetOverlaysWebViewAsync(SetOverlaysWebViewOptions options)`

Set `Overlay` to true to let content extend beneath the bar, or false to reserve space.

## Events

### OnVisibilityChanged

`event Action<StatusBarInfo>? OnVisibilityChanged`

Visibility changes. Read `Visible` from the supplied snapshot.

### OnOverlayChanged

`event Action<StatusBarInfo>? OnOverlayChanged`

Overlay mode changes. Read `Overlays` from the supplied snapshot where the host forwards this event.

## StatusBarInfo and platform differences

`Visible` and `Overlays` are Boolean flags. `Style` describes foreground content, `Color`
is the reported background color and `Height` is in logical pixels.

Android and iOS forward visibility events but leave `OnOverlayChanged` silent.
Android edge-to-edge mode can override background and overlay settings.
iOS rejects background and overlay calls. HarmonyOS can change colors and visibility,
but cannot query `GetInfoAsync`, set overlay mode or report either event.

## Use light icons over a dark header

```csharp
using Miko.Native.StatusBar;

public static class HeaderStyle
{
    public static async Task ApplyAsync(IStatusBarService bar)
    {
        await bar.SetStyleAsync(new StatusBarStyleOptions { Style = StatusBarStyle.Light });
        await bar.ShowAsync(new AnimationOptions { Animation = StatusBarAnimation.Fade });
    }
}
```
