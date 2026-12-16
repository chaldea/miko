namespace Miko.Native.Filesystem;

/// <summary>System.IO operations for hosts that have unrestricted access to their own data directory.</summary>
#pragma warning disable CS0618
public abstract class SandboxFilesystemService(Func<string, Directory?, string> resolve) : NativeServiceBase, IFilesystemService
{
    private readonly NativeFileOperations _ops = new(resolve);

    public Task<FilePermissionStatus> CheckPermissionsAsync()
        => Task.FromResult(new FilePermissionStatus(PermissionState.Granted));

    public Task<FilePermissionStatus> RequestPermissionsAsync()
        => Task.FromResult(new FilePermissionStatus(PermissionState.Granted));

    public Task<ReadFileResult> ReadFileAsync(ReadFileOptions options) => _ops.ReadFileAsync(options);

    public Task<string> ReadFileInChunksAsync(
        ReadFileInChunksOptions options,
        Action<ReadFileResult?, Exception?> callback)
        => _ops.ReadFileInChunksAsync(options, callback);

    public Task<WriteFileResult> WriteFileAsync(WriteFileOptions options) => _ops.WriteFileAsync(options);
    public Task AppendFileAsync(AppendFileOptions options) => _ops.AppendFileAsync(options);
    public Task DeleteFileAsync(DeleteFileOptions options) => _ops.DeleteFileAsync(options);
    public Task MkdirAsync(MkdirOptions options) => _ops.MkdirAsync(options);
    public Task RmdirAsync(RmdirOptions options) => _ops.RmdirAsync(options);
    public Task<ReadDirectoryResult> ReadDirectoryAsync(ReadDirectoryOptions options) => _ops.ReadDirectoryAsync(options);
    public Task<GetUriResult> GetUriAsync(GetUriOptions options) => _ops.GetUriAsync(options);
    public Task<FileInfo> StatAsync(StatOptions options) => _ops.StatAsync(options);
    public Task RenameAsync(RenameOptions options) => _ops.RenameAsync(options);
    public Task<CopyResult> CopyAsync(CopyOptions options) => _ops.CopyAsync(options);

    public Task<DownloadFileResult> DownloadFileAsync(DownloadFileOptions options)
        => _ops.DownloadFileAsync(options, status => OnProgress?.Invoke(status));

    public event Action<ProgressStatus>? OnProgress;
}
#pragma warning restore CS0618
