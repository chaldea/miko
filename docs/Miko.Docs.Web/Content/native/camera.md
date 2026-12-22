# CameraService

Capture photos and videos or let the user choose existing media. For arbitrary files, use [FilePickerService](./file-picker.md).

Inject `ICameraService` from `Miko.Native.Camera`. See [Setup](./index.md#setup) for registration.

## Methods

### TakePhotoAsync

`Task<MediaResult> TakePhotoAsync(TakePhotoOptions options)`

Capture one image using the requested camera and output settings.

### RecordVideoAsync

`Task<MediaResult> RecordVideoAsync(RecordVideoOptions options)`

Record a clip. `SaveToGallery` and `IncludeMetadata` default to false. `IsPersistent` defaults to true and requests a durable file.

### PlayVideoAsync

`Task PlayVideoAsync(PlayVideoOptions options)`

Play the required `Uri` in a host player.

### ChooseFromGalleryAsync

`Task<MediaResults> ChooseFromGalleryAsync(ChooseFromGalleryOptions options)`

Select media. Iterate `Results` even for a single selection.

### EditPhotoAsync

`Task<EditPhotoResult> EditPhotoAsync(EditPhotoOptions options)`

Pass `InputImage` and read `OutputImage` as Base64 strings. This operation is unavailable on the built-in mobile camera hosts.

### EditUriPhotoAsync

`Task<MediaResult> EditUriPhotoAsync(EditUriPhotoOptions options)`

Edit a required `Uri` with optional `SaveToGallery` and `IncludeMetadata`. Android can launch an external editor.

### PickLimitedLibraryPhotosAsync

`Task<GalleryPhotos> PickLimitedLibraryPhotosAsync()`

On iOS 15+, wait for the limited library picker to close and return the visible photos. Full access returns the current photos directly. Request photo access first.

### GetLimitedLibraryPhotosAsync

`Task<GalleryPhotos> GetLimitedLibraryPhotosAsync()`

Read the accessible subset of the iOS photo library.

### CheckPermissionsAsync

`Task<CameraPermissionStatus> CheckPermissionsAsync()`

Read `Camera` and `Photos` permission states separately.

### RequestPermissionsAsync

`Task<CameraPermissionStatus> RequestPermissionsAsync(CameraPluginPermissions? permissions = null)`

Set `Permissions` to a list containing `"camera"` or `"photos"`. Omitting the filter requests all applicable permissions.

## Photo and gallery options

| Setting | Meaning |
| --- | --- |
| `Quality`, `TargetWidth`, `TargetHeight` | Quality ranges from 0 to 100 (default 100). Optional target dimensions are in pixels. |
| `CorrectOrientation`, `IncludeMetadata` | Request EXIF orientation correction (default true) and metadata (default false). |
| `Editable` | `PhotoEditMode.No` by default, or request `InApp` or `External` editing. |
| `PresentationStyle`, `WebUseInput` | Request `Fullscreen` or `Popover` presentation on iOS, or a file input on Web. |
| `TakePhotoOptions` only | `CameraDirection` is `Rear` (default) or `Front`. `EncodingType` is `Jpeg` (default) or `Png`. `SaveToGallery` defaults to false. |
| `ChooseFromGalleryOptions` only | `MediaType` accepts `Photo` (default), `Video` or `All`. Set `AllowMultipleSelection` and a positive `Limit` to cap multi-selection. iOS currently supports single selection. |

## Results and availability

`MediaResult.Type` identifies a photo or video. Use `WebPath` for display when present,
`Uri` for the native resource and `Saved` to check gallery persistence. `Thumbnail` can
be empty. Optional `Metadata` includes `Size` in bytes, `Duration` in seconds for video,
`Format`, `Resolution`, and optional `CreationDate` and `Exif`. `GalleryPhotos.Photos`
contains `GalleryPhoto` entries with `Path`, `WebPath`, `Format`, optional `Base64String` and `Exif`.

Follow the [platform configuration](./index.md#platform-configuration) before capture.
OS pickers may ignore transformation settings. Browser blob URLs are temporary.
Requesting only `photos` in the browser never opens a camera stream. On Android, the
system camera can return only a Base64 `Thumbnail` without a URI. The standard intent
does not confirm gallery persistence. On iOS, photo capture waits for the album save
callback when requested. Video capture does not confirm a gallery save on either
platform. Check `Saved` before reporting that a photo or video was saved.
Browser and HarmonyOS lack editing and native playback. A user dismissing the picker
can raise `OperationCanceledException`.

## Choose a profile photo

```csharp
using Miko.Native.Camera;

public static class ProfilePhoto
{
    public static async Task<string?> ChooseAsync(ICameraService camera)
    {
        try
        {
            var selection = await camera.ChooseFromGalleryAsync(
                new ChooseFromGalleryOptions { MediaType = MediaTypeSelection.Photo });
            var photo = selection.Results.FirstOrDefault();
            return photo?.WebPath ?? photo?.Uri;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }
}
```
