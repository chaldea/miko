# FilesystemService

Store app data, inspect entries and move files between supported directories. Use [FilePickerService](./file-picker.md) for user-selected documents.

Inject `IFilesystemService` from `Miko.Native.Filesystem`. See [Setup](./index.md#setup) for registration.

## Methods

### CheckPermissionsAsync

`Task<FilePermissionStatus> CheckPermissionsAsync()`

Read `PublicStorage` permission state.

### RequestPermissionsAsync

`Task<FilePermissionStatus> RequestPermissionsAsync()`

Request storage access and check the resulting `PublicStorage` state.

### ReadFileAsync

`Task<ReadFileResult> ReadFileAsync(ReadFileOptions options)`

Read from byte `Offset` (default 0) for `Length` bytes. A zero length reads to the end.

### ReadFileInChunksAsync

`Task<string> ReadFileInChunksAsync(ReadFileInChunksOptions options, Action<ReadFileResult?, Exception?> callback)`

Read `ChunkSize` bytes per callback (default 64 KiB in the shared implementation). The task returns a read ID.

### WriteFileAsync

`Task<WriteFileResult> WriteFileAsync(WriteFileOptions options)`

Create or overwrite a file. Set `Recursive` to create missing parent folders. Read the resulting `Uri`.

### AppendFileAsync

`Task AppendFileAsync(AppendFileOptions options)`

Append a payload, creating the file if needed. Its parent must exist.

### DeleteFileAsync

`Task DeleteFileAsync(DeleteFileOptions options)`

Delete the file at `Path`.

### MkdirAsync

`Task MkdirAsync(MkdirOptions options)`

Create the directory at `Path`. Set `Recursive` to create ancestors.

### RmdirAsync

`Task RmdirAsync(RmdirOptions options)`

Remove a directory. `Recursive = true` also deletes its contents.

### ReadDirectoryAsync

`Task<ReadDirectoryResult> ReadDirectoryAsync(ReadDirectoryOptions options)`

List immediate children in `Files`.

### GetUriAsync

`Task<GetUriResult> GetUriAsync(GetUriOptions options)`

Resolve `Path` to a full `Uri`.

### StatAsync

`Task<FileInfo> StatAsync(StatOptions options)`

Read one entry's metadata. Missing entries raise `FileNotFoundException`.

### RenameAsync

`Task RenameAsync(RenameOptions options)`

Move or rename `From` to `To`. `ToDirectory` defaults to the source `Directory`.

### CopyAsync

`Task<CopyResult> CopyAsync(CopyOptions options)`

Copy `From` to `To`, including directory contents. `ToDirectory` defaults to `Directory`. Read the new `Uri`.

### DownloadFileAsync

`Task<DownloadFileResult> DownloadFileAsync(DownloadFileOptions options)`

Obsolete. Fetch `Url` into `Path`. `Recursive` creates parents and `Progress` enables callbacks. Returns `Path` and optional `Blob`. Use a dedicated transfer client for new code.

## Events

### OnProgress

`event Action<ProgressStatus>? OnProgress`

An obsolete download with `Progress = true` reports `Url`, transferred `Bytes` and `ContentLength`.

## Paths and file entries

Pass a required `Path` (or `From` and `To` for moves and copies) and an optional
`Directory`. Use relative paths under a known root for portable code. Roots include
`Documents`, `Data`, `Library`, `Cache`, `External`, `ExternalStorage`, `ExternalCache`,
`LibraryNoCloud` and `Temporary`. Availability and default paths depend on the host.
Browser storage under `/miko` disappears on reload.

`FileInfo` contains `Name`, `Type` (`File` or `Directory`), byte `Size`, `Uri` and
nullable `CreationTime` and `ModifiedTime` in Unix milliseconds.

## Text, binary data and chunks

- For text, set `Encoding` to `Utf8`, `Ascii` or `Utf16` on both write and read. The `DataBase64` field then contains **plain text**.
- Omit `Encoding` to use Base64 strings. On write or append a `Data` stream takes precedence over `DataBase64`. `ReadFileResult` also allows an optional `Blob` stream.
- The chunk callback receives `(chunk, null)` for data, `(null, error)` on failure and `(null, null)` on successful completion. The shared reader decodes each chunk independently. For multibyte text spanning chunks, read binary chunks and use a stateful decoder.

## Save and read a UTF-8 draft

```csharp
using Miko.Native.Filesystem;
using Files = Miko.Native.Filesystem;

public static class Drafts
{
    public static async Task<string?> SaveAsync(IFilesystemService files, string draft)
    {
        const string path = "drafts/current.txt";
        await files.WriteFileAsync(new WriteFileOptions
        {
            Path = path,
            Directory = Files.Directory.Data,
            Encoding = Files.Encoding.Utf8,
            DataBase64 = draft,
            Recursive = true
        });
        var result = await files.ReadFileAsync(new ReadFileOptions
        {
            Path = path,
            Directory = Files.Directory.Data,
            Encoding = Files.Encoding.Utf8
        });
        return result.DataBase64;
    }
}
```
