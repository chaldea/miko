# NetworkService

Read connectivity at startup and respond to changes while a page is visible.

Inject `INetworkService` from `Miko.Native.Network`. See [Setup](./index.md#setup) for registration.

## Methods

### GetStatusAsync

`Task<ConnectionStatus> GetStatusAsync()`

Return the host's current `ConnectionStatus` snapshot.

## Events

### OnNetworkStatusChange

`event Action<ConnectionStatus>? OnNetworkStatusChange`

The host detects a change. The handler receives the new `Connected` flag and `ConnectionType`.

## ConnectionStatus

`Connected` indicates network availability. `ConnectionType` is `Wifi`, `Cellular`,
`None` or `Unknown`. A host can report a connection without identifying its type.
A connected device can still fail to reach your server, so handle errors on the request
itself. HarmonyOS polls while subscribed. Remove the handler when the page closes.

## Update a connectivity indicator

```csharp
using Miko.Native.Network;

public static class Connectivity
{
    public static async Task ObserveAsync(
        INetworkService network, Action<string> display, Task pageClosed)
    {
        void Update(ConnectionStatus status) =>
            display(status.Connected ? status.ConnectionType.ToString() : "Offline");

        network.OnNetworkStatusChange += Update;
        try
        {
            Update(await network.GetStatusAsync());
            await pageClosed;
        }
        finally
        {
            network.OnNetworkStatusChange -= Update;
        }
    }
}
```
