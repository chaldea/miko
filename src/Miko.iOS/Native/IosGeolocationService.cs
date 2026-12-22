using CoreLocation;
using Foundation;
using Miko.Native;
using Miko.Native.Geolocation;
using NativePosition = Miko.Native.Geolocation.Position;

namespace Miko.iOS.Native;

/// <summary>
/// iOS 定位，基于 <see cref="CLLocationManager"/>。
/// <para>
/// 需要在应用的 Info.plist 中声明 <c>NSLocationWhenInUseUsageDescription</c>，
/// 否则系统会直接拒绝授权请求——这属于应用侧的平台配置职责（要求第 3 条）。
/// </para>
/// </summary>
internal sealed class IosGeolocationService : NativeServiceBase, IGeolocationService, IDisposable
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, CLLocationManager> _watches = new();
    private CLLocationManager? _permissionManager;
    private TaskCompletionSource<GeolocationPermissionStatus>? _pendingPermission;
    private volatile bool _disposed;

    public async Task<NativePosition> GetCurrentPositionAsync(PositionOptions? options = null)
    {
        var result = new TaskCompletionSource<NativePosition>(TaskCreationOptions.RunContinuationsAsynchronously);
        CLLocationManager? manager = null;
        NSOperationQueue.MainQueue.AddOperation(() =>
        {
            try
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                manager = CreateManager(options);
                manager.LocationsUpdated += (_, e) =>
                {
                    if (e.Locations.LastOrDefault() is { } location) result.TrySetResult(ToPosition(location));
                };
                manager.Failed += (_, e) => result.TrySetException(LocationError(e.Error));
                manager.RequestLocation();
            }
            catch (Exception ex) { result.TrySetException(ex); }
        });

        try
        {
            return await result.Task.WaitAsync(TimeSpan.FromMilliseconds(options?.Timeout ?? 10000));
        }
        finally
        {
            // Queue cleanup after setup, even when a timeout wins before the main queue runs.
            NSOperationQueue.MainQueue.AddOperation(() => StopAndDispose(manager));
        }
    }

    private static Exception LocationError(NSError? error) =>
        error?.Code == (long)CLError.Denied
            ? new UnauthorizedAccessException(error.LocalizedDescription)
            : new InvalidOperationException(error?.LocalizedDescription ?? "Location unavailable.");

    public Task<string> WatchPositionAsync(PositionOptions options, Action<NativePosition?, Exception?> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);

        var watchId = Guid.NewGuid().ToString("n");
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        NSOperationQueue.MainQueue.AddOperation(() =>
        {
            try
            {
                var manager = CreateManager(options);

                manager.LocationsUpdated += (_, e) =>
                {
                    var location = e.Locations.LastOrDefault();
                    if (!_disposed && location is not null) callback(ToPosition(location), null);
                };

                manager.Failed += (_, e) => { if (!_disposed) callback(null, LocationError(e.Error)); };

                lock (_gate)
                {
                    try
                    {
                        ObjectDisposedException.ThrowIf(_disposed, this);
                        manager.StartUpdatingLocation();
                        _watches.Add(watchId, manager);
                    }
                    catch
                    {
                        StopAndDispose(manager);
                        throw;
                    }
                }
                tcs.TrySetResult(watchId);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });

        return tcs.Task;
    }

    public Task ClearWatchAsync(string watchId)
    {
        CLLocationManager? manager;

        lock (_gate)
        {
            if (!_watches.Remove(watchId, out manager)) return Task.CompletedTask;
        }

        // 必须真正停掉更新，否则 GPS 常开且回调持续累积（要求第 2 条）。
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        NSOperationQueue.MainQueue.AddOperation(() =>
        {
            try { StopAndDispose(manager); done.TrySetResult(); }
            catch (Exception ex) { done.TrySetException(ex); }
        });
        return done.Task;
    }

    public Task<GeolocationPermissionStatus> CheckPermissionsAsync()
    {
        var status = CLLocationManager.Status;
        var state = ToState(status);

        // iOS 的「精确/粗略」是同一次授权下的精度等级（AccuracyAuthorization），
        // 不是两项独立权限；两者取同一状态。
        return Task.FromResult(new GeolocationPermissionStatus(state, state));
    }

    public Task<GeolocationPermissionStatus> RequestPermissionsAsync(GeolocationPermissions? permissions = null)
    {
        if (permissions?.Permissions.Any(p => p is not ("location" or "coarseLocation")) == true)
            throw new ArgumentException("Expected location or coarseLocation.", nameof(permissions));

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_pendingPermission != null) return _pendingPermission.Task;
            var pending = _pendingPermission = new(TaskCreationOptions.RunContinuationsAsynchronously);
            NSOperationQueue.MainQueue.AddOperation(() => RequestOnMainThread(pending));
            return pending.Task;
        }
    }

    private void RequestOnMainThread(TaskCompletionSource<GeolocationPermissionStatus> pending)
    {
        lock (_gate)
        {
            if (_pendingPermission != pending) return;
            try
            {
                var status = CLLocationManager.Status;
                if (status != CLAuthorizationStatus.NotDetermined)
                {
                    CompletePermission(status);
                    return;
                }

                var manager = _permissionManager = new CLLocationManager();
                manager.AuthorizationChanged += (_, e) =>
                {
                    if (e.Status == CLAuthorizationStatus.NotDetermined) return;
                    lock (_gate)
                    {
                        if (_pendingPermission == pending) CompletePermission(e.Status);
                    }
                };
                manager.RequestWhenInUseAuthorization();
            }
            catch (Exception ex)
            {
                pending.TrySetException(ex);
                ReleasePermissionManager();
            }
        }
    }

    private void CompletePermission(CLAuthorizationStatus status)
    {
        var state = ToState(status);
        _pendingPermission?.TrySetResult(new(state, state));
        ReleasePermissionManager();
    }

    private void ReleasePermissionManager()
    {
        _pendingPermission = null;
        _permissionManager?.Dispose();
        _permissionManager = null;
    }

    private static CLLocationManager CreateManager(PositionOptions? options)
    {
        var manager = new CLLocationManager
        {
            DesiredAccuracy = options?.EnableHighAccuracy == true
                ? CLLocation.AccuracyBest
                : CLLocation.AccuracyHundredMeters,
        };

        // MinimumUpdateInterval 是时间间隔，而 CoreLocation 只按**距离**过滤；
        // 两者语义不同，故只在未设置时用默认（不过滤）。
        if (options?.MinimumUpdateInterval is > 0) manager.DistanceFilter = 1;

        return manager;
    }

    private static void StopAndDispose(CLLocationManager? manager)
    {
        if (manager is null) return;

        manager.StopUpdatingLocation();
        manager.Dispose();
    }

    private static PermissionState ToState(CLAuthorizationStatus status) => status switch
    {
        CLAuthorizationStatus.AuthorizedAlways or CLAuthorizationStatus.AuthorizedWhenInUse => PermissionState.Granted,
        CLAuthorizationStatus.Denied or CLAuthorizationStatus.Restricted => PermissionState.Denied,
        _ => PermissionState.Prompt,
    };

    private static NativePosition ToPosition(CLLocation location) => new(
        Timestamp: new DateTimeOffset((DateTime)location.Timestamp).ToUnixTimeMilliseconds(),
        Coords: new Coordinates(
            Latitude: location.Coordinate.Latitude,
            Longitude: location.Coordinate.Longitude,
            // 负值表示该分量无效，这是 CoreLocation 的约定。
            Accuracy: location.HorizontalAccuracy >= 0 ? location.HorizontalAccuracy : 0,
            AltitudeAccuracy: location.VerticalAccuracy >= 0 ? location.VerticalAccuracy : null,
            Altitude: location.VerticalAccuracy >= 0 ? location.Altitude : null,
            Speed: location.Speed >= 0 ? location.Speed : null,
            Heading: location.Course >= 0 ? location.Course : null,
            Course: location.Course >= 0 ? location.Course : null));

    public void Dispose()
    {
        CLLocationManager[] managers;
        CLLocationManager? permissionManager;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            managers = _watches.Values.ToArray();
            _watches.Clear();
            _pendingPermission?.TrySetCanceled();
            _pendingPermission = null;
            permissionManager = _permissionManager;
            _permissionManager = null;
        }
        void Release()
        {
            foreach (var manager in managers) StopAndDispose(manager);
            permissionManager?.Dispose();
        }
        if (NSThread.IsMain) Release();
        else NSOperationQueue.MainQueue.AddOperation(Release);
    }
}
