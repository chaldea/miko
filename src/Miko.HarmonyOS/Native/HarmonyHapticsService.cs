using Miko.Native.Haptics;
using OpenHarmony;

namespace Miko.HarmonyOS.Native;

internal sealed class HarmonyHapticsService : IHapticsService
{
    public Task ImpactAsync(ImpactOptions? options = null) =>
        PlatformServices.VibrateAsync(options?.Style switch { ImpactStyle.Light => 10, ImpactStyle.Heavy => 50, _ => 25 });
    public Task NotificationAsync(NotificationOptions? options = null) =>
        PlatformServices.VibrateAsync(options?.Type switch { NotificationType.Error => 200, NotificationType.Warning => 120, _ => 60 });
    public Task VibrateAsync(VibrateOptions? options = null) => PlatformServices.VibrateAsync(options?.Duration ?? 300);
    public Task SelectionStartAsync() => Task.CompletedTask;
    public Task SelectionChangedAsync() => PlatformServices.VibrateAsync(10);
    public Task SelectionEndAsync() => Task.CompletedTask;
}
