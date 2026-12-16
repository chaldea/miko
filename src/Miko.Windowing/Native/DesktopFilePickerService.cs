using System.Runtime.InteropServices;
using Miko.Native.FilePicker;

namespace Miko.Windowing.Native;

internal sealed class DesktopFilePickerService : FilePickerServiceBase
{
    protected override async Task<IReadOnlyList<PickedFile>> SelectAsync(bool multiple, string[] extensions)
    {
        string[] paths;
        if (OperatingSystem.IsWindows())
        {
            var completion = new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() =>
            {
                try { completion.SetResult(SelectWindows(multiple, extensions)); }
                catch (Exception error) { completion.SetException(error); }
            }) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            paths = await completion.Task;
        }
        else if (OperatingSystem.IsMacOS())
        {
            var count = multiple ? "with" : "without";
            var selection = multiple ? "files" : "{files}";
            var script = $$"""
                on run filters
                  try
                    if filters is {} then
                      set files to choose file {{count}} multiple selections allowed
                    else
                      set files to choose file of type filters {{count}} multiple selections allowed
                    end if
                    set output to ""
                    repeat with f in {{selection}}
                      set output to output & POSIX path of f & (ASCII character 31)
                    end repeat
                    return output
                  on error number -128
                    return ""
                  end try
                end run
                """;
            var output = await DesktopCommand.RunAsync("/usr/bin/osascript",
                ["-e", script, .. extensions.Select(e => e[1..])]);
            paths = output.TrimEnd('\n').Split('\x1f', StringSplitOptions.RemoveEmptyEntries);
        }
        else if (OperatingSystem.IsLinux())
        {
            List<string> args = ["--file-selection"];
            if (multiple) args.AddRange(["--multiple", "--separator=\x1f"]);
            if (extensions.Length > 0)
                args.Add("--file-filter=" + string.Join(" ", extensions.Select(x => "*" + x)));
            var output = await DesktopCommand.RunAsync("zenity", args, dialog: true);
            paths = output.TrimEnd('\n').Split('\x1f', StringSplitOptions.RemoveEmptyEntries);
        }
        else throw Unsupported();

        return paths.Select(PickedFile.FromPath).ToArray();
    }

    private static unsafe string[] SelectWindows(bool multiple, string[] extensions)
    {
        const int capacity = 65536;
        var buffer = new char[capacity];
        var pattern = extensions.Length == 0 ? "*.*" : string.Join(";", extensions.Select(x => "*" + x));
        fixed (char* files = buffer, filter = $"Files ({pattern})\0{pattern}\0\0")
        {
            var dialog = new OpenFileName
            {
                Size = sizeof(OpenFileName), File = files, MaxFile = capacity, Filter = filter,
                // EXPLORER | FILEMUSTEXIST | PATHMUSTEXIST | NOCHANGEDIR | HIDEREADONLY
                Flags = 0x8180C | (multiple ? 0x200 : 0)
            };
            if (!GetOpenFileNameW(ref dialog))
            {
                var error = CommDlgExtendedError();
                if (error == 0) return [];
                throw new IOException($"GetOpenFileName failed (0x{error:X}).");
            }
        }
        var parts = new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length <= 1 ? parts : parts.Skip(1).Select(x => Path.Combine(parts[0], x)).ToArray();
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct OpenFileName
    {
        public int Size;
        public nint Owner, Instance;
        public char* Filter;
        public nint CustomFilter;
        public int MaxCustomFilter, FilterIndex;
        public char* File;
        public int MaxFile;
        public nint FileTitle;
        public int MaxFileTitle;
        public nint InitialDirectory, Title;
        public int Flags;
        public ushort FileOffset, FileExtension;
        public nint DefaultExtension, Data, Hook, Template, Reserved;
        public int ReservedValue, FlagsEx;
    }

    [DllImport("comdlg32.dll", ExactSpelling = true)]
    private static extern bool GetOpenFileNameW(ref OpenFileName dialog);

    [DllImport("comdlg32.dll")]
    private static extern int CommDlgExtendedError();
}
