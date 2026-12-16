using Miko.Native.FilePicker;
using OpenHarmony;

namespace Miko.HarmonyOS.Native;

internal sealed class HarmonyFilePickerService : FilePickerServiceBase
{
    protected override async Task<IReadOnlyList<PickedFile>> SelectAsync(bool multiple, string[] extensions)
    {
        var paths = await new DocumentViewPicker().SelectAsync(multiple, extensions);
        return paths.Select(PickedFile.FromPath).ToArray();
    }
}
