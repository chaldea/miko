using System.ComponentModel;
using System.Diagnostics;

namespace Miko.Windowing.Native;

internal static class DesktopCommand
{
    public static async Task<string> RunAsync(string command, IEnumerable<string> arguments,
        string? input = null, bool dialog = false, bool inheritsPipes = false)
    {
        var info = new ProcessStartInfo(command)
        {
            UseShellExecute = false, RedirectStandardOutput = !inheritsPipes,
            RedirectStandardError = !inheritsPipes, RedirectStandardInput = input != null
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        using var process = new Process { StartInfo = info };
        try { process.Start(); }
        catch (Win32Exception error) { throw new PlatformNotSupportedException($"Cannot start {command}.", error); }

        // X11 clipboard owners fork to serve paste requests. Their inherited pipes
        // would keep ReadToEndAsync waiting until another app replaced the clipboard.
        var output = inheritsPipes ? Task.FromResult("") : process.StandardOutput.ReadToEndAsync();
        var errors = inheritsPipes ? Task.FromResult("") : process.StandardError.ReadToEndAsync();
        if (input != null)
        {
            await process.StandardInput.WriteAsync(input);
            process.StandardInput.Close();
        }
        await process.WaitForExitAsync();
        var message = await errors;
        if (dialog && process.ExitCode == 1 && string.IsNullOrWhiteSpace(message))
            throw new OperationCanceledException();
        if (process.ExitCode != 0) throw new IOException($"{command} failed ({process.ExitCode}): {message}");
        return await output;
    }
}
