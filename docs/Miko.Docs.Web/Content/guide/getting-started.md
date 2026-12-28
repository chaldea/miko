# Getting Started

This guide walks you through scaffolding and running your first Miko app from the
official templates.

## Requirements

- [.NET 11.0 SDK](https://dotnet.microsoft.com/) or later
- A platform supported by SkiaSharp:
  - **Windows** — Windows 10 or 11
  - **macOS** — Current macOS release
  - **Linux** — glibc-based distros (Ubuntu, Debian, Fedora, etc.). Desktop apps require a working OpenGL driver; `libSkiaSharp.so` and `libHarfBuzzSharp.so` are shipped via `SkiaSharp.NativeAssets.Linux` and `HarfBuzzSharp.NativeAssets.Linux`.
  - **Android** — API 26 (Android 8.0) or later, targeting API 36
  - **iOS** — iOS 15.0 or later
  - **Browser** — a modern browser with WebAssembly and either WebGL 2 or Canvas 2D support
  - **HarmonyOS** — API 15 or later

Android and iOS builds require their corresponding .NET workloads. Optional Browser and
HarmonyOS builds require `wasm-tools` and `harmonyos`, respectively.

## Create an app from the template

The fastest way to start is the Razor app template:

```bash
# Replace VERSION with the Miko release you want to use
dotnet new install Miko.Templates::VERSION

# Scaffold and run a new app
dotnet new miko-razor -o MyApp
cd MyApp
dotnet run
```

A window opens showing the home page (`Pages/Home.razor`). Add a page by dropping a new
`.razor` file with a `@page` directive into `Pages/` — routes are discovered
automatically.

## Choose a layout

The template accepts a `--layout` option to scaffold a starting UI. Every layout references
the [Ionic components](../components/ionic/index.md) (`Miko.Ionic`):

```bash
dotnet new miko-razor --layout=blank     -o MyApp   # empty page (default)
dotnet new miko-razor --layout=tabs      -o MyApp   # Ionic bottom tab bar, 3 routed tabs
dotnet new miko-razor --layout=sidemenu  -o MyApp   # Ionic side-menu drawer over a page
dotnet new miko-razor --layout=list      -o MyApp   # Ionic list page
dotnet new miko-razor --layout=full      -o MyApp   # showcase with a demo page per Ionic component
```

## Working with an AI agent

`--agent` adds the chosen assistant's project rules and configuration, plus the Miko documentation
under `.miko/docs/`. The project rules point to `.miko/llms.txt`, the documentation index.

```bash
dotnet new miko-razor --agent claude -o MyApp
dotnet new miko-multiplatform --agent opencode -o MyApp
```

Both templates accept `claude`, `codex`, `cursor`, `opencode`, `pi`, `kimi`, `qwen`,
`gemini`, `grok`, and `copilot`. The default is `none`.

## Cross-platform apps

The multiplatform template creates a shared Razor UI project and hosts for Desktop,
Simulator, Android and iOS.

Check `dotnet new miko-multiplatform --help` for `--browser` and `--harmonyos` to confirm
your installed template supports the optional projects.

```bash
dotnet new miko-multiplatform -o MyApp
cd MyApp

# Run on the desktop
dotnet run --project MyApp.Desktop
```

Use `dotnet publish MyApp.Desktop -c Release` for a native executable. Both desktop templates
default to Native AOT for Release publishing. See [desktop publishing](./publishing-desktop.md)
for native build prerequisites and managed publishing options.

### Browser

Install the WebAssembly workload and pass `--browser` to include the browser host.

```bash
dotnet workload install wasm-tools
dotnet new miko-multiplatform --browser -o MyApp
cd MyApp
dotnet run --project MyApp.Browser
```

See the [Browser guide](./publishing-browser.md) for deployment.

### HarmonyOS

Install the HarmonyOS CLI and Native SDK, JDK 17 or later, and the HarmonyOS workload
in a standalone .NET 11 SDK. Pass `--harmonyos` to include the HarmonyOS host.

```bash
dotnet tool install -g Chaldea.OpenHarmony.Workload --version 11.0.2
ohos workload install
dotnet new miko-multiplatform --harmonyos -o MyApp
cd MyApp
dotnet run --project MyApp.HarmonyOS
```

Connect an emulator before running the app. The options can be combined with
`--browser --harmonyos`. [HarmonyOS setup and publishing](./publishing-harmonyos.md)

## Your first page

Pages are Razor components with a `@page` route directive:

```razor
@page "/about"
@namespace MyApp.Pages

<h1>About</h1>
<p>Hello from Miko!</p>
```

## Configure the app

The app is wired up with a fluent builder. The generated template's `App.cs` looks like
this:

```csharp
using Miko.DevTools;
using Miko.Hosting;

public static class App
{
    public static MikoAppContext CreateContext()
    {
        var builder = MikoAppBuilder.CreateDefault();

        builder.UseTitle("MyApp");
        builder.UseSize(1024, 768);

        builder.AddDevTools();
        builder.AddStyleSheet(GlobalStyles.Create());

        // Routes and the default layout are wired up by Miko.Razor.Compiler.
        builder.UseGeneratedRoutes();
        builder.UseDefaultLayout<MainLayout>();

        builder.EnableHotReload();

        return builder.Build();
    }
}
```

The desktop entry point (`Program.cs`) takes that context and runs it:

```csharp
using Miko.Windowing;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        var context = App.CreateContext();

        // Initialize the hot reload handler generated by Miko.Razor.Compiler.
        MikoHotReloadHandler.Initialize(context.GetHotReloadService());

        context.RunDesktop();
    }
}
```

See [Razor Components](./razor-components.md) for the full builder API and the rest of
the component model.

## Next steps

- [Project Structure](./project-structure.md) — how a Miko app is organized.
- [Styling](./styling.md) — the CSS-like styling model.
- [Examples](../examples.md) — runnable sample apps in the repository.
