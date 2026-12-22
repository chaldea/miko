using System.Runtime.InteropServices.JavaScript;
using Miko.Native;
using Miko.Native.Camera;
using Miko.Native.FilePicker;
using Miko.Native.Filesystem;
using Directory = Miko.Native.Filesystem.Directory;

namespace Miko.Browser.Native;

// WebAssembly's private, in-memory filesystem. The picker is the separate import boundary.
internal sealed class BrowserFilesystemService() : SandboxFilesystemService(Resolve)
{
    internal static string Resolve(string path, Directory? directory)
    {
        var root = "/miko/" + (directory ?? Directory.Data);
        if (directory == null && path.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            path = new Uri(path).LocalPath;
        var full = Path.GetFullPath(path, root);
        var boundary = directory == null ? "/miko/" : root + "/";
        if (!full.StartsWith(boundary, StringComparison.Ordinal) && full != root)
            throw new UnauthorizedAccessException("Path outside the browser application directory.");
        System.IO.Directory.CreateDirectory(root);
        return full;
    }
}

internal sealed class BrowserFilePickerService : FilePickerServiceBase
{
    protected override async Task<IReadOnlyList<PickedFile>> SelectAsync(bool multiple, string[] extensions)
    {
        var files = await SelectFiles(multiple, string.Join(",", extensions), "");
        return files.Select(file => new PickedFile(file.GetPropertyAsString("name")!,
            (long)file.GetPropertyAsDouble("size"), () => Task.FromResult<Stream>(new BrowserFileStream(file)))).ToArray();
    }

    internal static async Task<JSObject[]> SelectFiles(bool multiple, string accept, string capture)
    {
        using var list = await BrowserNativeInterop.SelectFiles(multiple, accept, capture);
        if (list.HasProperty("error"))
        {
            if (list.GetPropertyAsString("error") == "denied")
                throw new UnauthorizedAccessException("Open the picker from a user gesture.");
            throw new PlatformNotSupportedException("File selection is unavailable.");
        }
        var count = list.GetPropertyAsInt32("length");
        if (count == 0) throw new OperationCanceledException();
        return Enumerable.Range(0, count).Select(i => list.GetPropertyAsJSObject(i.ToString())!).ToArray();
    }

    // Read slices on demand. Synchronous waits on the browser thread would deadlock.
    private sealed class BrowserFileStream(JSObject file) : Stream
    {
        private long _offset;
        private bool _closed;
        public override long Length { get; } = (long)file.GetPropertyAsDouble("size");
        public override long Position { get => _offset; set => throw new NotSupportedException(); }
        public override bool CanRead => !_closed;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("Use ReadAsync.");
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token)
            => ReadAsync(buffer.AsMemory(offset, count), token).AsTask();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            token.ThrowIfCancellationRequested();
            if (_offset >= Length || buffer.Length == 0) return 0;
            using var bytes = await BrowserNativeInterop.FileSlice(file, _offset, Math.Min(65536, buffer.Length));
            token.ThrowIfCancellationRequested();
            var data = BrowserNativeInterop.CopyBytes(bytes);
            data.CopyTo(buffer);
            _offset += data.Length;
            return data.Length;
        }

        protected override void Dispose(bool disposing) { _closed = true; base.Dispose(disposing); }
    }
}

internal sealed class BrowserCameraService : PickerCameraService, IDisposable
{
    private readonly List<string> _urls = [];
    private bool _disposed;

    public override async Task<MediaResult> TakePhotoAsync(TakePhotoOptions options) =>
        (await Pick("image/*", options.CameraDirection == CameraDirection.Front ? "user" : "environment", 1, options.IncludeMetadata)).Results[0];

    public override async Task<MediaResult> RecordVideoAsync(RecordVideoOptions options) =>
        (await Pick("video/*", "environment", 1, options.IncludeMetadata)).Results[0];

    public override Task<MediaResults> ChooseFromGalleryAsync(ChooseFromGalleryOptions options) =>
        Pick(options.MediaType switch
        {
            MediaTypeSelection.Photo => "image/*",
            MediaTypeSelection.Video => "video/*",
            _ => "image/*,video/*"
        }, "", Limit(options), options.IncludeMetadata);

    private async Task<MediaResults> Pick(string accept, string capture, int limit, bool metadata)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var files = await BrowserFilePickerService.SelectFiles(limit != 1, accept, capture);
        var created = new List<string>();
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (limit > 0 && files.Length > limit) throw new InvalidDataException($"Choose at most {limit} files.");
            var results = new List<MediaResult>();
            foreach (var file in files)
            {
                var type = file.GetPropertyAsString("type") ?? "";
                var kind = type.StartsWith("video/") ? MediaType.Video : MediaType.Photo;
                if (!type.StartsWith("video/") && !type.StartsWith("image/") ||
                    !accept.Contains(kind == MediaType.Video ? "video/*" : "image/*"))
                    throw new InvalidDataException("Unexpected media type.");
                var url = BrowserNativeInterop.MediaUrl(file);
                created.Add(url);
                results.Add(new(kind, url, "", false, url,
                    metadata ? new((long)file.GetPropertyAsDouble("size"), null, type, "") : null));
            }
            _urls.AddRange(created);
            return new(results);
        }
        catch
        {
            foreach (var url in created) BrowserNativeInterop.ReleaseMedia(url);
            throw;
        }
        finally { foreach (var file in files) file.Dispose(); }
    }

    public override Task<CameraPermissionStatus> CheckPermissionsAsync() => Permissions(false);
    public override Task<CameraPermissionStatus> RequestPermissionsAsync(CameraPluginPermissions? permissions = null)
    {
        var names = permissions?.Permissions;
        if (names?.Any(name => name is not ("camera" or "photos")) == true)
            throw new ArgumentException("Expected camera or photos.", nameof(permissions));
        // Choosing files is a user gesture, never a reason to open a camera stream.
        return Permissions(names is not { Count: > 0 } || names.Contains("camera"));
    }
    private async Task<CameraPermissionStatus> Permissions(bool request)
    {
        var status = await BrowserNativeInterop.CameraPermission(request);
        if (status == "unsupported") throw Unsupported();
        return new(BrowserJsonContext.ToPermissionState(status), PermissionState.Prompt);
    }
    public void Dispose()
    {
        _disposed = true;
        foreach (var url in _urls) BrowserNativeInterop.ReleaseMedia(url);
        _urls.Clear();
    }
}
