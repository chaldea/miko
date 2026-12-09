# Publishing Desktop Apps

This guide covers publishing Miko apps for **Windows, macOS, and Linux** using the `Miko.Windowing` desktop host.

## Runtime vs self-contained

Miko desktop apps can be published in two modes:

- **Framework-dependent** — requires the   .NET 11 runtime to be installed on the target machine. Produces a small binary (~few MB).
- **Self-contained** — bundles the .NET runtime with your app. No runtime installation required, but the binary is larger (~60–80 MB depending on platform and trimming).

### Framework-dependent publish

```bash
dotnet publish MyApp.Desktop.csproj -c Release -r win-x64
dotnet publish MyApp.Desktop.csproj -c Release -r osx-arm64
dotnet publish MyApp.Desktop.csproj -c Release -r linux-x64
```

The output is in `bin/Release/net11.0/<RID>/publish/`. Distribute the entire folder. Users need the [  .NET 11 runtime](https://dotnet.microsoft.com/download/dotnet/11.0) installed.

### Self-contained publish

```bash
dotnet publish MyApp.Desktop.csproj -c Release -r win-x64 --self-contained
dotnet publish MyApp.Desktop.csproj -c Release -r osx-arm64 --self-contained
dotnet publish MyApp.Desktop.csproj -c Release -r linux-x64 --self-contained
```

The output includes the .NET runtime. No installation required on the target machine.

## Installers and archives

Add the build-time `Miko.Packaging` package to the desktop executable project.

```bash
dotnet add MyApp.Desktop.csproj package Miko.Packaging --prerelease
```

Publishing runs the packager after the app is published. It selects a format from the target runtime identifier (RID). When you omit the RID, it uses the SDK host RID.

| Target RID | Default | Available formats |
| --- | --- | --- |
| `win-x64`, `win-arm64` | MSI | `msi`, `zip` |
| `osx-x64`, `osx-arm64` | DMG | `dmg`, `pkg` |
| `linux-x64`, `linux-arm64` | DEB | `deb`, `rpm`, `tar.gz` |

```bash
dotnet publish MyApp.Desktop.csproj -c Release -r win-x64 --self-contained true
dotnet publish MyApp.Desktop.csproj -c Release -r osx-arm64 --self-contained true
dotnet publish MyApp.Desktop.csproj -c Release -r linux-x64 --self-contained true -p:MikoPackageFormats=rpm
```

Look for `<AssemblyName>-<Version>-<RID>.<format>` under `bin/Release/net11.0/<RID>/packages/`, beside `publish/`. Set `MikoPackageOutputDirectory` to place the packages elsewhere outside the publish tree. The packages include the published apphost, dependencies, and assets. A framework-dependent publish still requires the matching runtime on the target machine.

To generate multiple formats, set `MikoPackageFormats` in the desktop project. For Linux, you can also set package dependencies and an application identifier.

```xml
<PropertyGroup Condition="'$(RuntimeIdentifier)' == 'linux-x64'">
  <MikoPackageFormats>deb;rpm;tar.gz</MikoPackageFormats>
  <MikoPackageId>org.example.myapp</MikoPackageId>
  <MikoDebDepends>libc6</MikoDebDepends>
  <MikoRpmRequires>glibc</MikoRpmRequires>
</PropertyGroup>
```

MSI installs into Program Files, DEB and RPM install into `/opt/<MikoPackageId>`, and PKG installs an app bundle into `/Applications`. The DMG contains a PKG installer. ZIP and tar.gz preserve the publish directory layout. The generated installers are unsigned. A custom MSBuild signing target can run with `AfterTargets="MikoPackageDesktop"` and consume the files in `@(MikoDesktopPackage)`.

## Platform-specific notes

### Windows

The output is a `.exe` file plus supporting DLLs. Distribute the entire `publish/` folder or package it as a zip / installer.

Both templates include `app.ico` (the Miko icon at 16–256 pixels), embedded in the Windows executable through `<ApplicationIcon>app.ico</ApplicationIcon>`. Replace it to use your own application icon. The multiplatform template includes a copy in both the Desktop and Simulator projects.

### macOS

The output is a native Mach-O executable. To assemble an `.app` bundle by hand:

1. Create `MyApp.app/Contents/MacOS/` and `MyApp.app/Contents/Resources/`
2. Copy the published executable and DLLs into `MacOS/`
3. Add an `Info.plist` in `Contents/` with `CFBundleExecutable` set to your executable name

For distribution outside the App Store, you must sign and notarize the app with a Developer ID certificate.

### Linux

The output is a native ELF executable. **Important:** the `SkiaSharp.NativeAssets.Linux` and `HarfBuzzSharp.NativeAssets.Linux` package dependencies ship `libSkiaSharp.so` and `libHarfBuzzSharp.so` (text shaping). The target system must have:

- A working **OpenGL** driver (the desktop host renders with OpenGL on Windows and Linux, and with Metal on macOS)
- glibc (the library is not compatible with musl-based distros like Alpine)

`Miko.Windowing` depends on both packages, so the two libraries are included in the `linux-x64` publish output automatically. A host that does not go through `Miko.Windowing` (a headless renderer, a test project) has to reference them itself: the base `SkiaSharp` and `HarfBuzzSharp` packages carry only the Windows and macOS libraries, and a missing `libHarfBuzzSharp.so` only fails, with a `DllNotFoundException`, the first time text needs shaping.

## Trimming and Native AOT

Miko 1.0.0-preview.1 does not support trimming or Native AOT for desktop apps, and the templates do not enable `PublishTrimmed` or `PublishAot`. The desktop host (Silk.NET, Vortice) and some dependencies (Svg.Skia, ExCSS) still produce trim warnings. iOS and Android builds are trimmed and AOT-compiled by their SDKs.

## DevTools in Release builds

The templates reference `Miko.DevTools` only in the Debug configuration:

```xml
<PackageReference Include="Miko.DevTools" Version="1.0.0-preview.1" Condition="'$(Configuration)' == 'Debug'" />
```

And the startup code wraps `AddDevTools()` in `#if DEBUG`:

```csharp
#if DEBUG
builder.AddDevTools();
#endif
```

Release builds therefore contain neither `Miko.DevTools` nor its F12 inspector. (Silk.NET and its GLFW native library are still in the output: they are the desktop host itself, `Miko.Windowing`.)

The template code uses `//-:cnd:noEmit` markers around `#if DEBUG` so that `dotnet new` keeps the directive; in your own app a plain `#if DEBUG` is enough.

### Simulator and MCP server

The `Miko.Simulator` host and `Miko.McpServer` are **development tools only**. The MCP server listens on `localhost:5800` without authentication and exposes DOM read, screenshot, and click simulation. **Never ship these packages in a distributed app.**

The templates reference them only from the Simulator head project, which is not meant for distribution.

## What to distribute

For end users, distribute:

- The installer or archive from `packages/`, or the full `publish/` directory
- **Do not** include the Simulator project or MCP server in distributed builds

Release builds of the Desktop head do not reference DevTools (the `Condition` shown above), so nothing has to be removed by hand.
