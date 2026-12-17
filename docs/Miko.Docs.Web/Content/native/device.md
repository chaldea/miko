# DeviceService

Read the device model, operating system, battery status and preferred language.

Inject `IDeviceService` from `Miko.Native.Device`. See [Setup](./index.md#setup) for registration.

## Methods

### GetIdAsync

`Task<DeviceId> GetIdAsync()`

Read `Identifier`, an app- or vendor-scoped string that may change on reinstall. Avoid using it as an account key.

### GetInfoAsync

`Task<DeviceInfo> GetInfoAsync()`

Read the host and operating system details listed below.

### GetBatteryInfoAsync

`Task<BatteryInfo> GetBatteryInfoAsync()`

Read `BatteryLevel` as a fraction from 0 to 1 and `IsCharging` as a Boolean. Battery reporting depends on hardware and host support.

### GetLanguageCodeAsync

`Task<LanguageCode> GetLanguageCodeAsync()`

Read `Value` as a language code such as `en`.

### GetLanguageTagAsync

`Task<LanguageTag> GetLanguageTagAsync()`

Read `Value` as a BCP 47 tag such as `en-US` or `zh-Hans-CN`.

## DeviceInfo

| Fields | Meaning |
| --- | --- |
| `Name`, `Model`, `Manufacturer` | Device name, model and manufacturer as reported by the host. |
| `Platform` | `DevicePlatform.Ios`, `Android`, `Web` or `HarmonyOS`. Desktop also uses `Web`. |
| `OperatingSystem`, `OsVersion` | OS family and version string. The family can be `Ios`, `Android`, `Windows`, `Mac`, `HarmonyOS` or `Unknown`. |
| `IosVersion`, `AndroidSdkVersion` | Nullable iOS major version and Android API level. |
| `IsVirtual` | Whether the device is virtual. The Miko simulator reports true. |
| `MemUsed`, `WebViewVersion` | Reported memory usage in bytes and the host's rendering identifier. |

## Build a device summary

```csharp
using Miko.Native.Device;

public static class DeviceSummary
{
    public static async Task<string> DescribeAsync(IDeviceService device)
    {
        var info = await device.GetInfoAsync();
        var language = await device.GetLanguageTagAsync();
        var label = info.IsVirtual ? "Simulator" : info.Model;
        return $"{label} · {info.OperatingSystem} {info.OsVersion} · {language.Value}";
    }
}
```
