# HapticsService

Give tactile feedback for a tap, a change in selection or the result of an operation.

Inject `IHapticsService` from `Miko.Native.Haptics`. See [Setup](./index.md#setup) for registration.

## Methods

### ImpactAsync

`Task ImpactAsync(ImpactOptions? options = null)`

Choose `ImpactOptions.Style` from `Light`, `Medium` (default) and `Heavy` for a single impact.

### NotificationAsync

`Task NotificationAsync(NotificationOptions? options = null)`

Choose `NotificationOptions.Type` from `Success` (default), `Warning` and `Error` to signal an outcome.

### VibrateAsync

`Task VibrateAsync(VibrateOptions? options = null)`

Request a vibration for `Duration` milliseconds (default 300). Hardware can limit duration.

### SelectionStartAsync

`Task SelectionStartAsync()`

Begin a selection gesture, such as dragging a picker.

### SelectionChangedAsync

`Task SelectionChangedAsync()`

Signal that the selected item has changed. Call once per change.

### SelectionEndAsync

`Task SelectionEndAsync()`

End the selection gesture and release any prepared feedback resources.

## Choosing feedback

Use `ImpactAsync` for a press and the three selection calls for a continuous gesture.
Pair start and end even if the gesture is cancelled. Browser and HarmonyOS use vibration
to approximate feedback styles. Desktop has no default haptic implementation. Keep visual
feedback available when vibration is unavailable or disabled.

## Confirm a successful save

```csharp
using Miko.Native.Haptics;

public static class SaveFeedback
{
    public static async Task ConfirmAsync(IHapticsService haptics)
    {
        try
        {
            await haptics.NotificationAsync(
                new NotificationOptions { Type = NotificationType.Success });
        }
        catch (PlatformNotSupportedException)
        {
            // The visible save confirmation still works without vibration.
        }
    }
}
```
