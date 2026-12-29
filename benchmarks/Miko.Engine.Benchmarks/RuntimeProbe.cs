using System.Runtime;
using System.Runtime.CompilerServices;

// Sample outside timed loops. JIT CPU time can overlap rendering on background threads.
internal readonly record struct RuntimeProbe(long Allocated, int Gen0, int Gen1, int Gen2,
    TimeSpan Paused, long Methods, TimeSpan Jit, TimeSpan ThreadJit)
{
    public static RuntimeProbe Capture() => new(GC.GetAllocatedBytesForCurrentThread(),
        GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2), GC.GetTotalPauseDuration(),
        JitInfo.GetCompiledMethodCount(), JitInfo.GetCompilationTime(), JitInfo.GetCompilationTime(currentThread: true));

    public void Report(string phase, RuntimeProbe end, int frames)
    {
        Console.WriteLine(FormattableString.Invariant(
            $"runtime {phase} frames={frames} bytes/frame={(end.Allocated - Allocated) / frames} gc={end.Gen0 - Gen0}/{end.Gen1 - Gen1}/{end.Gen2 - Gen2} pause={(end.Paused - Paused).TotalMilliseconds:F3}ms jitMethods={end.Methods - Methods} jit={(end.Jit - Jit).TotalMilliseconds:F3}ms threadJit={(end.ThreadJit - ThreadJit).TotalMilliseconds:F3}ms dynamicCode={RuntimeFeature.IsDynamicCodeCompiled}"));
    }
}
