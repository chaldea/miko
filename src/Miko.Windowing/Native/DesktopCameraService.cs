using Miko.Native.Camera;
using Miko.Native.FilePicker;

namespace Miko.Windowing.Native;

internal sealed class DesktopCameraService : PickerCameraService
{
    public override async Task<MediaResults> ChooseFromGalleryAsync(ChooseFromGalleryOptions options)
    {
        string[] images = ["jpg", "jpeg", "png", "gif", "webp", "bmp", "heic"];
        string[] videos = ["mp4", "mov", "webm", "m4v", "avi", "mkv", "3gp"];
        var picker = new FilePickerOptions
        {
            AllowMultiple = options.AllowMultipleSelection,
            Extensions = options.MediaType switch
            {
                MediaTypeSelection.Photo => images,
                MediaTypeSelection.Video => videos,
                _ => [.. images, .. videos]
            }
        };
        var files = await new DesktopFilePickerService().PickAsync(picker);
        var limit = Limit(options);
        if (limit > 0 && files.Count > limit) throw new InvalidDataException($"Choose at most {limit} files.");
        return new(files.Select(file => LocalMedia(file.LocalPath!, options.IncludeMetadata)).ToArray());
    }
}
