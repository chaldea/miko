using Miko.Native;
using Miko.Native.Keyboard;
using OpenHarmony;

namespace Miko.HarmonyOS.Native;

internal sealed class HarmonyKeyboardService : NativeServiceBase, IKeyboardService
{
    public Task ShowAsync() => PlatformServices.SetKeyboardVisibleAsync(true);
    public Task HideAsync() => PlatformServices.SetKeyboardVisibleAsync(false);
    public Task SetAccessoryBarVisibleAsync(bool isVisible) => UnsupportedAsync();
    public Task SetScrollAsync(bool isDisabled) => UnsupportedAsync();
    public Task SetStyleAsync(KeyboardStyleOptions options) => UnsupportedAsync();
    public Task SetResizeModeAsync(KeyboardResizeOptions options) => UnsupportedAsync();
    public Task<KeyboardResizeOptions> GetResizeModeAsync() => UnsupportedAsync<KeyboardResizeOptions>();

    public event Action<KeyboardInfo>? OnKeyboardWillShow { add { } remove { } }
    public event Action<KeyboardInfo>? OnKeyboardDidShow { add { } remove { } }
    public event Action? OnKeyboardWillHide { add { } remove { } }
    public event Action? OnKeyboardDidHide { add { } remove { } }
}
