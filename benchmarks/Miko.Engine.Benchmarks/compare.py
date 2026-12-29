"""Run the two backends serially and fail on any regression or missing result."""

import argparse
import csv
import math
import re
import statistics
import subprocess
import sys
from datetime import datetime
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SUITES = ("Miko.Benchmarks", "Miko.Ionic.Benchmarks")
PROBE = "Miko.Engine.Benchmarks"
BACKENDS = ("Skia", "Managed")
UNITS = {"ns": 0.001, "μs": 1, "us": 1, "ms": 1000, "s": 1000000}


def run(output, backend, suite, iteration_ms):
    project = ROOT / "benchmarks" / suite
    name = f"{backend}-{suite}"
    print(name, flush=True)
    with (output / f"{name}.log").open("w") as log:
        def execute(*args):
            subprocess.run(args, cwd=ROOT, stdout=log, stderr=subprocess.STDOUT, check=True)

        execute("dotnet", "build", str(project), "-c", "Release", f"-p:MikoBackend={backend}",
                f"-p:IncludeDemoApps={str(suite == PROBE).lower()}")
        dll = project / "bin" / "Release" / "net11.0" / f"{suite}.dll"
        if suite == PROBE:
            for scene in ("Raster", "Anime", "IonicDemo"):
                for _ in range(3):
                    execute("dotnet", str(dll), "300", scene)
        else:
            execute("dotnet", str(dll), "--filter", "*", "--inProcess", "--iterationCount", "4",
                    "--warmupCount", "2", "--launchCount", "1", "--iterationTime", str(iteration_ms),
                    "--artifacts", str(output / name))


def load(output, backend):
    results = {}
    for suite in SUITES:
        name = f"{backend}-{suite}"
        log = (output / f"{name}.log").read_text()
        expected = int(re.search(r"Found (\d+) benchmark\(s\) in total", log)[1])
        start = len(results)
        for path in (output / name / "results").glob("*-report.csv"):
            with path.open(newline="", encoding="utf-8-sig") as source:
                for row in csv.DictReader(source):
                    columns = list(row)
                    params = columns[columns.index("WarmupCount") + 1:columns.index("Mean")]
                    args = ", ".join(f"{p}={row[p]}" for p in params)
                    key = (path.stem.removesuffix("-report"), row["Method"].strip("'"), args, "mean (us)")
                    number, unit = row["Mean"].replace(",", "").split()
                    results[key] = float(number) * UNITS[unit]
        if not expected or len(results) - start != expected:
            raise ValueError(f"Incomplete or duplicate results in {name}")

    log = (output / f"{backend}-{PROBE}.log").read_text()
    for scene in ("Raster", "Anime", "IonicDemo"):
        prefix = backend + (" first=" if scene == "Raster" else f" {scene} ")
        rows = [line for line in log.splitlines() if line.startswith(prefix)]
        if len(rows) != 3:
            raise ValueError(f"Missing {backend} {scene} samples")
        for metric in ("first", "mean", "p95", "fps"):
            values = [float(re.search(rf"\b{metric}=([0-9.]+)", row)[1]) for row in rows]
            label = metric if metric == "fps" else metric + " (ms)"
            results[PROBE, scene, "median of 3 processes", label] = statistics.median(values)
    if any(not math.isfinite(value) or value <= 0 for value in results.values()):
        raise ValueError(f"Invalid result in {backend}")
    return results


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--iteration-ms", type=int, default=500)
    parser.add_argument("--read", type=Path, help="Recheck an existing result directory")
    args = parser.parse_args()
    output = args.read or ROOT / "artifacts" / "engine" / datetime.now().strftime("%Y%m%d-%H%M%S")
    print(output, flush=True)
    if not args.read:
        output.mkdir(parents=True)
        for suite in (*SUITES, PROBE):
            for backend in BACKENDS:
                run(output, backend, suite, args.iteration_ms)
    skia, managed = (load(output, b) for b in BACKENDS)
    if skia.keys() != managed.keys():
        raise ValueError("Backend results differ in method or parameters")

    failed = 0
    with (output / "comparison.csv").open("w", newline="") as dest:
        writer = csv.writer(dest)
        writer.writerow(["Suite", "Method", "Parameters", "Metric", *BACKENDS, "Regression"])
        for key in sorted(skia):
            a, b = skia[key], managed[key]
            worse = b < a if key[-1] == "fps" else b > a
            failed += worse
            writer.writerow([*key, a, b, worse])
    print(f"{failed} of {len(skia)} measurements regressed")
    return int(failed > 0)


if __name__ == "__main__":
    sys.exit(main())
