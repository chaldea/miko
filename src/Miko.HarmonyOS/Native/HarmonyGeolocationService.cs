using Miko.Native;
using Miko.Native.Geolocation;
using OpenHarmony;

namespace Miko.HarmonyOS.Native;

internal sealed class HarmonyGeolocationService : IGeolocationService, IDisposable
{
    private readonly Dictionary<string, CancellationTokenSource> _watches = new();

    public async Task<Position> GetCurrentPositionAsync(PositionOptions? options = null)
    {
        options ??= new();
        var fix = await PlatformServices.GetLocationAsync(options.EnableHighAccuracy, options.Timeout);
        return new(fix.Timestamp, new(fix.Latitude, fix.Longitude, fix.Accuracy));
    }

    public Task<GeolocationPermissionStatus> CheckPermissionsAsync() => AccessAsync(false);
    public Task<GeolocationPermissionStatus> RequestPermissionsAsync(GeolocationPermissions? permissions = null) => AccessAsync(true);
    private static async Task<GeolocationPermissionStatus> AccessAsync(bool request)
    {
        var grant = await PlatformServices.LocationAccessAsync(request);
        return new(grant.Precise ? PermissionState.Granted : PermissionState.Denied,
            grant.Approximate ? PermissionState.Granted : PermissionState.Denied);
    }

    public Task<string> WatchPositionAsync(PositionOptions options, Action<Position?, Exception?> callback)
    {
        var id = Guid.NewGuid().ToString("N");
        var source = new CancellationTokenSource();
        _watches.Add(id, source);
        _ = PollAsync(options, callback, source.Token);
        return Task.FromResult(id);
    }

    private async Task PollAsync(PositionOptions options, Action<Position?, Exception?> callback, CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(Math.Max(1000, options.Interval ?? 5000)));
        try
        {
            do
            {
                Position? fix = null;
                Exception? error = null;
                try { fix = await GetCurrentPositionAsync(options); }
                catch (Exception e) { error = e; }
                if (!token.IsCancellationRequested) callback(fix, error);
            } while (await timer.WaitForNextTickAsync(token));
        }
        catch (OperationCanceledException) { }
    }

    public Task ClearWatchAsync(string watchId)
    {
        if (_watches.Remove(watchId, out var source))
        {
            source.Cancel();
            source.Dispose();
        }
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        foreach (var id in _watches.Keys.ToArray()) _ = ClearWatchAsync(id);
    }
}
