# FilePickerService

Let the user choose documents with the system picker. Call it directly from a user gesture on Web.

Inject `IFilePickerService` from `Miko.Native.FilePicker`. See [Setup](./index.md#setup) for registration.

## Methods

### PickAsync

`Task<IReadOnlyList<PickedFile>> PickAsync(FilePickerOptions? options = null)`

Select one file of any type by default. `AllowMultiple = true` permits multiple files. `Extensions` is a list of allowed suffixes. An empty list accepts all types.

## Filters and cancellation

`FilePickerOptions.GetExtensions()` lowercases, prefixes and deduplicates simple ASCII
alphanumeric extensions. `txt` and `.TXT` both become `.txt`. Wildcards, MIME types and
compound extensions such as `.tar.gz` raise `ArgumentException`.

Cancellation raises `OperationCanceledException`. A mismatched extension raises
`InvalidDataException` for the selection even if the native picker allowed it. Returning
several files in single-selection mode raises `IOException`. Validate the contents too.

## PickedFile

- `Name` is display text. `Size` is an optional byte count. `LocalPath` may be missing or point to a temporary copy.
- `OpenReadAsync()` returns a fresh `Stream`. Dispose each stream after reading. Browser streams require asynchronous reads and cannot seek.
- `PickedFile.FromPath(string path)` creates a descriptor for an existing local file. For durable storage, copy the selected data into [app storage](./filesystem.md) while access is valid.

Android uses the content resolver and needs [activity result forwarding](./index.md#platform-configuration).
iOS imports a copy and HarmonyOS imports up to 100 files into the app cache.

## Copy a selected text file into an open stream

```csharp
using Miko.Native.FilePicker;

public static class TextImport
{
    public static async Task<bool> TryCopyAsync(IFilePickerService picker, Stream target)
    {
        try
        {
            var files = await picker.PickAsync(new FilePickerOptions
            {
                Extensions = [".txt", ".md"]
            });
            await using var source = await files[0].OpenReadAsync();
            await source.CopyToAsync(target);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
```
