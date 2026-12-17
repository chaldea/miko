# ClipboardService

Copy text, images or links to the system clipboard and inspect the format before pasting.

Inject `IClipboardService` from `Miko.Native.Clipboard`. See [Setup](./index.md#setup) for registration.

## Methods

### WriteAsync

`Task WriteAsync(ClipboardWriteOptions options)`

Provide one payload. `String` is plain text, `Image` is a data URL and `Url` is a link. `Label` optionally names the clip on Android.

### ReadAsync

`Task<ClipboardReadResult> ReadAsync()`

Read the MIME `Type` and string `Value`. A text clip typically has type `text/plain`. Images use a data URL where supported.

## Platform differences

Use a single field per write. The contract gives `String` priority over `Image`, then `Url`.
For hosts with text-only clipboard support, copy links through `String`. Browser clipboard
access may require a secure context and a user gesture. HarmonyOS can allow writes while
denying reads. See [capability support](./index.md#capability-support) for provisioning
and desktop clipboard tools.

## Copy a reference and paste plain text

```csharp
using Miko.Native.Clipboard;

public static class ClipboardCommands
{
    public static Task CopyAsync(IClipboardService clipboard, string reference) =>
        clipboard.WriteAsync(new ClipboardWriteOptions
        {
            String = reference,
            Label = "Order reference"
        });

    public static async Task<string?> PasteAsync(IClipboardService clipboard)
    {
        var clip = await clipboard.ReadAsync();
        return clip.Type == "text/plain" ? clip.Value : null;
    }
}
```
