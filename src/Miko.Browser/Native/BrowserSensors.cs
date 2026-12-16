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
    public event Action<AccelEvent>? OnAccel
    {
        add
        {
            if (_accel == null && !BrowserNativeInterop.Motion(true, true)) throw Unsupported();
            _accel += value;
            BrowserNativeCallbacks.AccelerationChanged += value;
        }
        remove
        {
            _accel -= value;
            BrowserNativeCallbacks.AccelerationChanged -= value;
            if (_accel == null) BrowserNativeInterop.Motion(true, false);
        }
    }
    public event Action<RotationRate>? OnOrientation
    {
        add
        {
            if (_orientation == null && !BrowserNativeInterop.Motion(false, true)) throw Unsupported();
            _orientation += value;
            BrowserNativeCallbacks.OrientationChanged += value;
        }
        remove
        {
            _orientation -= value;
            BrowserNativeCallbacks.OrientationChanged -= value;
            if (_orientation == null) BrowserNativeInterop.Motion(false, false);
        }
    }
    public void Dispose()
    {
        if (_accel != null) OnAccel -= _accel;
        if (_orientation != null) OnOrientation -= _orientation;
    }
}
