# Miko Multiplatform App

A Miko cross-platform application that uses Razor components and Miko's built-in C# renderer.
[Miko documentation](https://chaldea.github.io/miko/)

## Project layout

| Project                         | Purpose                                                      |
| ------------------------------- | ------------------------------------------------------------ |
| `MikoMultiplatformApp`          | Shared UI (Razor components, styles) and app configuration.  |
| `MikoMultiplatformApp.Desktop`  | Desktop startup (Windows/Linux/macOS) — uses `Miko.Windowing`. |
| `MikoMultiplatformApp.Browser`  | Browser/WebAssembly startup when scaffolded with `--browser`. |
| `MikoMultiplatformApp.Simulator`| Device simulator (Windows/Linux/macOS) — uses `Miko.Simulator`. |
| `MikoMultiplatformApp.Android`  | Android startup — uses `Miko.Android`.                       |
| `MikoMultiplatformApp.iOS`      | iOS startup — uses `Miko.iOS`.                               |
| `MikoMultiplatformApp.HarmonyOS` | HarmonyOS startup when scaffolded with `--harmonyos`.       |

The shared project exposes `App.CreateContext()`, which returns a platform-neutral
`MikoAppContext`. Each startup project consumes that context and drives the render loop
for its platform. `MikoMultiplatformApp.slnx` lists the projects selected when the app was created.

## App icon and launch screen

The default icon is Miko's indigo **M.** on a lavender background. Replace the assets in place,
keeping their file names and pixel sizes:

- Desktop / Simulator: `app.ico` in each host project is embedded in the executable by
  `ApplicationIcon` and contains sizes from 16 to 256 pixels.
- Android: `MikoMultiplatformApp.Android/Resources/mipmap-*/`. `appicon_foreground.png` and
  `appicon_background.png` form the adaptive icon (API 26+); `appicon.png` is the pre-rendered
  fallback. Android 12+ builds the launch splash from the icon.
- iOS: `MikoMultiplatformApp.iOS/Assets.xcassets/AppIcon.appiconset/` (sizes listed in
  `Contents.json`; `Icon1024.png` is the App Store icon). The launch screen is
  `Resources/LaunchScreen.storyboard`, with the `LaunchLogo.imageset` mark centered on a
  lavender background. Replace its 1x/2x/3x PNGs and storyboard background for your brand.
- HarmonyOS: `MikoMultiplatformApp.HarmonyOS/Resources/`. The PNGs under
  `AppScope/resources/base/media` supply the app icon and launcher icon layers. Under
  `entry/src/main/resources/base`, `media/startIcon.png` supplies the launch screen image and
  `element/color.json` sets its background.

## Layouts

The template accepts `--layout=blank`, `tabs`, `sidemenu`, `list`, or `full`; write it with `=`,
because `dotnet new` reads a separate `list` argument as its own `list` command. The `full`
layout includes the Ionic component showcase and its embedded demo assets.

## Application ID

Pass `--appId com.example.myapp` to `dotnet new` to set a shared ID. To change it later, edit the
Android `ApplicationId`, the iOS `ApplicationId` and `CFBundleIdentifier`, and the HarmonyOS
`OpenHarmonyBundleName` if that project is present. Store submissions need an ID under a domain you own.

## Run

Desktop:

```bash
dotnet run --project MikoMultiplatformApp.Desktop
```

Release publishes use Native AOT for Desktop, Android, iOS and HarmonyOS.
The simulator is a development host and the browser uses WebAssembly.
Publish the desktop app on the target OS using its native build tools:

```bash
dotnet publish MikoMultiplatformApp.Desktop -c Release
```

Run the executable in `bin/Release/net11.0/<rid>/publish/` under the desktop project.
Keep the native libraries beside it. Pass `-p:PublishAot=false` for a managed publish.

Device simulator (preview app with device chrome and settings panel):

```bash
dotnet run --project MikoMultiplatformApp.Simulator
```

Android (device/emulator connected, `android` workload installed):

```bash
dotnet build MikoMultiplatformApp.Android -t:Run
dotnet publish MikoMultiplatformApp.Android -c Release -r android-arm64
```

iOS (on macOS, `ios` workload installed):

```bash
dotnet build MikoMultiplatformApp.iOS -t:Run
dotnet publish MikoMultiplatformApp.iOS -c Release -r ios-arm64
```

## Requirements

- [.NET 11.0 SDK](https://dotnet.microsoft.com/) or later
- For Android: `dotnet workload install android`
- For iOS: macOS with `dotnet workload install ios`, a matching Xcode version and signing credentials for device deployment

## Browser

Include this project with `dotnet new miko-multiplatform --browser`. The browser
host uses WebGL 2 when available and falls back to software rendering with Canvas 2D.
Install `wasm-tools` for publishing WebAssembly builds.

```bash
dotnet workload install wasm-tools
dotnet run --project MikoMultiplatformApp.Browser
dotnet publish MikoMultiplatformApp.Browser -c Release
```

Deploy `MikoMultiplatformApp.Browser/bin/Release/net11.0/publish/wwwroot` to a static HTTP(S) host.
URL hash routes such as `#/about` work with ordinary static hosting.

## HarmonyOS

Include this project with `dotnet new miko-multiplatform --harmonyos`. Use a standalone .NET 11 SDK,
the HarmonyOS CLI and Native SDK, and JDK 17 or later. Set `JAVA_HOME` and add the HarmonyOS CLI `bin`
directory to `PATH`.

```bash
dotnet tool install -g Chaldea.OpenHarmony.Workload --version 11.0.2
ohos workload install
dotnet run --project MikoMultiplatformApp.HarmonyOS
dotnet publish MikoMultiplatformApp.HarmonyOS -c Release
```

Connect an emulator for `dotnet run`. Publish writes an unsigned HAP under
`MikoMultiplatformApp.HarmonyOS/bin/Release/net11.0-ohos/<rid>/publish/`. Use
`-p:OpenHarmonyAbi=arm64-v8a` to build for an arm64 device.

## Add a page

Create a new `.razor` file under `MikoMultiplatformApp/Pages/` with a `@page` directive:

```razor
@page "/about"
@namespace MikoMultiplatformApp.Pages

<h1>About</h1>
```

Routes are discovered automatically by `Miko.Razor.Compiler` via `UseGeneratedRoutes()`.
