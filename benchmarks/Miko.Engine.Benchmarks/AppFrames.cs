#if MIKO_DEMO_BENCHMARKS
using System.Diagnostics;
using Miko.Common;
using Miko.Graphics;

internal static class AppFrames
{
    // Same shared app, controller and full paint as the mobile hosts. Presentation and
    // refresh-rate throttling are deliberately excluded for headless SSH comparisons.
    public static void Measure(string backend, string scene, int count, int scale)
    {
        const int width = 390, height = 844;
        var startup = RuntimeProbe.Capture();
        var timer = Stopwatch.StartNew();
        using var context = scene switch
        {
            "Anime" => Anime.App.CreateContext(),
            "IonicDemo" => IonicDemo.App.CreateContext(),
            _ => throw new ArgumentException("Expected Anime or IonicDemo.")
        };
        using var surface = context.Engine.Graphics.CreateSurface(width * scale, height * scale)!;
        var controller = context.Controller;
        context.RegisterFonts();
        controller.InitializeForRenderFrame(surface.Context, width, height, scale);
        controller.RunPostInitHooks();

        void Paint(IDrawingContext canvas)
        {
            canvas.Clear(context.Engine.GetRootBackgroundColor() ?? Color.White);
            canvas.Save();
            canvas.Scale(scale, scale);
            context.Engine.Render(canvas);
            canvas.Restore();
        }

        Action<IDrawingContext> paint = Paint;
        void Frame(int index)
        {
            if (index >= 0) controller.OnScroll(width / 2, height / 2, 0, index % 60 < 30 ? -16 : 16);
            controller.RenderFrame(surface.Context, width, height, 1f / 60, paint);
            surface.Flush();
        }

        Frame(-1);
        double first = timer.Elapsed.TotalMilliseconds;
        var initialized = RuntimeProbe.Capture();
        for (int i = 0; i < 60; i++) Frame(i);
        var samples = new double[count];
        var steady = RuntimeProbe.Capture();
        timer.Restart();
        for (int i = 0; i < count; i++)
        {
            long start = Stopwatch.GetTimestamp();
            Frame(i);
            samples[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        timer.Stop();
        var finished = RuntimeProbe.Capture();
        if (Environment.GetEnvironmentVariable("MIKO_FRAME_PNG") is { Length: > 0 } path)
            File.WriteAllBytes(path, surface.EncodePng());
        Array.Sort(samples);
        Console.WriteLine(FormattableString.Invariant(
            $"{backend} {scene} scale={scale} first={first:F3}ms mean={samples.Average():F3}ms p95={samples[(int)(count * .95)]:F3}ms fps={count / timer.Elapsed.TotalSeconds:F1}"));
        startup.Report("first", initialized, 1);
        steady.Report("sample", finished, count);
    }
}
#endif
