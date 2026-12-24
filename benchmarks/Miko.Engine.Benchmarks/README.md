# Comparing the Miko renderers

Skia is the default while the performance gate is open. Select the experimental
C# software renderer with `-p:MikoBackend=Managed` on the **application** build.
The property applies to the project graph. Use the same property for restore,
build and publish. Build one configuration at a time in a given checkout.
The core library and iOS projects use separate intermediate and output
directories. Managed iOS apps are under `bin/managed/Release` so a previous
Skia bundle cannot leave native frameworks in the app. Other application
heads and benchmark executables still share their usual output paths.

## Run the gate

From the repository root, with the repository .NET SDK and Python 3.9 or later:

```sh
dotnet test tests/Miko.Engine.Tests -c Release -p:MikoBackend=Skia
dotnet test tests/Miko.Engine.Tests -c Release -p:MikoBackend=Managed
python3 benchmarks/Miko.Engine.Benchmarks/compare.py
```

The runner writes the build logs, BenchmarkDotNet reports and
`comparison.csv` to a timestamped directory in `artifacts/engine`. Pass that
directory to `--read` to check the reports again. A nonzero exit means a
measurement regressed, a result was missing, or a command failed. Every
mean in the core and Ionic suites must match or beat Skia, including cases
that do no painting. The runner also checks first frame, mean, p95 and
throughput separately for each probe. No averaging across cases or tolerance
for slower cases is applied.

The default iteration target is 500 ms. Use `--iteration-ms 80` for a short
diagnostic pass. Run on an otherwise idle machine, use the same power mode and
repeat the full run before changing the default. In-process BenchmarkDotNet
jobs use the executable built for each backend, avoiding a generated project
that may silently revert to the default renderer. Report small differences
alongside the raw measurements and variance.

## Run a scene

```sh
dotnet run -c Release --project benchmarks/Miko.Engine.Benchmarks -p:MikoBackend=Managed -- 1000
dotnet run -c Release --project benchmarks/Miko.Engine.Benchmarks -p:MikoBackend=Managed -p:IncludeDemoApps=true -- 300 Anime 3
dotnet run -c Release --project benchmarks/Miko.Engine.Benchmarks -p:MikoBackend=Managed -p:IncludeDemoApps=true -- 300 IonicDemo 1
```

Repeat with `-p:MikoBackend=Skia`. The first argument is the sample count.
The two application scenes accept a device scale from 1 through 4. They build
the real shared application, register fonts, initialize the controller, then
scroll and paint a 390 × 844 logical viewport. First frame includes those
initialization steps through the first software surface flush. Each process
warms up with 60 scroll frames before sampling. The raster scene draws text,
circles and rounded rows, with 32 warmup frames. It checks representative
pixels and exercises the accessibility tree outside the timed section.
The gate runs three fresh processes per scene and compares the median of
each metric. Software FPS measures throughput without window presentation
or display throttling.

Each scene reports runtime counters separately for startup and the sampled
frames. The allocation counter covers the calling thread and excludes native
allocations and mapped pages. Collection counts and GC pauses are process-wide.
`threadJit` measures compilation on the frame thread. `jit` includes background
compilation and can overlap frame work. Neither counter should be subtracted
from elapsed time to estimate CPU rendering cost. Compare the same scene with
NativeAOT to check whether a difference persists without JIT compilation.

For a NativeAOT comparison, publish both executables to separate directories.
The executable-only property keeps the netstandard source generator on the
build host.

```sh
for backend in Skia Managed
do
  dotnet publish benchmarks/Miko.Engine.Benchmarks -c Release -r osx-arm64 \
    -p:MikoBackend="$backend" -p:EngineBenchmarkAot=true -p:IncludeDemoApps=true \
    -o "artifacts/engine/aot-$backend"
  for scene in Raster Anime IonicDemo
  do
    "artifacts/engine/aot-$backend/Miko.Engine.Benchmarks" 300 "$scene"
  done
done
```

## Platform checks

Compare equivalent Release builds of Anime and IonicDemo on each simulator.
On Android, record cold launch with `am start -W`, enable the Anime
`frameprobe` and `frameprobe-verbose` intent extras, and measure the same
swipes. On iOS, set `MIKO_FRAME_PROBE=verbose` and
`MIKO_IOS_PROBE_SCENARIO=scroll` for Anime. Compare the startup, redraw
and drag summaries separately. IonicDemo needs the same probe hooks in
a local validation build. Keep the screenshots and diagnostic builds local.
Check image content, icon outlines, readable text and clipping as well
as timing. A frame callback interval includes scheduling. A measured paint
duration excludes the time until display. Neither is interchangeable with
cold process launch.

### Android presentation comparison

Build each Release APK separately with the same signing key and application ID.
Keep a copy of each signed APK before switching backends. On an awake 60 Hz
emulator with a BLAST SurfaceView, run from the repository root, for example

```sh
python3 benchmarks/Miko.Engine.Benchmarks/android.py emulator-5554 com.miko.anime \
  artifacts/Skia-Anime.apk artifacts/Managed-Anime.apk --runs 5
```

The script reinstalls both builds with `adb install -r` for each pair, reverses
their order between pairs, force-stops the app and leaves app data intact.
It collects system timings without enabling application probes. It records
`am start -W` separately from the first actual SurfaceView presentation relative
to device uptime sampled before launch (10 ms resolution, including shell
dispatch). Keep the emulator awake throughout. Scrolling uses two 700 ms
gestures. FPS measures the interval between the first and last new presentations,
including the turnaround. Pending fences and startup frames are excluded.
Timestamps less than 1 ms apart count as one presentation. A wrapped history
or missing layer fails the run. Raw latency dumps, screenshots and
`samples.csv` stay under `artifacts/engine` unless `--output` is supplied.

For diagnosis, `MikoFrameHost` on a probe-enabled Android build measures
the whole GL callback through flush, including first-frame initialization.
It excludes EGL swap and display scheduling. Thread CPU and JIT counters
exclude workers. The nested `FrameProbe` begins later, after layout and
any parallel image preparation. The application benchmark also performs
one device-scale paint and includes preparation in startup.

The managed renderer uses CPU rasterization and the host graphics API for
presentation. Font support includes TrueType and CFF contours, glyph advances
and fallback. Complex contextual substitutions and mark positioning are
incomplete. SVG supports basic geometry, paths, transforms and presentation
properties. Full SVG filters, external stylesheets and all paint servers are
outside the current implementation. PNG decoding covers noninterlaced
8-bit images. GPU video texture import falls back to CPU pixels. The optional
PDF reader uses text extraction in this configuration.
