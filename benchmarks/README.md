# Benchmarks

## Measure a change and keep both reports

From the repository root on the baseline revision, run the first command. Record the commit with `git rev-parse HEAD`. On the candidate revision, run the second command on the same machine with the same SDK, power settings and system load.

```sh
dotnet run -c Release --project benchmarks/Miko.Ionic.Benchmarks -- --filter '*LongListBenchmarks*' --artifacts artifacts/bench-before
dotnet run -c Release --project benchmarks/Miko.Ionic.Benchmarks -- --filter '*LongListBenchmarks*' --artifacts artifacts/bench-after
```

Open the `*-report-github.md` in each destination's `results/` directory or load the CSV files into a spreadsheet. BenchmarkDotNet prints the export paths at the end. Its default output directory is `BenchmarkDotNet.Artifacts` under the working directory.

Match the method, job and parameter values, including row count. Compare **Mean** in the same units and **Allocated** in bytes per operation where available. For example, a change from 8 ms to 10 ms is a 25% slowdown: `(10 / 8 - 1) × 100`. The **Ratio** column, when present, uses a baseline method from the same run. For a cross-revision comparison, use the two reports. Read **StdDev** and **Error** alongside Mean. If a difference is small relative to measurement noise, repeat both runs. For virtualization, compare how time grows across row counts as well as the cost of a single frame.

The [ISSUE-136 before](Miko.Benchmarks/BENCHMARK_REPORT_2026-09-17-ISSUE-136-before.md) and [after](Miko.Benchmarks/BENCHMARK_REPORT_2026-09-17-ISSUE-136.md) reports illustrate a paired comparison. The [ISSUE-151 report](Miko.Benchmarks/BENCHMARK_REPORT_2026-10-27-ISSUE-151.md) records long-list measurements, hardware and job settings. Include those details and both commits when sharing a new comparison.

For a quick inspection, run `dotnet run -c Release --project benchmarks/Miko.Ionic.Benchmarks -- --long-list` to print plain and virtualized timings. Substitute `--stages` for a style/layout/paint breakdown or `--census` to inspect the benchmark page's element and rule counts.

## Choose a suite

Both projects use BenchmarkDotNet. [Miko.Benchmarks](Miko.Benchmarks/) measures engine operations such as tree traversal, style resolution, layout and rendering. [Miko.Ionic.Benchmarks](Miko.Ionic.Benchmarks/) measures Ionic workloads such as page frames, theme resolution and long lists.

From the repository root, list available engine benchmarks or run the Ionic long-list suite in Release mode.

```bash
dotnet run -c Release --project benchmarks/Miko.Benchmarks -- --list flat
dotnet run -c Release --project benchmarks/Miko.Ionic.Benchmarks -- --filter '*LongListBenchmarks*'
```
