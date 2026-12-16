# ToastService

Display a brief, non-interactive message without interrupting the current page.

Inject `IToastService` from `Miko.Native.Toast`. See [Setup](./index.md#setup) for registration.

## Methods

### ShowAsync

`Task ShowAsync(ToastOptions options)`

Pass `ToastOptions` with required `Text` and optional `Duration` and `Position`. There is no dismissal event.

## ToastOptions

| Property | Values |
| --- | --- |
| `Text` | A short string such as `"Draft saved"`. |
| `Duration` | `ToastDuration.Short` (default, about 2 seconds) or `Long` (about 3.5 seconds). |
| `Position` | `ToastPosition.Bottom` (default), `Center` or `Top`. |

The host controls actual timing and placement. Android 12 and later can force bottom
placement. HarmonyOS forwards text and duration only. The simulator logs the request.
On desktop and browser, display a message in the page instead.

## Confirm a save with a fallback

```csharp
using Miko.Native.Toast;

public static class SaveMessage
{
    public static async Task ShowAsync(IToastService toast, Action<string> showInPage)
    {
        const string message = "Draft saved";
        try
        {
            await toast.ShowAsync(new ToastOptions
            {
                Text = message,
                Duration = ToastDuration.Short,
                Position = ToastPosition.Bottom
            });
        }
        catch (PlatformNotSupportedException)
        {
            showInPage(message);
        }
    }
}
```
