"""Compare Android Release APKs using SurfaceView presentation times, with probes off."""

import argparse
import csv
import math
import re
import shlex
import statistics
import subprocess
import time
from datetime import datetime
from pathlib import Path


def presentation_times(report, after=0):
    # Desired, actual and frame-ready timestamps, in ns. Skip pending fences.
    result = []
    for line in report.splitlines()[1:]:
        fields = line.split()
        if len(fields) == 3 and int(fields[0]) > after and 0 < int(fields[1]) < 2**63 - 1:
            result.append(int(fields[1]))
    # SwiftShader may report two buffers within microseconds of one another
    # in a single refresh. Count one presentation for that refresh.
    distinct = []
    for stamp in sorted(result):
        if not distinct or stamp - distinct[-1] >= 1_000_000:
            distinct.append(stamp)
    return distinct


def sample(adb, package, prefix):
    def shell(command):
        return adb("shell", command).decode().strip()

    component = shell(f"cmd package resolve-activity --brief {package}").splitlines()[-1]
    if not component.startswith(package + "/"):
        raise RuntimeError(component)
    shell(f"am force-stop {package}")
    # Same device clock domain on an awake emulator. /proc/uptime has 10 ms resolution.
    launch = shell(f"cat /proc/uptime; am start -W -n {shlex.quote(component)}")
    prefix.with_suffix(".start").write_text(launch)
    if "LaunchState: COLD" not in launch or "Status: ok" not in launch:
        raise RuntimeError(launch)
    start = float(launch.split()[0]) * 1000
    total = int(re.search(r"TotalTime: (\d+)", launch)[1])
    time.sleep(1)
    layers = shell("dumpsys SurfaceFlinger --list").splitlines()
    matches = [s for s in layers if f"SurfaceView[{package}/" in s and "(BLAST)" in s and "Background" not in s]
    if len(matches) != 1:
        raise RuntimeError(f"Expected one active BLAST SurfaceView, got {matches}")
    layer = re.sub(r"^RequestedLayerState\{(.*#\d+) .*", r"\1", matches[0])
    latency = f"dumpsys SurfaceFlinger --latency {shlex.quote(layer)}"
    # am start may return before the GL thread submits its first buffer.
    deadline = time.monotonic() + 12
    while True:
        first = shell(latency)
        startup = presentation_times(first)
        if startup or time.monotonic() >= deadline:
            break
        time.sleep(.25)
    prefix.with_suffix(".first").write_text(first)
    if not startup or startup[0] / 1e6 < start:
        raise RuntimeError(f"Missing or stale first presentation for {layer}")
    period = int(first.splitlines()[0]) / 1e6
    if period <= 0:
        raise RuntimeError("Missing refresh period")
    if prefix.name.endswith("-1"):
        prefix.with_suffix(".png").write_bytes(adb("exec-out", "screencap", "-p"))

    # Keep the full gesture pair within SurfaceFlinger's short history on 60 Hz devices.
    dimensions = re.findall(r"(\d+)x(\d+)", shell("wm size"))[-1]
    w, h = map(int, dimensions)
    x, top, bottom = w // 2, h // 4, h * 7 // 10
    shell(f"input swipe {x} {bottom} {x} {top} 700 && input swipe {x} {top} {x} {bottom} 700")
    time.sleep(.25)
    scroll = shell(latency)
    prefix.with_suffix(".sf").write_text(scroll)
    # Exclude startup buffers even if their fences were pending before the gesture.
    last_requested = max(int(line.split()[0]) for line in first.splitlines()[1:] if line.strip())
    if not any(line.split() and int(line.split()[0]) == last_requested for line in scroll.splitlines()[1:]):
        raise RuntimeError("Surface history wrapped or layer changed during gesture")
    times = presentation_times(scroll, after=last_requested)
    if len(times) < 2:
        raise RuntimeError("No measurable scrolling")
    intervals = [(b - a) / 1e6 for a, b in zip(times, times[1:])]
    p95 = sorted(intervals)[math.ceil(len(intervals) * .95) - 1]
    mean = statistics.mean(intervals)
    return [total, startup[0] / 1e6 - start, period, mean, p95, 1000 / mean, len(times)]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("serial")
    parser.add_argument("package", help="Installed application ID shared by both APKs")
    parser.add_argument("skia", type=Path)
    parser.add_argument("managed", type=Path)
    parser.add_argument("--runs", type=int, default=5)
    parser.add_argument("--output", type=Path)
    args = parser.parse_args()
    if args.runs < 1 or not all(p.is_file() for p in (args.skia, args.managed)):
        parser.error("Provide two signed APKs and a positive run count")
    out = args.output or Path("artifacts/engine") / datetime.now().strftime("android-%Y%m%d-%H%M%S")
    out.mkdir(parents=True, exist_ok=False)
    package = args.package
    if not re.fullmatch(r"[A-Za-z0-9_.]+", package):
        parser.error("Invalid application ID")

    def adb(*cmd):
        return subprocess.check_output(["adb", "-s", args.serial, *cmd], timeout=90)

    metrics = ["am_ms", "first_present_ms", "period_ms", "mean_interval_ms", "p95_interval_ms", "fps", "frames"]
    groups = {"Skia": [], "Managed": []}
    builds = [("Skia", args.skia), ("Managed", args.managed)]
    print(out, flush=True)
    with (out / "samples.csv").open("w", newline="") as log:
        writer = csv.writer(log)
        writer.writerow(["backend", "run", *metrics])
        for i in range(1, args.runs + 1):
            for name, apk in builds:
                adb("install", "-r", str(apk))
                try:
                    row = sample(adb, package, out / f"{name}-{i}")
                finally:
                    adb("shell", "am", "force-stop", package)
                groups[name].append(row)
                values = [round(n, 3) for n in row]
                writer.writerow([name, i, *values])
                log.flush()
                print(name, i, *values, flush=True)
            builds.reverse()
    print("medians", *metrics)
    for name, rows in groups.items():
        print(name, *[round(statistics.median(col), 3) for col in zip(*rows)])


if __name__ == "__main__":
    main()
