# MotionService

Observe acceleration and orientation while a feature is active. This interface exposes events only. Subscribe with `+=` and remove the same handler with `-=`.

Inject `IMotionService` from `Miko.Native.Motion`. See [Setup](./index.md#setup) for registration.

## Events

### OnAccel

`event Action<AccelEvent>? OnAccel`

A motion sample arrives. `Interval` is the sample interval in milliseconds. The payload includes acceleration and rotational velocity.

### OnOrientation

`event Action<RotationRate>? OnOrientation`

Device orientation changes. The shared `RotationRate` record carries angles in degrees for this event.

## Reading a sample

- `AccelEvent.Acceleration` excludes gravity and `AccelerationIncludingGravity` includes it. Both expose `X`, `Y` and `Z` in m/s².
- `AccelEvent.RotationRate` gives angular velocity in degrees per second. `Alpha` is rotation around Z, `Beta` around X and `Gamma` around Y. `OnOrientation` uses the same axes for angles.

Browser access depends on device events and page permission. HarmonyOS provides acceleration
including gravity and orientation where available. Some fields may be zero when the sensor
is missing. The default desktop and simulator implementations produce no samples.
Use a timeout or cancellation so a missing sensor cannot leave the page waiting indefinitely.

## Read one acceleration sample with a timeout

```csharp
using Miko.Native.Motion;

public static class MotionSample
{
    public static async Task<Acceleration> ReadAsync(IMotionService motion)
    {
        var sample = new TaskCompletionSource<Acceleration>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        void Capture(AccelEvent e) => sample.TrySetResult(e.AccelerationIncludingGravity);

        motion.OnAccel += Capture;
        try
        {
            return await sample.Task.WaitAsync(TimeSpan.FromSeconds(3));
        }
        finally
        {
            motion.OnAccel -= Capture;
        }
    }
}
```
