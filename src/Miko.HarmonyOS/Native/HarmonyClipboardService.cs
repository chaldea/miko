using Miko.Native;
using Miko.Native.Clipboard;
using OpenHarmony;

namespace Miko.HarmonyOS.Native;

internal sealed class HarmonyClipboardService : NativeServiceBase, IClipboardService
{
    public Task WriteAsync(ClipboardWriteOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.String == null && options.Image != null) return UnsupportedAsync();
        return PlatformServices.SetTextAsync(options.String ?? options.Url
            ?? throw new ArgumentException("Text or URL required.", nameof(options)));
    }

    public async Task<ClipboardReadResult> ReadAsync() => new(await PlatformServices.GetTextAsync(), "text/plain");
}
