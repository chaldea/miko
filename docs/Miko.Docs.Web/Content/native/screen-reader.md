# ScreenReaderService

Check whether a screen reader is active or announce a short update.

Inject `IScreenReaderService` from `Miko.Native.ScreenReader`. See [Setup](./index.md#setup) for registration.

## Methods

### IsEnabledAsync

`Task<ScreenReaderState> IsEnabledAsync()`

Read `ScreenReaderState.Value`. True means the host reports an enabled reader.

### SpeakAsync

`Task SpeakAsync(SpeakOptions options)`

Pass the required text in `SpeakOptions.Value`. Optional `Language` selects a voice language such as `"en"` where supported.

## Events

### OnStateChange

`event Action<ScreenReaderState>? OnStateChange`

The reader is enabled or disabled. `Value` holds its new state.

## Detection and speech

iOS forwards changes to VoiceOver state. Android and HarmonyOS can query the state but
do not forward changes. Desktop detection is Windows-only and browser detection is
unavailable. Speech can work independently of detection. Omit `Language` on desktop
to use the default voice. The simulator logs announcements and reports a disabled reader.

## Announce an update when a reader is enabled

```csharp
using Miko.Native.ScreenReader;

public static class Announcements
{
    public static async Task AnnounceAsync(IScreenReaderService reader, string message)
    {
        try
        {
            if ((await reader.IsEnabledAsync()).Value)
                await reader.SpeakAsync(new SpeakOptions { Value = message });
        }
        catch (PlatformNotSupportedException)
        {
            // Keep the same status visible in the page.
        }
    }
}
```
