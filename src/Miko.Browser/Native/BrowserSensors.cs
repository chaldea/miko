using System.Runtime.InteropServices.JavaScript;
using Miko.Native;
using Miko.Native.LocalNotifications;
using Miko.Native.Motion;

namespace Miko.Browser.Native;

internal sealed class BrowserLocalNotificationService : ImmediateNotificationService
{
    protected override async Task<PermissionState> PermissionAsync(bool request)
    {
        var state = await BrowserNativeInterop.NotificationPermission(request);
        if (state == "unsupported") throw Unsupported();
        return BrowserJsonContext.ToPermissionState(state);
    }
    protected override async Task PublishAsync(LocalNotification notification)
    {
        if (await PermissionAsync(false) != PermissionState.Granted) throw new UnauthorizedAccessException();
        BrowserNativeInterop.Notify(notification.Id, notification.Title ?? "", notification.Body ?? "");
    }
    protected override Task RemoveAsync(int? id)
    {
        BrowserNativeInterop.RemoveNotification(id?.ToString() ?? "");
        return Task.CompletedTask;
    }
}

public static partial class BrowserNativeCallbacks
{
    internal static event Action<AccelEvent>? AccelerationChanged;
    internal static event Action<RotationRate>? OrientationChanged;

    [JSExport]
    public static void Acceleration(double x, double y, double z, double gx, double gy, double gz,
        double alpha, double beta, double gamma, double interval) =>
        AccelerationChanged?.Invoke(new(new(x, y, z), new(gx, gy, gz), new(alpha, beta, gamma), interval));

    [JSExport]
    public static void Orientation(double alpha, double beta, double gamma) =>
        OrientationChanged?.Invoke(new(alpha, beta, gamma));
}

internal sealed class BrowserMotionService : NativeServiceBase, IMotionService, IDisposable
{
    private Action<AccelEvent>? _accel;
    private Action<RotationRate>? _orientation;
    private void RaiseAccel(AccelEvent sample) => _accel?.Invoke(sample);

    public event Action<AccelEvent>? OnAccel
    {
        add
        {
            if (value == null) return;
            if (_accel == null)
            {
                if (!BrowserNativeInterop.Motion(true, true)) throw Unsupported();
                BrowserNativeCallbacks.AccelerationChanged += RaiseAccel;
            }
            _accel += value;
        }
        remove
        {
            if (_accel == null) return;
            _accel -= value;
            if (_accel != null) return;
            BrowserNativeCallbacks.AccelerationChanged -= RaiseAccel;
            BrowserNativeInterop.Motion(true, false);
        }
    }

    private void RaiseOrientation(RotationRate sample) => _orientation?.Invoke(sample);

    public event Action<RotationRate>? OnOrientation
    {
        add
        {
            if (value == null) return;
            if (_orientation == null)
            {
                if (!BrowserNativeInterop.Motion(false, true)) throw Unsupported();
                BrowserNativeCallbacks.OrientationChanged += RaiseOrientation;
            }
            _orientation += value;
        }
        remove
        {
            if (_orientation == null) return;
            _orientation -= value;
            if (_orientation != null) return;
            BrowserNativeCallbacks.OrientationChanged -= RaiseOrientation;
            BrowserNativeInterop.Motion(false, false);
        }
    }

    public void Dispose()
    {
        if (_accel != null) OnAccel -= _accel;
        if (_orientation != null) OnOrientation -= _orientation;
    }
}
