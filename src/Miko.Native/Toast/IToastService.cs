namespace Miko.Native.Toast;

/// <summary>
/// Toast 提示。对应 Capacitor v8 的
/// <see href="https://ionicframework.com/docs/native/toast#api">Toast API</see>。
/// Android、iOS、HarmonyOS 和 Simulator 模拟。具体成员的支持范围取决于宿主和系统权限。
/// </summary>
public interface IToastService
{
    /// <summary>显示一条 Toast。</summary>
    Task ShowAsync(ToastOptions options);
}
