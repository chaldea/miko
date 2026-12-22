# HarmonyOS Apps

The optional HarmonyOS project targets `net11.0-ohos` and runs the shared Razor app through
`Miko.HarmonyOS`. It uses the OpenHarmony Framework's XComponent and OpenGL ES host and supports
HarmonyOS API 15 and later.

## Install the tools

1. Use a standalone .NET 11 SDK. On Windows, extract the SDK ZIP to a writable directory and put it first on `PATH`.
2. Install the official HarmonyOS Command Line Tools and Native SDK. Add the CLI `bin` directory to `PATH` or set `OHOS_COMMAND_LINE_TOOLS` to the CLI root.
3. Install JDK 17 or later and set `JAVA_HOME` to its root.
4. Install the workload tool and workload using the same SDK you will use to build the app.

```bash
dotnet tool install -g Chaldea.OpenHarmony.Workload --version 11.0.2
ohos workload install
ohos workload list
```

To upgrade an existing installation, update both the tool and the workload in the same SDK.

```bash
dotnet tool update -g Chaldea.OpenHarmony.Workload --version 11.0.2
ohos workload update
ohos workload list
```

Check that `harmonyos` reports `11.0.2`. The host needs the matching Framework and NDK bindings
for accessibility, file picking and platform services. See [OpenHarmony .NET setup](https://github.com/chaldea/openharmony-net).

## Create and run an app

```bash
dotnet new miko-multiplatform --harmonyos --appId com.example.myapp --displayName "My App" -o MyApp
cd MyApp
dotnet build MyApp.HarmonyOS
dotnet run --project MyApp.HarmonyOS
```

Connect an x86_64 emulator before running the app. Debug runs use development signing and install
and start the HAP on the connected device. Set `-p:OpenHarmonyAbi=arm64-v8a` for an arm64 device,
and use `-p:OpenHarmonyDevice=<hdc-target>` to select a device when several are connected.

## Icons and launch screen

The `Resources` directory in `MyApp.HarmonyOS` mirrors the Stage resource layout. The PNGs under
`AppScope/resources/base/media` supply the app icon and launcher icon layers. The directories under
`entry/src/main/resources/base` hold the launch screen image in `media/startIcon.png` and its background
color in `element/color.json`. `--displayName` sets the app and launcher labels, and `--appId` sets
`OpenHarmonyBundleName`.

## Publish a HAP

```bash
dotnet publish MyApp.HarmonyOS -c Release
dotnet publish MyApp.HarmonyOS -c Release -p:OpenHarmonyAbi=arm64-v8a
```

Publishing compiles NativeAOT and writes an unsigned HAP to
`MyApp.HarmonyOS/bin/Release/net11.0-ohos/<rid>/publish/`. The RID is `linux-musl-x64` for x86_64
and `linux-musl-arm64` for arm64. Use your distribution signing credentials for release builds.
