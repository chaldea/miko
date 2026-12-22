namespace Miko.Native.FilePicker;

/// <summary>Opens the system document picker. User cancellation throws OperationCanceledException.</summary>
public interface IFilePickerService
{
    Task<IReadOnlyList<PickedFile>> PickAsync(FilePickerOptions? options = null);
}

public sealed record FilePickerOptions
{
    public bool AllowMultiple { get; init; }

    /// <summary>File extensions, e.g. [".pdf", ".txt"]. Empty accepts all files.</summary>
    public IReadOnlyList<string> Extensions { get; init; } = [];

    public string[] GetExtensions()
    {
        ArgumentNullException.ThrowIfNull(Extensions);
        var result = new List<string>();
        foreach (var value in Extensions)
        {
            ArgumentException.ThrowIfNullOrEmpty(value);
            var ext = value.StartsWith('.') ? value[1..] : value;
            if (ext.Length == 0 || !ext.All(char.IsAsciiLetterOrDigit))
                throw new ArgumentException("Expected a simple file extension.", nameof(Extensions));
            result.Add("." + ext.ToLowerInvariant());
        }
        return result.Distinct().ToArray();
    }
}

/// <summary>A user-selected document. Open a fresh stream for each read and dispose it afterwards.
/// Name is display-only and must not be trusted as a local path.</summary>
public sealed class PickedFile(string name, long? size, Func<Task<Stream>> openRead)
{
    public string Name { get; } = name;
    /// <summary>Optional path to a local file or temporary import. Prefer OpenReadAsync for portable code.</summary>
    public string? LocalPath { get; private init; }
    public long? Size { get; } = size;
    public Task<Stream> OpenReadAsync() => openRead();

    public static PickedFile FromPath(string path)
    {
        var file = new FileInfo(path);
        return new(file.Name, file.Length, () => Task.FromResult<Stream>(file.OpenRead())) { LocalPath = file.FullName };
    }
}

/// <summary>Normalizes filters and applies them even when the native dialog only offers MIME hints.</summary>
public abstract class FilePickerServiceBase : NativeServiceBase, IFilePickerService
{
    public async Task<IReadOnlyList<PickedFile>> PickAsync(FilePickerOptions? options = null)
    {
        options ??= new();
        var extensions = options.GetExtensions();
        var files = await SelectAsync(options.AllowMultiple, extensions);
        if (files.Count == 0) throw new OperationCanceledException();
        if (!options.AllowMultiple && files.Count > 1) throw new IOException("Expected a single file.");
        foreach (var file in files)
            if (extensions.Length > 0 && !extensions.Contains(Path.GetExtension(file.Name), StringComparer.OrdinalIgnoreCase))
                throw new InvalidDataException("The selected file does not match the requested extensions.");
        return files;
    }

    protected abstract Task<IReadOnlyList<PickedFile>> SelectAsync(bool multiple, string[] extensions);
}

public sealed class NullFilePickerService : NativeServiceBase, IFilePickerService
{
    public Task<IReadOnlyList<PickedFile>> PickAsync(FilePickerOptions? options = null)
        => UnsupportedAsync<IReadOnlyList<PickedFile>>();
}
