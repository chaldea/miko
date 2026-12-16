using Miko.Native;
using Miko.Native.Clipboard;
using OpenHarmony;

namespace Miko.HarmonyOS.Native;

internal sealed class HarmonyClipboardService : NativeServiceBase, IClipboardService
{
    public Task WriteAsync(ClipboardWriteOptions options) => options.Image != null ? UnsupportedAsync() :
        PlatformServices.SetTextAsync(options.String ?? options.Url ?? throw new ArgumentException("Text required."));
    public async Task<ClipboardReadResult> ReadAsync() => new(await PlatformServices.GetTextAsync(), "text/plain");
}
