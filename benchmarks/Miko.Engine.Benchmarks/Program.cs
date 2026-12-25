using System.Diagnostics;
using Miko.Core.DomElements;
using Miko.Hosting;
using Miko.Common;
using Miko.Graphics;

#if MIKO_MANAGED
const string backend = "Managed";
#else
const string backend = "Skia";
#endif
int frames = args.Length == 0 ? 180 : int.Parse(args[0]);
ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frames);
string scene = args.Length > 1 ? args[1] : "Raster";
int scale = args.Length > 2 ? int.Parse(args[2]) : 1;
ArgumentOutOfRangeException.ThrowIfLessThan(scale, 1);
ArgumentOutOfRangeException.ThrowIfGreaterThan(scale, 4);
if (scene != "Raster")
{
#if MIKO_DEMO_BENCHMARKS
    AppFrames.Measure(backend, scene, frames, scale);
    return;
#else
    throw new ArgumentException("Build with -p:IncludeDemoApps=true to benchmark Anime or IonicDemo.");
#endif
}
var startup = RuntimeProbe.Capture();
var clock = Stopwatch.StartNew();
var builder = new MikoEngineBuilder();
#if !MIKO_MANAGED
builder.Services.AddSkiaGraphics();
#endif
var engine = builder.Build();
using var surface = engine.Graphics.CreateSurface(390, 844);
var canvas = surface.Context;
var text = canvas.Graphics.CreateText("Miko 123", new TextStyle("Arial", 16));
var blue = new Color(32, 98, 228);
void Frame(int index)
{
    canvas.Clear(Color.White);
    for (int i = 0; i < 16; i++)
    {
        int y = 8 + i * 54 - index % 54;
        canvas.FillRoundRect(new RectF(12, y, 366, 48), 9, blue);
        canvas.FillCircle(40, y + 24, 14, Color.White);
        canvas.DrawText(text, 68, y + 30, Color.White);
    }
    surface.Flush();
}
Frame(0);
double first = clock.Elapsed.TotalMilliseconds;
var initialized = RuntimeProbe.Capture();
for (int i = 0; i < 32; i++) Frame(i);
var times = new double[frames];
var steady = RuntimeProbe.Capture();
clock.Restart();
for (int i = 0; i < frames; i++)
{
    long start = Stopwatch.GetTimestamp();
    Frame(i);
    times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
}
clock.Stop();
var finished = RuntimeProbe.Capture();
if (Environment.GetEnvironmentVariable("MIKO_FRAME_PNG") is { Length: > 0 } path)
    File.WriteAllBytes(path, surface.EncodePng());
Array.Sort(times);
int sampleY = 86 - (frames - 1) % 54;
if (!surface.GetPixel(200, sampleY).Equals(blue) || !surface.GetPixel(40, sampleY).Equals(Color.White))
    throw new InvalidOperationException("Unexpected row or circle color.");
Console.WriteLine(FormattableString.Invariant($"{backend} first={first:F3}ms mean={times.Average():F3}ms p95={times[(int)(frames*.95)]:F3}ms fps={frames/clock.Elapsed.TotalSeconds:F1} bytes/frame={(finished.Allocated - steady.Allocated) / frames}"));
startup.Report("first", initialized, 1);
steady.Report("sample", finished, frames);

// Exercise the same layout and semantics contract on headless and windowed machines.

var button = new ButtonElement { TextContent = "Save" };
var root = new DivElement { Children = { button } };
engine.Initialize(root, [], canvas, surface.Width, surface.Height);
var node = engine.Accessibility.GetTree().Root!.Children.Single();
if (node.Role != "button" || node.Name != "Save" || node.Bounds.Width <= 0 || node.Bounds.Height <= 0)
    throw new InvalidOperationException("Button semantics or bounds missing");
button.AriaLabel = "Store";
if (engine.Accessibility.GetTree().Find(node.Id)?.Name != "Store")
    throw new InvalidOperationException("Stale accessible name");
button.AriaHidden = true;
if (engine.Accessibility.GetTree().Find(node.Id) != null)
    throw new InvalidOperationException("Hidden node still exposed");
Console.WriteLine("Accessibility tree: role, bounds, rename, hidden OK");
