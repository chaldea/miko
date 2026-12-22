using Miko.Native.Camera;
using OpenHarmony;

namespace Miko.HarmonyOS.Native;

internal sealed class HarmonyCameraService : PickerCameraService
{
    public override async Task<MediaResult> TakePhotoAsync(TakePhotoOptions options) =>
        LocalMedia(await PlatformServices.CaptureAsync(false, options.CameraDirection == CameraDirection.Front), options.IncludeMetadata);

    public override async Task<MediaResult> RecordVideoAsync(RecordVideoOptions options) =>
        LocalMedia(await PlatformServices.CaptureAsync(true, false), options.IncludeMetadata);

    public override async Task<MediaResults> ChooseFromGalleryAsync(ChooseFromGalleryOptions options)
    {
        var limit = Limit(options);
        var paths = await PlatformServices.SelectMediaAsync(options.MediaType.ToString().ToLowerInvariant(),
            limit == 0 ? 100 : limit);
        if (paths.Length == 0) throw new OperationCanceledException();
        return new(paths.Select(x => LocalMedia(x, options.IncludeMetadata)).ToArray());
    }
}
