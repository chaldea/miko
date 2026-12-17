using Miko.Native.ScreenReader;
using OpenHarmony;

namespace Miko.HarmonyOS.Native;

internal sealed class HarmonyScreenReaderService : IScreenReaderService
{
    public async Task<ScreenReaderState> IsEnabledAsync() => new(await PlatformServices.IsScreenReaderOpenAsync());
    public Task SpeakAsync(SpeakOptions options) => PlatformServices.AnnounceAsync(options.Value);
    public event Action<ScreenReaderState>? OnStateChange { add { } remove { } }
}
