using Miko.Native;
using Miko.Native.Geolocation;
using OpenHarmony;

namespace Miko.HarmonyOS.Native;

internal sealed class HarmonyGeolocationService : IGeolocationService, IDisposable
{
    private readonly Lock _gate = new();
    private bool _disposed;
    private readonly Func<bool, int, Task<LocationFix>> _locate;
    public HarmonyGeolocationService() : this(PlatformServices.GetLocationAsync) { }
    internal HarmonyGeolocationService(Func<bool, int, Task<LocationFix>> locate) => _locate = locate;

    private readonly Dictionary<string, CancellationTokenSource> _watches = new();

    public async Task<Position> GetCurrentPositionAsync(PositionOptions? options = null)
    {
        options ??= new();
        var fix = await _locate(options.EnableHighAccuracy, options.Timeout);
        return new(fix.Timestamp, new(fix.Latitude, fix.Longitude, fix.Accuracy));
    }

    public Task<GeolocationPermissionStatus> CheckPermissionsAsync() => AccessAsync(false);
    public Task<GeolocationPermissionStatus> RequestPermissionsAsync(GeolocationPermissions? permissions = null)
    {
        var names = permissions?.Permissions;
        if (names?.Any(name => name is not ("location" or "coarseLocation")) == true)
            throw new ArgumentException("Expected location or coarseLocation.", nameof(permissions));
        // Framework 11.0.2 always requests both permissions. Never silently escalate a coarse-only request.
        if (names is { Count: > 0 } && !names.Contains("location"))
            throw new PlatformNotSupportedException("HarmonyOS requests approximate and precise location together.");
        return AccessAsync(true);
    }

    private static async Task<GeolocationPermissionStatus> AccessAsync(bool request)
    {
        var grant = await PlatformServices.LocationAccessAsync(request);
        return new(grant.Precise ? PermissionState.Granted : PermissionState.Denied,
            grant.Approximate ? PermissionState.Granted : PermissionState.Denied);
    }

    public Task<string> WatchPositionAsync(PositionOptions options, Action<Position?, Exception?> callback)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(callback);
        var id = Guid.NewGuid().ToString("N");
        CancellationToken token;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var source = new CancellationTokenSource();
            token = source.Token;
            _watches.Add(id, source);
        }
        _ = PollAsync(id, options, callback, token);
        return Task.FromResult(id);
    }

    private async Task PollAsync(string id, PositionOptions options, Action<Position?, Exception?> callback, CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(Math.Max(1000, options.Interval ?? 5000)));
        try
        {
            do
            {
                Position? fix = null;
                Exception? error = null;
                token.ThrowIfCancellationRequested();
                try { fix = await GetCurrentPositionAsync(options).WaitAsync(token); }
                catch (Exception e) { error = e; }
                if (!token.IsCancellationRequested) callback(fix, error);
            } while (await timer.WaitForNextTickAsync(token));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { OpenHarmony.Hosting.SurfaceApplication.Log(ex.Message); }
        finally { await ClearWatchAsync(id); }
    }

    public Task ClearWatchAsync(string watchId)
    {
        CancellationTokenSource? source;
        lock (_gate)
        {
            if (!_watches.Remove(watchId, out source)) return Task.CompletedTask;
        }
        source.Cancel();
        source.Dispose();
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        string[] ids;
        lock (_gate)
        {
            _disposed = true;
            ids = _watches.Keys.ToArray();
        }
        foreach (var id in ids) _ = ClearWatchAsync(id);
    }
}
