using Miko.Native;
using Miko.Native.Device;
using OpenHarmony;

namespace Miko.HarmonyOS.Native;

internal sealed class HarmonyDeviceService : NativeServiceBase, IDeviceService
{
    private readonly Lazy<Task<DeviceId>> _id = new(ReadIdAsync);
    public Task<DeviceId> GetIdAsync() => _id.Value;

    private static async Task<DeviceId> ReadIdAsync()
    {
        var path = Path.Combine((await PlatformServices.GetDirectoriesAsync()).Files, ".miko-id");
        if (!File.Exists(path)) await File.WriteAllTextAsync(path, Guid.NewGuid().ToString("N"));
        return new(await File.ReadAllTextAsync(path));
    }

    public async Task<DeviceInfo> GetInfoAsync()
    {
        var device = await PlatformServices.GetDeviceAsync();
        return new(device.Model, device.Model, DevicePlatform.HarmonyOS, Miko.Native.Device.OperatingSystem.HarmonyOS,
            device.Version, null, null, device.Brand, device.IsEmulator, GC.GetTotalMemory(false), "");
    }
    public async Task<BatteryInfo> GetBatteryInfoAsync()
    {
        var status = await PlatformServices.GetBatteryAsync();
        if (status.Level is < 0 or > 1) throw new InvalidOperationException("Battery level is unavailable.");
        return new(status.Level, status.Charging);
    }
    public async Task<LanguageCode> GetLanguageCodeAsync() => new((await PlatformServices.GetLanguageAsync()).Split('-')[0]);
    public async Task<LanguageTag> GetLanguageTagAsync() => new(await PlatformServices.GetLanguageAsync());
}
