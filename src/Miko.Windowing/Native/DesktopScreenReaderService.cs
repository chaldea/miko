using System.Runtime.InteropServices;
using Miko.Native;
using Miko.Native.ScreenReader;

namespace Miko.Windowing.Native;

/// <summary>Windows reader detection and platform text-to-speech commands.</summary>
internal sealed class DesktopScreenReaderService : NativeServiceBase, IScreenReaderService
{
    private const uint SPI_GETSCREENREADER = 0x0046;

    public Task<ScreenReaderState> IsEnabledAsync()
    {
        if (!System.OperatingSystem.IsWindows()) throw Unsupported();

        if (!SystemParametersInfo(SPI_GETSCREENREADER, 0, out var enabled, 0))
            throw new InvalidOperationException("SystemParametersInfo(SPI_GETSCREENREADER) failed.");

        return Task.FromResult(new ScreenReaderState(enabled));
    }

    public Task SpeakAsync(SpeakOptions options)
    {
        if (options.Language != null) return UnsupportedAsync();
        if (OperatingSystem.IsMacOS()) return DesktopCommand.RunAsync("/usr/bin/say", [], options.Value);
        if (OperatingSystem.IsLinux()) return DesktopCommand.RunAsync("spd-say", ["--pipe-mode", "--wait"], options.Value);
        if (OperatingSystem.IsWindows())
            return DesktopCommand.RunAsync("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command",
                "[Console]::InputEncoding = [Text.Encoding]::UTF8; Add-Type -AssemblyName System.Speech; " +
                "$voice = New-Object System.Speech.Synthesis.SpeechSynthesizer; $voice.Speak([Console]::In.ReadToEnd())"], options.Value);
        return UnsupportedAsync();
    }

    /// <summary>Windows 以 <c>WM_SETTINGCHANGE</c> 广播该变化，桌面宿主未监听窗口消息，故不触发。</summary>
    public event Action<ScreenReaderState>? OnStateChange { add { } remove { } }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(
        uint uiAction,
        uint uiParam,
        [MarshalAs(UnmanagedType.Bool)] out bool pvParam,
        uint fWinIni);
}
