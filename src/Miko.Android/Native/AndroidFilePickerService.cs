using Android.Content;
using Android.Webkit;
using Miko.Native;
using Miko.Native.FilePicker;

namespace Miko.Android.Native;

internal sealed class AndroidFilePickerService(INativeHostContext context) : FilePickerServiceBase
{
    protected override async Task<IReadOnlyList<PickedFile>> SelectAsync(bool multiple, string[] extensions)
    {
        var host = context.RequireHost<AndroidNativeHost>();
        var activity = host.RequireActivity();
        var resolver = activity.ContentResolver!;
        using var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        intent.PutExtra(Intent.ExtraAllowMultiple, multiple);
        var types = extensions.Select(x => MimeTypeMap.Singleton!.GetMimeTypeFromExtension(x[1..])).ToArray();
        if (types.Length > 0 && types.All(t => t != null))
            intent.PutExtra(Intent.ExtraMimeTypes, types!);

        var (code, task) = host.ActivityResults.Register();
        try { activity.StartActivityForResult(intent, code); }
        catch { host.ActivityResults.Cancel(code); throw; }
        var result = await task;
        if (!result.IsOk) throw new OperationCanceledException();

        var files = new List<PickedFile>();
        if (result.Data?.ClipData is { } clip)
        {
            for (var i = 0; i < clip.ItemCount; i++) Add(clip.GetItemAt(i)?.Uri);
        }
        else Add(result.Data?.Data);
        return files;

        void Add(global::Android.Net.Uri? uri)
        {
            if (uri == null) throw new IOException("Document provider returned no URI.");
            using var cursor = resolver.Query(uri, ["_display_name", "_size"], null, null, null);
            string? name = null;
            long? size = null;
            if (cursor?.MoveToFirst() == true)
            {
                var n = cursor.GetColumnIndex("_display_name");
                var s = cursor.GetColumnIndex("_size");
                if (n >= 0) name = cursor.GetString(n);
                if (s >= 0 && !cursor.IsNull(s)) size = cursor.GetLong(s);
            }
            files.Add(new(name ?? uri.LastPathSegment ?? "document", size, () =>
                Task.Run(() => resolver.OpenInputStream(uri) ?? throw new IOException("Cannot read document."))));
        }
    }
}
