# GeolocationService

Request a single location fix or watch for updates until the page closes.

Android can request `coarseLocation` alone. HarmonyOS Framework 11.0.2 prompts for
both levels together. A coarse-only request throws `PlatformNotSupportedException`
before the prompt. Use `CheckPermissionsAsync` to inspect an existing grant.
Browser and iOS expose one authorization state through both fields. A watch delivers
errors through its callback. Clear each ID when you leave the page, including after an error.

Inject `IGeolocationService` from `Miko.Native.Geolocation`. See [Setup](./index.md#setup) for registration.

## Methods

### GetCurrentPositionAsync

`Task<Position> GetCurrentPositionAsync(PositionOptions? options = null)`

Return a `Position` using default settings when `options` is omitted.

### WatchPositionAsync

`Task<string> WatchPositionAsync(PositionOptions options, Action<Position?, Exception?> callback)`

Start updates and return a watch ID. The callback receives a position or an exception. Check the error before reading coordinates.

### ClearWatchAsync

`Task ClearWatchAsync(string watchId)`

Stop the subscription identified by the string returned from `WatchPositionAsync`.

### CheckPermissionsAsync

`Task<GeolocationPermissionStatus> CheckPermissionsAsync()`

Check `Location` (precise) and `CoarseLocation` (approximate) independently.

### RequestPermissionsAsync

`Task<GeolocationPermissionStatus> RequestPermissionsAsync(GeolocationPermissions? permissions = null)`

Use `Permissions` to request `"location"` or `"coarseLocation"`. An empty list requests both.

## PositionOptions

| Property | Meaning |
| --- | --- |
| `EnableHighAccuracy` | Request higher precision, potentially increasing power use. Defaults to false. |
| `Timeout`, `MaximumAge` | Maximum wait (10,000 ms) and acceptable cached age (0 ms) by default. |
| `Interval`, `MinimumUpdateInterval` | Optional desired and minimum intervals between Android updates in milliseconds. |
| `EnableLocationFallback` | Allow approximate positioning if high accuracy is unavailable. Defaults to false. |

## Position

`Timestamp` is Unix time in milliseconds. `Coords` provides `Latitude` and `Longitude`
in degrees and horizontal `Accuracy` in meters. Optional measurements include `Altitude`
and `AltitudeAccuracy` in meters, `Speed` in meters per second and `Heading` in degrees.
iOS may also report `MagneticHeading`, `TrueHeading`, `HeadingAccuracy` and `Course` in degrees.

Configure [location permissions](./index.md#platform-configuration) first. Browser
geolocation requires a secure context. HarmonyOS polls while subscribed.

## Watch accuracy until cancellation

```csharp
using Miko.Native.Geolocation;
using Miko.Native;

public static class LocationWatch
{
    public static async Task TrackAsync(IGeolocationService geo, CancellationToken stop)
    {
        var permission = await geo.RequestPermissionsAsync();
        if (permission.Location != PermissionState.Granted &&
            permission.CoarseLocation != PermissionState.Granted) return;

        var id = await geo.WatchPositionAsync(
            new PositionOptions { EnableHighAccuracy = true },
            (position, error) =>
            {
                if (error != null) Console.WriteLine(error.Message);
                else if (position != null) Console.WriteLine($"{position.Coords.Accuracy} m");
            });
        try
        {
            await Task.Delay(Timeout.Infinite, stop);
        }
        finally
        {
            await geo.ClearWatchAsync(id);
        }
    }
}
```
