namespace Miko.Native.Camera;

/// <summary>Shared adapter for hosts using an OS media picker without photo editing or iOS library access.</summary>
public abstract class PickerCameraService : NativeServiceBase, ICameraService
{
    public abstract Task<MediaResults> ChooseFromGalleryAsync(ChooseFromGalleryOptions options);
    public virtual Task<MediaResult> TakePhotoAsync(TakePhotoOptions options) => UnsupportedAsync<MediaResult>();
    public virtual Task<MediaResult> RecordVideoAsync(RecordVideoOptions options) => UnsupportedAsync<MediaResult>();
    public virtual Task PlayVideoAsync(PlayVideoOptions options) => UnsupportedAsync();
    public Task<EditPhotoResult> EditPhotoAsync(EditPhotoOptions options) => UnsupportedAsync<EditPhotoResult>();
    public virtual Task<MediaResult> EditUriPhotoAsync(EditUriPhotoOptions options) => UnsupportedAsync<MediaResult>();
    public Task<GalleryPhotos> PickLimitedLibraryPhotosAsync() => UnsupportedAsync<GalleryPhotos>();
    public Task<GalleryPhotos> GetLimitedLibraryPhotosAsync() => UnsupportedAsync<GalleryPhotos>();
    public virtual Task<CameraPermissionStatus> CheckPermissionsAsync() => UnsupportedAsync<CameraPermissionStatus>();
    public virtual Task<CameraPermissionStatus> RequestPermissionsAsync(CameraPluginPermissions? permissions = null)
        => UnsupportedAsync<CameraPermissionStatus>();

    protected static int Limit(ChooseFromGalleryOptions options) =>
        !options.AllowMultipleSelection ? 1 : options.Limit is > 0 ? options.Limit.Value : 0;

    protected static MediaResult LocalMedia(string path, bool metadata)
    {
        var file = new FileInfo(path);
        var extension = file.Extension.TrimStart('.').ToLowerInvariant();
        var video = extension is "mp4" or "mov" or "webm" or "m4v" or "avi" or "mkv" or "3gp";
        return new(video ? MediaType.Video : MediaType.Photo, new Uri(file.FullName).AbsoluteUri, "", false, path,
            metadata ? new(file.Length, null, extension, "", file.CreationTimeUtc) : null);
    }
}
