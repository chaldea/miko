# KeyboardService

Request the software keyboard for a focused input, dismiss it or observe its height.

Inject `IKeyboardService` from `Miko.Native.Keyboard`. See [Setup](./index.md#setup) for registration.

## Methods

### ShowAsync

`Task ShowAsync()`

Request the keyboard for the active editor. Focus the input first.

### HideAsync

`Task HideAsync()`

Dismiss the current software keyboard.

### SetAccessoryBarVisibleAsync

`Task SetAccessoryBarVisibleAsync(bool isVisible)`

Set `isVisible` to true to show the accessory bar.

### SetScrollAsync

`Task SetScrollAsync(bool isDisabled)`

Set `isDisabled` to true to disable view scrolling.

### SetStyleAsync

`Task SetStyleAsync(KeyboardStyleOptions options)`

Set the required `Style` to `KeyboardStyle.Dark`, `Light` or `Default`.

### SetResizeModeAsync

`Task SetResizeModeAsync(KeyboardResizeOptions options)`

Set the required `Mode` to `KeyboardResize.Body`, `Ionic`, `Native` or `None` to choose which container resizes.

### GetResizeModeAsync

`Task<KeyboardResizeOptions> GetResizeModeAsync()`

Read the current resize `Mode`.

## Events

### OnKeyboardWillShow

`event Action<KeyboardInfo>? OnKeyboardWillShow`

The keyboard is about to appear. `KeyboardHeight` is its height in logical pixels.

### OnKeyboardDidShow

`event Action<KeyboardInfo>? OnKeyboardDidShow`

The keyboard has appeared. Read `KeyboardHeight` for the reported height.

### OnKeyboardWillHide

`event Action? OnKeyboardWillHide`

The keyboard is about to disappear. No arguments.

### OnKeyboardDidHide

`event Action? OnKeyboardDidHide`

The keyboard has disappeared. No arguments.

## Host behavior

iOS provides keyboard notifications. The Android and HarmonyOS implementations support
show and hide requests without forwarding these events. Accessory bar, scrolling,
style and resize methods throw `PlatformNotSupportedException` on the current Android
and iOS hosts. Do not wait for a keyboard event to finish form submission.

## Dismiss the keyboard after submitting a form

```csharp
using Miko.Native.Keyboard;

public static class FormCommands
{
    public static async Task SubmitAsync(IKeyboardService keyboard, Func<Task> save)
    {
        await save();
        try
        {
            await keyboard.HideAsync();
        }
        catch (PlatformNotSupportedException)
        {
            // The host manages keyboard visibility.
        }
    }
}
```
