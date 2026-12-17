using Miko.Native.Toast;
using OpenHarmony;

namespace Miko.HarmonyOS.Native;

internal sealed class HarmonyToastService : IToastService
{
    public Task ShowAsync(ToastOptions options) =>
        PlatformServices.ShowToastAsync(options.Text, options.Duration == ToastDuration.Long ? 3500 : 2000);
}
