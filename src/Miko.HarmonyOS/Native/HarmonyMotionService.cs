using Miko.Native.Motion;
using OpenHarmony;
using OpenHarmony.Hosting;

namespace Miko.HarmonyOS.Native;

internal sealed class HarmonyMotionService : IMotionService, IDisposable
{
    private Action<AccelEvent>? _accel;
    private Action<RotationRate>? _orientation;

    public HarmonyMotionService() => PlatformServices.MotionChanged += OnMotion;

    public event Action<AccelEvent>? OnAccel
    {
        add { if (_accel == null) _ = EnableAsync(true, true); _accel += value; }
        remove { _accel -= value; if (_accel == null) _ = EnableAsync(true, false); }
    }

    public event Action<RotationRate>? OnOrientation
    {
        add { if (_orientation == null) _ = EnableAsync(false, true); _orientation += value; }
        remove { _orientation -= value; if (_orientation == null) _ = EnableAsync(false, false); }
    }

    private static async Task EnableAsync(bool acceleration, bool enabled)
    {
        try { await PlatformServices.SetMotionEnabledAsync(acceleration, enabled); }
        catch (Exception e) { SurfaceApplication.Log(e.Message); }
    }

    private void OnMotion(bool acceleration, double x, double y, double z)
    {
        if (acceleration) _accel?.Invoke(new(new(x, y, z), new(x, y, z), new(0, 0, 0), 100));
        else _orientation?.Invoke(new(x, y, z));
    }

    public void Dispose()
    {
        PlatformServices.MotionChanged -= OnMotion;
        if (_accel != null) _ = EnableAsync(true, false);
        if (_orientation != null) _ = EnableAsync(false, false);
        _accel = null;
        _orientation = null;
    }
}
