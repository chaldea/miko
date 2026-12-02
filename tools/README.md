# Development tools

Run these commands from the repository root. Arguments following the standalone `--` go to the tool.

### Regenerate branding assets

Edit `assets/branding/miko.svg` and run `dotnet run --project tools/Miko.Branding` to regenerate PNGs, icons and platform assets in the repository. Review the asset diff. Its only option is `--check`, which reports stale outputs without writing them.

```sh
dotnet run --project tools/Miko.Branding -- --check
```

### Update generated documentation

Run `dotnet run --project tools/Miko.DocGen` to update generated documentation in place. Repeat `--only <repo-relative-file>` to restrict updates to selected pages. Use `--repo <path>` to specify the checkout. In CI, `--check` exits with code 1 for drift or documentation problems. Follow the file-specific diagnostics and rerun the check.

```sh
dotnet run --project tools/Miko.DocGen -- --only docs/Miko.Docs.Web/Content/components/ionic/button.md
dotnet run --project tools/Miko.DocGen -- --check
```

### Start the mock services

Run the server in the foreground. Visit `http://localhost:8080/health` to check readiness and press Ctrl+C to stop it. VNC and RTSP default to ports 5900 and 8554. The example overrides the VNC port.

```sh
dotnet run --project tools/Miko.MockServer --no-launch-profile -- --Mock:VncPort=5901
```

Other configuration keys include `Mock:ListenAddress`, `Mock:RtspPort`, `Mock:MaxConnections` and `Mock:MediaDirectory`. Environment variables use double underscores, for example `Mock__VncPort`. To rebuild the bundled media, run `dotnet run --project tools/Miko.MockServer -- --generate-media`. Supply an optional FFmpeg executable path immediately after the flag, or let the generator find `ffmpeg` on PATH. The [server guide](Miko.MockServer/README.md) lists client URLs, Docker commands and configuration defaults.

### Build apps from the templates

Miko.TemplateE2E packs local packages, installs templates into an isolated hive, scaffolds apps and builds the selected matrix. This example retains the generated projects for inspection:

```sh
dotnet run --project tools/Miko.TemplateE2E -- --layouts blank,full --heads Desktop --parallel 1 --work-dir artifacts/template-check --keep
```

Use `--layouts` and `--heads` with comma-separated values to limit coverage. The default selects all layouts and considers all heads supported on the machine. Set `--parallel <n>` (alias `-j`) to limit simultaneous builds. The default depends on CPU and available memory. Supply an empty or missing directory to `--work-dir`, or omit it for a fresh temporary directory. Failed apps are retained for diagnosis. Add `--keep` to retain passing apps too. Use `-h` or `--help` for usage and this machine's default parallelism.

### Regenerate Unicode bidirectional data

Run `dotnet run --project tools/Miko.UnicodeGen` to download the pinned Unicode 17.0.0 data. To work offline, place `DerivedBidiClass.txt`, `BidiBrackets.txt`, `BidiCharacterTest.txt` and `BidiTest.txt` directly in one directory. In the upstream distribution the first file is under `extracted/`.

```sh
dotnet run --project tools/Miko.UnicodeGen -- --ucd ./ucd-files
```

Both modes write `src/Miko/Text/Bidi/UnicodeBidiData.g.cs` and two conformance subsets under `tests/Miko.Tests/TestAssets/Unicode/`. Review the generated changes together and run `dotnet test tests/Miko.Tests` to exercise them.

## Project directory

| Project | Purpose |
| --- | --- |
| [Miko.Branding](Miko.Branding/) | Generate Miko branding assets. |
| [Miko.DocGen](Miko.DocGen/) | Generate documentation from project sources. |
| [Miko.MockServer](Miko.MockServer/README.md) | Serve local mock endpoints for testing network and media clients. |
| [Miko.TemplateE2E](Miko.TemplateE2E/) | Exercise generated apps across template layouts and platform projects. |
| [Miko.UnicodeGen](Miko.UnicodeGen/) | Generate Unicode data tables. |

Run the template checks from the repository root with `dotnet run --project tools/Miko.TemplateE2E`. The [development guide](../DEVELOPMENT.md) describes the package build steps and options for selecting layouts and platforms.
