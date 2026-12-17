using Miko.Native;
using Miko.Native.LocalNotifications;
using OpenHarmony;

namespace Miko.HarmonyOS.Native;

internal sealed class HarmonyLocalNotificationService : ImmediateNotificationService
{
    protected override async Task<PermissionState> PermissionAsync(bool request) =>
        await PlatformServices.NotificationsEnabledAsync(request) ? PermissionState.Granted : PermissionState.Denied;
    protected override Task PublishAsync(LocalNotification notification) =>
        PlatformServices.PublishNotificationAsync(notification.Id, notification.Title ?? "", notification.Body ?? "");
    protected override Task RemoveAsync(int? id) => PlatformServices.CancelNotificationAsync(id);
}
