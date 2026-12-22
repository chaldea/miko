namespace Miko.Native;

/// <summary>
/// 原生订阅句柄。服务事件通过 -= 退订，定位监听通过 ClearWatchAsync 解除。
/// <para>
/// 接口层以 C# <c>event</c> 暴露 <c>On...</c> 通知，底层原生订阅可实现本接口：
/// 调用 <see cref="RemoveAsync"/> 后必须真正退掉原生回调，否则页面反复进出会重复订阅并泄漏
/// （见 <c>issues/feat-platform.md</c> 平台实现要求第 2 条）。
/// </para>
/// </summary>
public interface INativeListener
{
    /// <summary>解除该订阅。重复调用应当是幂等的。</summary>
    Task RemoveAsync();
}

/// <summary>
/// 以委托退订的 <see cref="INativeListener"/> 实现，供平台实现复用。
/// 退订委托只会被执行一次，重复调用 <see cref="RemoveAsync"/> 返回同一任务，包括失败结果。
/// </summary>
public sealed class DelegateNativeListener : INativeListener
{
    private readonly Lazy<Task> _removal;

    public DelegateNativeListener(Func<Task> remove)
    {
        ArgumentNullException.ThrowIfNull(remove);
        _removal = new(async () => await remove().ConfigureAwait(false));
    }

    public DelegateNativeListener(Action remove)
        : this(() => { remove(); return Task.CompletedTask; })
    {
        ArgumentNullException.ThrowIfNull(remove);
    }

    /// <summary>Whether removal has been requested. Await RemoveAsync for completion.</summary>
    public bool IsRemoved => _removal.IsValueCreated;

    /// <summary>All callers observe the same cleanup, including any failure.</summary>
    public Task RemoveAsync() => _removal.Value;
}
