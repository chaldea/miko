# LocalNotificationService

Post a notification from the device, update it by ID or remove it. For messages from a server, see [PushNotificationService](./push-notification.md).

Inject `ILocalNotificationService` from `Miko.Native.LocalNotifications`. See [Setup](./index.md#setup) for registration.

## Methods

### ScheduleAsync

`Task<ScheduleResult> ScheduleAsync(ScheduleOptions options)`

Submit `Notifications`, a list of `LocalNotification` objects. The result contains ID descriptors in `Notifications` and an optional `Warning.Message`.

### UpdateAsync

`Task<ScheduleResult> UpdateAsync(ScheduleOptions options)`

Resubmit `Notifications` with the same integer IDs. Inspect the returned descriptors and warning.

### GetPendingAsync

`Task<PendingResult> GetPendingAsync()`

Read pending ID descriptors from `Notifications`.

### RegisterActionTypesAsync

`Task RegisterActionTypesAsync(RegisterActionTypesOptions options)`

Register `Types`, a list of action groups identified by string ID.

### CancelAsync

`Task CancelAsync(CancelOptions options)`

Cancel the IDs in `Notifications`, a list of `LocalNotificationDescriptor(Id)` values.

### CancelAllAsync

`Task CancelAllAsync()`

Cancel all local requests. Immediate-only hosts remove posted notifications.

### AreEnabledAsync

`Task<EnabledResult> AreEnabledAsync()`

Read `Value` to determine whether display is enabled.

### GetDeliveredNotificationsAsync

`Task<DeliveredNotifications> GetDeliveredNotificationsAsync()`

Read delivered records from `Notifications`.

### RemoveDeliveredNotificationsAsync

`Task RemoveDeliveredNotificationsAsync(DeliveredNotifications notifications)`

Remove the delivered records supplied in `notifications.Notifications`.

### RemoveDeliveredNotificationsByIdAsync

`Task RemoveDeliveredNotificationsByIdAsync(int[] ids)`

Remove delivered items by integer ID.

### RemoveAllDeliveredNotificationsAsync

`Task RemoveAllDeliveredNotificationsAsync()`

Clear all delivered local notifications.

### GetByIdsAsync

`Task<GetNotificationsResult> GetByIdsAsync(int[] ids)`

Read matching local records in `Notifications` using integer IDs.

### GetAllAsync

`Task<GetNotificationsResult> GetAllAsync(NotificationState? state = null)`

Read `Notifications` filtered by `NotificationState.Scheduled` or `Triggered`. Omit `state` for both.

### CreateChannelAsync

`Task CreateChannelAsync(NotificationChannel channel)`

Create an Android channel with required `Id` and `Name`.

### DeleteChannelAsync

`Task DeleteChannelAsync(string id)`

Delete an Android channel by string ID.

### ListChannelsAsync

`Task<ListChannelsResult> ListChannelsAsync()`

Read Android notification channels from `Channels`.

### CheckPermissionsAsync

`Task<NotificationPermissionStatus> CheckPermissionsAsync()`

Read the `Display` permission without prompting.

### RequestPermissionsAsync

`Task<NotificationPermissionStatus> RequestPermissionsAsync()`

Ask for permission and inspect the resulting `Display` state.

### ChangeExactNotificationSettingAsync

`Task<ExactAlarmPermissionStatus> ChangeExactNotificationSettingAsync()`

Open Android exact alarm settings where available. Recheck `ExactAlarm` when the app resumes.

### CheckExactNotificationSettingAsync

`Task<ExactAlarmPermissionStatus> CheckExactNotificationSettingAsync()`

Read `ExactAlarm`, the permission to schedule exact alarms.

## Events

### OnLocalNotificationReceived

`event Action<LocalNotification>? OnLocalNotificationReceived`

The host reports receipt. The payload is the `LocalNotification` including its `Id`, content and optional `Extra` data.

### OnLocalNotificationActionPerformed

`event Action<LocalNotificationActionPerformed>? OnLocalNotificationActionPerformed`

A user chooses an action. Read `ActionId`, optional `InputValue` and the original `Notification`.

## Delivery support

Android, Browser and HarmonyOS currently post immediately. Omit `Schedule` and leave
`IsExactMandatory` false. Checking Android exact alarm permission does not install
a scheduler. iOS supports scheduled requests. Browser and HarmonyOS support posting
and removal but cannot list pending or delivered items.

Browser and HarmonyOS raise `OnLocalNotificationReceived` after publishing. The built-in
Android and iOS hosts do not forward the two events. App-specific actions need host wiring.

## LocalNotification

| Fields | Use |
| --- | --- |
| `Id`, `Title`, `Body`, `Extra` | Required integer identity, display text and optional application data. Reuse the ID to update an item. |
| `Schedule`, `IsExactNotification`, `IsExactMandatory` | Optional timing, request for exact delivery and whether delivery requires exact support. |
| `Sound`, `Silent`, `Badge`, `Foreground` | Sound resource, silence request, badge number and iOS foreground display preference. |
| `ChannelId`, `Ongoing`, `AutoCancel` | Android channel, persistent display and dismissal on tap. Channel settings govern sound and vibration. |
| `LargeBody`, `SummaryText`, `InboxList`, `Group`, `GroupSummary` | Android expanded text, summary, message lines, group key and summary flag. |
| `ThreadIdentifier`, `SummaryArgument`, `RelevanceScore`, `InterruptionLevel` | iOS grouping, summary text, ranking from 0 to 1 and interruption policy (`Active`, `Critical`, `Passive` or `TimeSensitive`). |
| `ActionTypeId`, `Attachments` | ID of a registered action group and optional attachments. Each attachment takes `Id`, `Url` and optional iOS thumbnail or type hints. |

A `DeliveredNotification` has a required `Id`. Its optional fields include `Tag`, `Title`,
`Body`, `Group`, `Data`, `Extra`, `Attachments`, `ActionTypeId`, `Schedule` and `Sound`.
`GroupSummary` indicates a group summary. The OS may return only part of the original content.

## Schedules, actions and channels

- In `NotificationSchedule`, choose `At` (`DateTimeOffset`), `On` (calendar match) or `Every` (interval). `Repeats` requests repetition. `Every` accepts `Year`, `Month`, `TwoWeeks`, `Week`, `Day`, `Hour`, `Minute` or `Second`. `Count` requests a repeat count and `AllowWhileIdle` requests delivery during Android idle mode. Hosts can ignore unsupported options.
- `ScheduleOn` matches the specified `Year`, `Month` (1–12), `Day` (1–31), `Weekday` (Sunday 1 to Saturday 7), `Hour` (0–23), `Minute` and `Second` (0–59). Unset fields match any value.
- `ActionType(Id, Actions)` groups actions. Each `NotificationAction` requires `Id` and `Title`. Set `RequiresAuthentication`, `Foreground` or `Destructive` for behavior. `Input` enables a reply with `InputButtonTitle` and `InputPlaceholder`.
- `NotificationChannel` accepts `Description`, `Sound`, `Importance` (default 3), `Visibility` (lock screen), `Lights`, `LightColor` and `Vibration`. Link a notification to a channel with `ChannelId`.

## Post an immediate reminder

```csharp
using Miko.Native.LocalNotifications;
using Miko.Native;

public static class Reminders
{
    public static async Task<bool> PostAsync(ILocalNotificationService service)
    {
        var status = await service.RequestPermissionsAsync();
        if (status.Display != PermissionState.Granted) return false;

        var reminder = new LocalNotification
        {
            Id = 42,
            Title = "Reading list",
            Body = "Your articles are ready offline.",
            AutoCancel = true
        };
        var result = await service.ScheduleAsync(new ScheduleOptions([reminder]));
        return result.Notifications.Any(item => item.Id == reminder.Id);
    }
}
```
