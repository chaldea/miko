using Miko.Native.Network;
using OpenHarmony;
using OpenHarmony.Hosting;

namespace Miko.HarmonyOS.Native;

internal sealed class HarmonyNetworkService : INetworkService, IDisposable
{
    private Action<ConnectionStatus>? _changed;
    private CancellationTokenSource? _watch;

    public async Task<ConnectionStatus> GetStatusAsync()
    {
        var network = await PlatformServices.GetNetworkAsync();
        return new(network != NetworkBearer.None, network switch
        {
            NetworkBearer.Wifi => ConnectionType.Wifi,
            NetworkBearer.Cellular => ConnectionType.Cellular,
            NetworkBearer.None => ConnectionType.None,
            _ => ConnectionType.Unknown
        });
    }

    public event Action<ConnectionStatus>? OnNetworkStatusChange
    {
        add
        {
            if (value == null) return;
            _changed += value;
            if (_watch != null) return;
            _watch = new();
            _ = ObserveAsync(_watch.Token);
        }
        remove
        {
            _changed -= value;
            if (_changed == null) Dispose();
        }
    }

    private async Task ObserveAsync(CancellationToken token)
    {
        ConnectionStatus? last = null;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        try
        {
            while (await timer.WaitForNextTickAsync(token))
            {
                ConnectionStatus current;
                try { current = await GetStatusAsync().WaitAsync(token); }
                catch (IOException ex)
                {
                    // A transient Stage query failure must not disable all future updates.
                    SurfaceApplication.Log(ex.Message);
                    continue;
                }
                if (!token.IsCancellationRequested && current != last) _changed?.Invoke(current);
                last = current;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { SurfaceApplication.Log(e.Message); }
    }

    public void Dispose()
    {
        _watch?.Cancel();
        _watch?.Dispose();
        _watch = null;
        _changed = null;
    }
}
