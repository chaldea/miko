using Miko.Native;
using Miko.Native.Browser;
using OpenHarmony;

namespace Miko.HarmonyOS.Native;

internal sealed class HarmonyBrowserService : NativeServiceBase, IBrowserService
{
    public Task OpenAsync(OpenOptions options) => PlatformServices.OpenLinkAsync(new Uri(options.Url, UriKind.Absolute));
    public Task CloseAsync() => UnsupportedAsync();
    public event Action? OnBrowserFinished { add { } remove { } }
    public event Action? OnBrowserPageLoaded { add { } remove { } }
}
