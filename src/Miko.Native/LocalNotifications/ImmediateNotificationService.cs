namespace Miko.Native.LocalNotifications;

/// <summary>Platforms with immediate system notifications but no persistent scheduling API.</summary>
public abstract class ImmediateNotificationService : NativeServiceBase, ILocalNotificationService
{
    protected abstract Task<PermissionState> PermissionAsync(bool request);
    protected abstract Task PublishAsync(LocalNotification notification);
    protected abstract Task RemoveAsync(int? id);

    public async Task<ScheduleResult> ScheduleAsync(ScheduleOptions options)
    {
        if (options.Notifications.Any(n => n.Schedule != null || n.IsExactMandatory)) throw Unsupported();
        foreach (var item in options.Notifications)
        {
            await PublishAsync(item);
            OnLocalNotificationReceived?.Invoke(item);
        }
        return new(options.Notifications.Select(n => new LocalNotificationDescriptor(n.Id)).ToArray());
    }

    public Task<ScheduleResult> UpdateAsync(ScheduleOptions options) => ScheduleAsync(options);
    public async Task<EnabledResult> AreEnabledAsync() => new(await PermissionAsync(false) == PermissionState.Granted);
    public async Task<NotificationPermissionStatus> CheckPermissionsAsync() => new(await PermissionAsync(false));
    public async Task<NotificationPermissionStatus> RequestPermissionsAsync() => new(await PermissionAsync(true));
    public Task CancelAsync(CancelOptions options) => RemoveDeliveredNotificationsByIdAsync(options.Notifications.Select(n => n.Id).ToArray());
    public Task CancelAllAsync() => RemoveAsync(null);
    public Task RemoveAllDeliveredNotificationsAsync() => RemoveAsync(null);
    public Task RemoveDeliveredNotificationsAsync(DeliveredNotifications notifications) =>
        RemoveDeliveredNotificationsByIdAsync(notifications.Notifications.Select(n => n.Id).ToArray());
    public async Task RemoveDeliveredNotificationsByIdAsync(int[] ids)
    {
        foreach (var id in ids) await RemoveAsync(id);
    }
    public event Action<LocalNotification>? OnLocalNotificationReceived;
    public Task<PendingResult> GetPendingAsync() => UnsupportedAsync<PendingResult>();
    public Task RegisterActionTypesAsync(RegisterActionTypesOptions options) => UnsupportedAsync();
    public Task<DeliveredNotifications> GetDeliveredNotificationsAsync() => UnsupportedAsync<DeliveredNotifications>();
    public Task<GetNotificationsResult> GetByIdsAsync(int[] ids) => UnsupportedAsync<GetNotificationsResult>();
    public Task<GetNotificationsResult> GetAllAsync(NotificationState? state = null) => UnsupportedAsync<GetNotificationsResult>();
    public Task CreateChannelAsync(NotificationChannel channel) => UnsupportedAsync();
    public Task DeleteChannelAsync(string id) => UnsupportedAsync();
    public Task<ListChannelsResult> ListChannelsAsync() => UnsupportedAsync<ListChannelsResult>();
    public Task<ExactAlarmPermissionStatus> ChangeExactNotificationSettingAsync() => UnsupportedAsync<ExactAlarmPermissionStatus>();
    public Task<ExactAlarmPermissionStatus> CheckExactNotificationSettingAsync() => UnsupportedAsync<ExactAlarmPermissionStatus>();
    public event Action<LocalNotificationActionPerformed>? OnLocalNotificationActionPerformed { add { } remove { } }
}
