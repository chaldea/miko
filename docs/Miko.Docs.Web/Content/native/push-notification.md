# PushNotificationService

Request remote notification access and manage delivered messages. For reminders created on the device, see [LocalNotificationService](./local-notification.md).

Inject `IPushNotificationService` from `Miko.Native.PushNotifications`. See [Setup](./index.md#setup) for registration.

## Methods

### RegisterAsync

`Task RegisterAsync()`

Start provider registration. The task has no token result. Subscribe before calling on hosts that forward registration events.

### UnregisterAsync

`Task UnregisterAsync()`

Ask the host to unregister from the provider.

### GetDeliveredNotificationsAsync

`Task<DeliveredPushNotifications> GetDeliveredNotificationsAsync()`

Read the current list of `PushNotification` items from `Notifications`.

### RemoveDeliveredNotificationsAsync

`Task RemoveDeliveredNotificationsAsync(DeliveredPushNotifications notifications)`

Pass a `DeliveredPushNotifications` wrapper containing the items to dismiss.

### RemoveAllDeliveredNotificationsAsync

`Task RemoveAllDeliveredNotificationsAsync()`

Clear all delivered push messages.

### CreateChannelAsync

`Task CreateChannelAsync(PushNotificationChannel channel)`

Create an Android channel using its required string `Id` and display `Name`.

### DeleteChannelAsync

`Task DeleteChannelAsync(string id)`

Remove the Android channel identified by `id`.

### ListChannelsAsync

`Task<PushChannelList> ListChannelsAsync()`

Read Android channel definitions from `Channels`.

### CheckPermissionsAsync

`Task<PushPermissionStatus> CheckPermissionsAsync()`

Inspect the `Receive` permission state.

### RequestPermissionsAsync

`Task<PushPermissionStatus> RequestPermissionsAsync()`

Request permission and check the resulting `Receive` state.

## Events

### OnRegistration

`event Action<PushToken>? OnRegistration`

The provider issues a token. `Value` contains the token string.

### OnRegistrationError

`event Action<RegistrationError>? OnRegistrationError`

Registration fails. `Error` contains the reason.

### OnPushNotificationReceived

`event Action<PushNotification>? OnPushNotificationReceived`

A push arrives. The handler receives a `PushNotification`.

### OnPushNotificationActionPerformed

`event Action<PushAction>? OnPushNotificationActionPerformed`

A user interacts with a message. Read `ActionId`, optional reply `InputValue` and the original `Notification`.

## Provider integration

Configure [push notifications](./index.md#platform-configuration) in the platform project.
iOS initiates APNs registration but your `AppDelegate` must handle the token. Android
requires your own FCM integration and throws `PlatformNotSupportedException` for
`RegisterAsync` and `UnregisterAsync`. Neither built-in mobile host forwards these four
events. The simulator can emit a sample registration token.

## Payloads and channels

`PushNotification.Id` is required. `Title`, `Subtitle`, `Body` and `Badge` describe
presentation. `Data` carries the provider payload. `ClickAction` and `Link` identify
a tap destination. `Tag`, `Group` and `GroupSummary` describe replacement or grouping.

`PushNotificationChannel` also accepts `Description`, `Sound`, `Importance` (default 3),
`Visibility` for the lock screen, `Lights`, `LightColor` and `Vibration`.

## Dismiss a delivered message by ID

```csharp
using Miko.Native.PushNotifications;
using Miko.Native;

public static class PushInbox
{
    public static async Task DismissAsync(IPushNotificationService push, string id)
    {
        var permission = await push.CheckPermissionsAsync();
        if (permission.Receive != PermissionState.Granted) return;

        var delivered = await push.GetDeliveredNotificationsAsync();
        var matching = delivered.Notifications.Where(item => item.Id == id).ToArray();
        if (matching.Length > 0)
            await push.RemoveDeliveredNotificationsAsync(new DeliveredPushNotifications(matching));
    }
}
```
