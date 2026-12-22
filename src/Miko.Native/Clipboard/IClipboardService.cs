namespace Miko.Native.Clipboard;

/// <summary>
/// 系统剪贴板。对应 Capacitor v8 的
/// <see href="https://ionicframework.com/docs/v8/native/clipboard#api">Clipboard API</see>。
/// Android、iOS、Desktop、Browser、HarmonyOS、Simulator。具体成员的支持范围取决于宿主和系统权限。
/// </summary>
public interface IClipboardService
{
    /// <summary>写入文本、图片 Data URL 或 URL。</summary>
    Task WriteAsync(ClipboardWriteOptions options);

    /// <summary>读取剪贴板内容。</summary>
    Task<ClipboardReadResult> ReadAsync();
}
